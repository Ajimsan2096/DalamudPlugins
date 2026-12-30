using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkinStudio.Formats;

/// <summary>A file of a mod: the option it belongs to, the game file it replaces (empty for a loose picture), its name and the pack it came in.</summary>
public sealed record PackFile(string Option, string GamePath, string Name, Func<byte[]?> Read, string Pack = "");

/// <summary>
/// Reads mods without installing them: Penumbra packs (.pmp) and mod folders, TexTools packs (.ttmp2), and folders,
/// archives (zip, RAR, 7z) or single files with loose textures and pictures, also with packs inside. Newer Penumbra
/// versions keep the default files in meta.json, older ones in default_mod.json.
/// </summary>
public sealed class ModPack : IDisposable
{
    public static readonly string[] PackExtensions = { ".pmp", ".ttmp2", ".ttmp" };
    public static readonly string[] ArchiveExtensions = { ".zip", ".rar", ".7z" };
    public static readonly string[] PictureExtensions = { ".tex", ".png", ".dds", ".tga", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff" };
    public static readonly string[] Extensions = PackExtensions.Concat(ArchiveExtensions).Concat(PictureExtensions).ToArray();

    private const long MaxFile = 512L * 1024 * 1024, MaxJson = 64L * 1024 * 1024;
    /// <summary>What all the archives opened together may leave unpacked in temporary files.</summary>
    private const long MaxTotal = 16L * 1024 * 1024 * 1024;
    private const int MaxDepth = 3, MaxLoose = 2000;

    private sealed record Packed(string Name, Func<byte[]> Read, Func<Stream> Open);

    private readonly List<IDisposable> open = new();
    private readonly UnpackBudget disk = new(MaxTotal);
    private string shown = string.Empty;

    public string Name { get; private set; } = string.Empty;
    public List<PackFile> Files { get; } = new();
    public List<string> Problems { get; } = new();

    public static ModPack Open(IEnumerable<string> paths)
    {
        var pack = new ModPack();
        try
        {
            foreach (var path in paths)
            {
                if (pack.Name.Length == 0)
                    pack.Name = Path.GetFileNameWithoutExtension(Path.TrimEndingDirectorySeparator(path));
                try
                {
                    if (Directory.Exists(path))
                        pack.AddFolder(path);
                    else
                        pack.AddFile(path);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    pack.Problems.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }
            }
            if (pack.Files.Count > 0 && pack.Files[0].Pack is { Length: > 0 } only && pack.Files.All(f => f.Pack == only))
                pack.Name = only;
            return pack;
        }
        catch
        {
            pack.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var d in open)
            d.Dispose();
        open.Clear();
    }

    private static string ExtensionOf(string name) => Path.GetExtension(name).ToLowerInvariant();

    private void AddFolder(string folder)
    {
        var root = Path.GetFullPath(folder);
        if (RootOf(Directory.EnumerateFiles(root, "*.json").Select(f => Path.GetFileName(f)!), name => ReadUnder(root, name)) is { Length: 0 })
        {
            shown = Path.GetFileName(root);
            AddPenumbra(Directory.EnumerateFiles(root, "*.json").Select(Path.GetFileName).ToList()!, name => ReadUnder(root, name));
            return;
        }
        foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 })
                                      .Where(f => Extensions.Contains(ExtensionOf(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(MaxLoose))
        {
            try
            {
                AddFile(file, Path.GetRelativePath(root, file));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Problems.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
    }

    /// <summary>A file of a mod folder; paths that lead out of it are refused.</summary>
    private static byte[]? ReadUnder(string root, string name) =>
        SafePath.Resolve(root, name) is { } file && File.Exists(file) ? File.ReadAllBytes(file) : null;

    private void AddFile(string file, string? name = null)
    {
        var ext = ExtensionOf(file);
        if (PictureExtensions.Contains(ext))
        {
            Files.Add(new PackFile(string.Empty, string.Empty, name ?? Path.GetFileName(file), () => File.Exists(file) ? File.ReadAllBytes(file) : null));
            return;
        }
        var stream = File.OpenRead(file);
        open.Add(stream);
        AddArchive(stream, name ?? Path.GetFileName(file), ext, 0);
    }

    private void AddArchive(Stream stream, string name, string ext, int depth)
    {
        if (ext is ".rar" or ".7z")
        {
            var spool = new Spool();
            open.Add(spool);
            var unpacked = new List<Packed>();
            foreach (var (key, data) in PackedFiles.Read(stream, Wanted))
            {
                var at = spool.Add(data, MaxFile, disk);
                unpacked.Add(new Packed(key, () => spool.Read(at), () => spool.Open(at)));
            }
            AddRead(unpacked, name, depth);
            return;
        }
        var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        open.Add(zip);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries)
            if (!e.FullName.EndsWith('/') && !e.FullName.Contains("__MACOSX", StringComparison.Ordinal))
                entries.TryAdd(e.FullName.Replace('\\', '/'), e);
        if (entries.Keys.FirstOrDefault(k => Path.GetFileName(k).Equals("TTMPL.mpl", StringComparison.OrdinalIgnoreCase)) is { } list)
        {
            var data = entries.Keys.FirstOrDefault(k => k.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("the pack has no data");
            shown = Path.GetFileNameWithoutExtension(name);
            AddTexTools(ReadEntry(entries[list]), entries[data]);
            return;
        }
        AddRead(entries.Select(e => new Packed(e.Key, () => ReadEntry(e.Value), () => Unpack(e.Value))).ToList(), name, depth);
    }

    /// <summary>An archive inside another one, unpacked to a temporary file.</summary>
    private Stream Unpack(ZipArchiveEntry e)
    {
        var spool = new Spool();
        open.Add(spool);
        lock (e.Archive)
        {
            using var s = e.Open();
            return spool.Open(spool.Add(s, MaxFile, disk));
        }
    }

    private static bool Wanted(string name) => ExtensionOf(name) is ".json" or ".mtrl" || Extensions.Contains(ExtensionOf(name));

    /// <summary>The folder of a Penumbra mod among some files, null when there is none.</summary>
    private static string? RootOf(IEnumerable<string> names, Func<string, byte[]?> read)
    {
        var all = names.ToList();
        string? Find(string file) => all.Where(k => Path.GetFileName(k).Equals(file, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k.Length).FirstOrDefault();
        if (Find("default_mod.json") is { } old)
            return old[..^"default_mod.json".Length];
        if (Find("meta.json") is not { } meta)
            return null;
        try
        {
            return Json(read(meta))?["FileVersion"] != null ? meta[..^"meta.json".Length] : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The files of an archive: a Penumbra mod, or loose pictures and packs.</summary>
    private void AddRead(IReadOnlyList<Packed> files, string archive, int depth)
    {
        var byName = new Dictionary<string, Packed>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
            byName.TryAdd(f.Name, f);
        byte[]? Read(string name) => byName.TryGetValue(name, out var f) ? f.Read() : null;
        if (RootOf(byName.Keys, Read) is { } root)
        {
            shown = Path.GetFileNameWithoutExtension(archive);
            AddPenumbra(byName.Keys.Where(k => k.StartsWith(root, StringComparison.OrdinalIgnoreCase)).Select(k => k[root.Length..]).Where(k => !k.Contains('/')).ToList(),
                        file => Read(root + file.Replace('\\', '/').TrimStart('/')));
            return;
        }
        foreach (var f in files.Where(f => Extensions.Contains(ExtensionOf(f.Name))).Take(MaxLoose))
        {
            var ext = ExtensionOf(f.Name);
            if (PictureExtensions.Contains(ext))
                Files.Add(new PackFile(string.Empty, string.Empty, f.Name, f.Read));
            else if (depth < MaxDepth)
                try
                {
                    var stream = f.Open();
                    open.Add(stream);
                    AddArchive(stream, f.Name, ext, depth + 1);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Problems.Add($"{Path.GetFileName(f.Name)}: {ex.Message}");
                }
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry e)
    {
        lock (e.Archive)
        {
            using var s = e.Open();
            return new UnpackBudget(MaxFile).ReadAll(s, MaxFile);
        }
    }

    private static JObject? Json(byte[]? data)
    {
        if (data == null)
            return null;
        if (data.Length > MaxJson)
            throw new JsonException("the file is too big");
        using var reader = new StreamReader(new MemoryStream(data, false));
        return JObject.Parse(reader.ReadToEnd());
    }

    private void AddPenumbra(List<string> jsons, Func<string, byte[]?> read)
    {
        JObject? meta = null;
        try
        {
            meta = jsons.Any(j => j.Equals("meta.json", StringComparison.OrdinalIgnoreCase)) ? Json(read("meta.json")) : null;
        }
        catch (JsonException ex)
        {
            Problems.Add($"meta.json: {ex.Message}");
        }
        Named(meta?["Name"]?.ToString());
        void Add(string option, JToken? files)
        {
            if (files is not JObject map)
                return;
            foreach (var (game, file) in map)
                if (file?.ToString() is { Length: > 0 } relative)
                    Files.Add(new PackFile(option, game.Replace('\\', '/').ToLowerInvariant(), relative, () => read(relative), shown));
        }
        void AddGroup(JObject group)
        {
            var title = group["Name"]?.ToString() ?? string.Empty;
            foreach (var option in (group["Options"] as JArray ?? new JArray()).OfType<JObject>())
                Add($"{title}: {option["Name"]}", option["Files"]);
            var containers = (group["Containers"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            for (var i = 0; i < containers.Count; i++)
                Add($"{title}: {(containers[i]["Name"]?.ToString() is { Length: > 0 } own ? own : $"#{i + 1}")}", containers[i]["Files"]);
        }
        Add(string.Empty, (meta?["DefaultData"] as JObject)?["Files"]);
        if (jsons.Any(j => j.Equals("default_mod.json", StringComparison.OrdinalIgnoreCase)))
            Add(string.Empty, Json(read("default_mod.json"))?["Files"]);
        foreach (var group in (meta?["Groups"] as JArray ?? new JArray()).OfType<JObject>())
            AddGroup(group);
        foreach (var json in jsons.Where(j => j.StartsWith("group_", StringComparison.OrdinalIgnoreCase) && j.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                                  .OrderBy(j => j, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (Json(read(json)) is { } group)
                    AddGroup(group);
            }
            catch (JsonException ex)
            {
                Problems.Add($"{json}: {ex.Message}");
            }
        }
    }

    /// <summary>The name the mod gives itself, instead of its file's.</summary>
    private void Named(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
            shown = name;
    }

    /// <summary>The list has one mod per line (old and simple packs) or pages of groups of options (wizard packs).</summary>
    private void AddTexTools(byte[] list, ZipArchiveEntry data)
    {
        if (list.Length > MaxJson)
            throw new InvalidDataException("the list of the pack is too big");
        string text;
        using (var reader = new StreamReader(new MemoryStream(list, false)))
            text = reader.ReadToEnd();
        var found = new List<(string Option, JToken Mod)>();
        JObject? whole = null;
        try
        {
            whole = JObject.Parse(text);
        }
        catch (JsonException)
        {
        }
        if (whole != null && (whole["SimpleModsList"] is JArray || whole["ModPackPages"] is JArray))
        {
            Named(whole["Name"]?.ToString());
            found.AddRange((whole["SimpleModsList"] as JArray ?? new JArray()).Select(m => (string.Empty, m)));
            foreach (var group in (whole["ModPackPages"] as JArray ?? new JArray()).SelectMany(p => p["ModGroups"] as JArray ?? new JArray()))
                foreach (var option in group["OptionList"] as JArray ?? new JArray())
                    found.AddRange((option["ModsJsons"] as JArray ?? new JArray()).Select(m => ($"{group["GroupName"]}: {option["Name"]}", m)));
        }
        else
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                found.Add((string.Empty, JObject.Parse(line)));

        Lazy<(Stream File, Lumina.Data.SqPackStream Reader)> pack = new(() =>
        {
            var spool = new Spool();
            open.Add(spool);
            lock (data.Archive)
                using (var s = data.Open())
                {
                    var file = spool.Open(spool.Add(s, MaxTotal, disk));
                    return (file, new Lumina.Data.SqPackStream(file, Lumina.Data.Structs.PlatformId.Win32));
                }
        });
        foreach (var (option, mod) in found)
            if (mod["FullPath"]?.ToString() is { Length: > 0 } game && mod["ModOffset"]?.Value<long>() is { } offset && offset >= 0)
                Files.Add(new PackFile(option, game.Replace('\\', '/').ToLowerInvariant(), Path.GetFileName(game), () =>
                {
                    lock (pack)
                    {
                        CheckSize(pack.Value.File, offset);
                        return pack.Value.Reader.ReadFile<Lumina.Data.FileResource>(offset).Data;
                    }
                }, shown));
    }

    /// <summary>A packed file says how much memory it needs (after the size and kind of its header): refused before asking for it.</summary>
    private static void CheckSize(Stream file, long offset)
    {
        var head = new byte[12];
        if (offset > file.Length - head.Length)
            throw new InvalidDataException("the pack is cut short");
        file.Position = offset;
        file.ReadExactly(head);
        if (BitConverter.ToUInt32(head, 8) > MaxFile)
            throw new InvalidDataException("the file is too big");
    }
}
