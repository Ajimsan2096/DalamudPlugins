using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Security;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <param name="Style">The text to draw: a character no font has may have been changed for its plain one.</param>
/// <param name="Missing">The characters that will come out as an empty box.</param>
/// <param name="Offline">Some font could not be downloaded, so trying again may give another result.</param>
internal sealed record ReadyText(TextStyle Style, TextFonts Fonts, IReadOnlyList<string> Missing, bool Offline);

/// <summary>The font of a text isn't here and can't be brought.</summary>
internal sealed class NoFontException : Exception
{
    public FontChoice Font { get; }
    public bool NotAllowed => InnerException is FontsNotAllowedException;

    public NoFontException(FontChoice font, Exception? inner) : base("the font is not available: " + font.Family, inner) => Font = font;
}

/// <summary>
/// The fonts for text layers: the online library, the files the user added and those installed on the computer. For each text
/// it finds the font chosen and, for the characters it doesn't have, others that do.
/// </summary>
internal sealed class FontStore : IDisposable
{
    private const int MaxFaces = 60, MaxOthers = 24;
    private const long MaxFile = 80L * 1024 * 1024, MaxZip = 400L * 1024 * 1024;
    public static readonly string[] Extensions = { ".ttf", ".otf", ".ttc", ".otc", ".woff", ".woff2" };

    private static readonly int[] AllWeights = { 100, 200, 300, 400, 500, 600, 700, 800, 900 };

    private readonly string mine;
    private readonly IReadOnlyList<string> systemFolders;
    private readonly Dictionary<string, (TextFace Face, long Used)> faces = new(StringComparer.OrdinalIgnoreCase);
    private long uses;

    private sealed record LocalFace(string Path, FontFace Face);

    /// <summary>Those of one place, replaced as one: they are read on another thread.</summary>
    private sealed record Shelf(IReadOnlyList<FontFamilyInfo> Families, Dictionary<string, List<LocalFace>> Faces)
    {
        public static readonly Shelf Empty = new(Array.Empty<FontFamilyInfo>(), new());
    }

    private volatile Shelf own = Shelf.Empty, installed = Shelf.Empty;
    private volatile IReadOnlyList<FontFamilyInfo> online = Array.Empty<FontFamilyInfo>();
    private Task? listing;
    private readonly Lazy<Task> reading;

    public OnlineFonts Library { get; }

    /// <summary>The names of the online fonts, already drawn.</summary>
    public FontSamples Samples { get; }

    public IReadOnlyList<FontFamilyInfo> Online => online;
    public IReadOnlyList<FontFamilyInfo> Mine => own.Families;
    public IReadOnlyList<FontFamilyInfo> Installed => installed.Families;

    /// <summary>Goes up when a list changes.</summary>
    public int Revision { get; private set; }

    public bool Listing => listing is { IsCompleted: false } || reading is { IsValueCreated: true, Value.IsCompleted: false };

    /// <summary>The list of online fonts couldn't be downloaded.</summary>
    public bool ListFailed { get; private set; }

    public FontStore(string folder, OnlineFonts? library = null, IReadOnlyList<string>? systemFolders = null)
    {
        mine = Path.Combine(folder, "mine");
        Library = library ?? new OnlineFonts(Path.Combine(folder, "online"));
        Samples = new FontSamples(Path.Combine(folder, "samples.bin"), (url, most, good) => Library.Download(url, most, good));
        this.systemFolders = systemFolders ?? new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"),
        };
        reading = new Lazy<Task>(() => Task.Run(() =>
        {
            own = ReadShelf(new[] { mine }, FontSource.Mine);
            Revision++;
            installed = ReadShelf(this.systemFolders, FontSource.System);
            Revision++;
        }));
    }

    public void Dispose() => Library.Dispose();

    /// <summary>Reads the lists if they weren't read yet.</summary>
    public void Prepare()
    {
        _ = reading.Value;
        Samples.Prepare();
        if (listing != null)
            return;
        listing = Task.Run(async () =>
        {
            var saved = Library.SavedList(out var old);
            if (saved != null)
            {
                online = saved;
                Revision++;
            }
            if (saved == null || old)
                await Refresh().ConfigureAwait(false);
        });
    }

    public Task Retry()
    {
        Samples.Prepare(true);
        return listing = Task.Run(Refresh);
    }

    private readonly HashSet<(FontSource, string, int, bool)> warmed = new();

    /// <summary>Brings the font of a text that is likely to be used next, so there is no wait when it is.</summary>
    public void Warm(TextStyle style)
    {
        var f = style.Font;
        lock (warmed)
            if (f.Source != FontSource.Online || !Library.Allowed() || !warmed.Add((f.Source, f.Id, f.Weight, f.Italic)))
                return;
        Task.Run(async () =>
        {
            try
            {
                await Open(style).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DiagLog.Debug(ex, "Body Studio: a font could not be brought beforehand");
                lock (warmed)
                    warmed.Remove((f.Source, f.Id, f.Weight, f.Italic));
            }
        });
    }

    private async Task Refresh()
    {
        ListFailed = false;
        try
        {
            online = await Library.List().ConfigureAwait(false);
            Revision++;
        }
        catch (Exception ex)
        {
            ListFailed = online.Count == 0;
            DiagLog.Debug(ex, "Body Studio: the list of fonts could not be downloaded");
        }
    }

    public FontFamilyInfo? Find(FontChoice f) => f.Source switch
    {
        FontSource.Online => online.FirstOrDefault(i => i.Id == f.Id),
        FontSource.Mine => own.Families.FirstOrDefault(i => Same(i.Family, f.Family)),
        _ => installed.Families.FirstOrDefault(i => Same(i.Family, f.Family)),
    };

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- files of the user and of the computer

    private static Shelf ReadShelf(IReadOnlyList<string> folders, FontSource source)
    {
        var found = new Dictionary<string, List<LocalFace>>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.Where(f => f.Length > 0 && Directory.Exists(f)))
            foreach (var path in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = source == FontSource.System, MaxRecursionDepth = 4 }))
            {
                if (!Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                    continue;
                foreach (var face in FacesOf(path))
                {
                    // Copies of others for writing in columns.
                    if (face.Family.StartsWith('@'))
                        continue;
                    if (!found.TryGetValue(face.Family, out var list))
                        found[face.Family] = list = new List<LocalFace>();
                    list.Add(new LocalFace(path, face));
                }
            }
        var families = found.Select(f => new FontFamilyInfo
        {
            Source = source,
            Id = f.Key,
            Family = f.Key,
            Weights = f.Value.SelectMany(x => x.Face.Variable ? AllWeights : new[] { x.Face.Weight }).Distinct().Order().ToArray(),
            HasItalic = f.Value.Any(x => x.Face.Italic),
        }).OrderBy(f => f.Family, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new Shelf(families, found);
    }

    private static IReadOnlyList<FontFace> FacesOf(string path)
    {
        try
        {
            if (!Path.GetExtension(path).StartsWith(".woff", StringComparison.OrdinalIgnoreCase))
            {
                using var file = File.OpenRead(path);
                return FontFile.Faces(file);
            }
            using var unpacked = new MemoryStream(FontFile.Unpacked(File.ReadAllBytes(path)));
            return FontFile.Faces(unpacked);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: a font file can't be read");
            return Array.Empty<FontFace>();
        }
    }

    public sealed record ImportResult(IReadOnlyList<string> Families, IReadOnlyList<string> Failed);

    /// <summary>Copies fonts to the plugin's folder, also those inside a .zip as font pages give them.</summary>
    public Task<ImportResult> Import(IReadOnlyList<string> paths) => Task.Run(async () =>
    {
        await reading.Value.ConfigureAwait(false);
        var families = new List<string>();
        var failed = new List<string>();
        foreach (var path in paths)
        {
            var before = families.Count;
            try
            {
                if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using var zip = ZipFile.OpenRead(path);
                    var left = MaxZip;
                    foreach (var entry in zip.Entries.Where(e => Extensions.Contains(Path.GetExtension(e.Name).ToLowerInvariant()) && !e.FullName.StartsWith("__MACOSX", StringComparison.Ordinal)).Take(400))
                    {
                        using var from = entry.Open();
                        var data = ReadAll(from, Math.Min(MaxFile, left));
                        left -= data.Length;
                        if (Add(data, Path.GetExtension(entry.Name)) is { } name)
                            families.Add(name);
                    }
                }
                else
                {
                    using var from = File.OpenRead(path);
                    if (Add(ReadAll(from, MaxFile), Path.GetExtension(path)) is { } name)
                        families.Add(name);
                }
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: a font could not be added");
            }
            if (families.Count == before)
                failed.Add(Path.GetFileName(path));
        }
        own = ReadShelf(new[] { mine }, FontSource.Mine);
        Revision++;
        return new ImportResult(families.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), failed);
    });

    private static byte[] ReadAll(Stream from, long most)
    {
        using var made = new MemoryStream();
        var buffer = new byte[1 << 16];
        int n;
        while ((n = from.Read(buffer)) > 0)
        {
            if (made.Length + n > most)
                throw new InvalidDataException("the font is too big");
            made.Write(buffer, 0, n);
        }
        return made.ToArray();
    }

    private string? Add(byte[] data, string extension)
    {
        extension = extension.ToLowerInvariant();
        if (!FontFile.IsFont(data) || !Extensions.Contains(extension))
            return null;
        try
        {
            // Opened as a text will, so what gets in can be used.
            _ = new TextFace(data);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: a font can't be used");
            return null;
        }
        Directory.CreateDirectory(mine);
        var path = Path.Combine(mine, Convert.ToHexString(SHA256.HashData(data))[..24].ToLowerInvariant() + extension);
        if (!File.Exists(path))
            AtomicFile.WriteAllBytes(path, data);
        return FacesOf(path).FirstOrDefault()?.Family;
    }

    public void Delete(FontFamilyInfo family)
    {
        if (family.Source != FontSource.Mine || !own.Faces.TryGetValue(family.Family, out var list))
            return;
        foreach (var path in list.Select(l => l.Path).Distinct())
            if (SafePath.IsInside(mine, path))
                File.Delete(path);
        own = ReadShelf(new[] { mine }, FontSource.Mine);
        Revision++;
    }

    // ---------------------------------------------------------------- open fonts

    private TextFace? Cached(string key)
    {
        lock (faces)
        {
            if (!faces.TryGetValue(key, out var f))
                return null;
            faces[key] = (f.Face, ++uses);
            return f.Face;
        }
    }

    private TextFace Hold(string key, TextFace face)
    {
        lock (faces)
        {
            if (faces.Count >= MaxFaces)
                foreach (var old in faces.OrderBy(f => f.Value.Used).Take(MaxFaces / 4).Select(f => f.Key).ToList())
                    faces.Remove(old);
            faces[key] = (face, ++uses);
        }
        return face;
    }

    private TextFace Local(LocalFace f, int weight)
    {
        weight = f.Face.Variable ? weight : 400;
        var key = $"{f.Path}|{f.Face.Index}|{weight}";
        return Cached(key) ?? Hold(key, new TextFace(File.ReadAllBytes(f.Path), f.Face.Index, weight));
    }

    private async Task<TextFace> FromLibrary(OnlineFonts.Detail family, OnlineFonts.Chunk chunk, int weight, bool italic, CancellationToken ct)
    {
        var key = $"{family.Id}|{chunk.Name}|{weight}|{italic}";
        return Cached(key) ?? Hold(key, new TextFace(await Library.Font(family, chunk, weight, italic, ct).ConfigureAwait(false), 0, weight));
    }

    private static int Nearest(IEnumerable<int> weights, int wanted) => weights.OrderBy(w => Math.Abs(w - wanted)).ThenBy(w => w).First();

    // ---------------------------------------------------------------- the fonts of a text

    public async Task<ReadyText> Open(TextStyle style, CancellationToken ct = default)
    {
        var needed = TextLayout.Characters(style);
        var chosen = new List<TextFace>();
        var offline = false;
        var serif = false;
        // A project made on another computer: the same family may be here from another place.
        var problem = (Exception?)null;
        foreach (var source in new[] { style.Font.Source, FontSource.Mine, FontSource.System, FontSource.Online }.Distinct())
        {
            try
            {
                if (source == FontSource.Online)
                {
                    var id = style.Font.Source == FontSource.Online ? style.Font.Id : online.FirstOrDefault(o => Same(o.Family, style.Font.Family))?.Id;
                    if (id == null)
                        continue;
                    var family = await Library.Family(id, ct).ConfigureAwait(false);
                    serif = family.Serif;
                    var leans = family.OnlyItalic || style.Font.Italic && family.HasItalic;
                    var weight = Nearest(family.Weights, style.Font.Weight);
                    chosen.Add(await FromLibrary(family, family.Main, weight, leans, ct).ConfigureAwait(false));
                    offline |= !await Cover(chosen, family, needed, weight, leans, ct).ConfigureAwait(false);
                    if (style.Font.Italic && !leans)
                        style = Leaning(style);
                }
                else
                {
                    await reading.Value.WaitAsync(ct).ConfigureAwait(false);
                    if (!(source == FontSource.Mine ? own : installed).Faces.TryGetValue(style.Font.Family, out var list))
                        continue;
                    var best = list.OrderBy(f => f.Face.Italic == style.Font.Italic ? 0 : 1).ThenBy(f => Math.Abs(f.Face.Weight - style.Font.Weight)).First();
                    chosen.Add(Local(best, style.Font.Weight));
                    if (style.Font.Italic && !best.Face.Italic)
                        style = Leaning(style);
                }
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                problem ??= ex;
                chosen.Clear();
            }
        }
        if (chosen.Count == 0)
            throw new NoFontException(style.Font, problem);

        List<int> Without() => needed.Where(c => !chosen.Any(f => f.Has(c))).ToList();
        var missing = Without();
        var tried = new HashSet<string>();
        while (missing.Count > 0 && chosen.Count < MaxOthers)
        {
            ct.ThrowIfCancellationRequested();
            var next = missing.Select(c => (c, Id: FontFallbacks.For(c, needed, style.Han, serif).FirstOrDefault(id => !tried.Contains(id)))).FirstOrDefault(n => n.Id != null);
            if (next.Id == null || tried.Count > 40)
                break;
            tried.Add(next.Id);
            try
            {
                var family = await Library.Family(next.Id, ct).ConfigureAwait(false);
                offline |= !await Cover(chosen, family, missing, Nearest(family.Weights, style.Font.Weight), family.OnlyItalic, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                offline = true;
                DiagLog.Debug(ex, $"Body Studio: {next.Id} could not be brought");
                // Without a connection each of them would take its time to fail.
                if (ex is not (FileNotFoundException or InvalidDataException))
                    break;
            }
            missing = Without();
        }
        if (missing.Count > 0)
        {
            await reading.Value.WaitAsync(ct).ConfigureAwait(false);
            foreach (var name in FontFallbacks.Installed)
            {
                if (missing.Count == 0 || chosen.Count >= MaxOthers + 8)
                    break;
                if (!installed.Faces.TryGetValue(name, out var list))
                    continue;
                try
                {
                    var face = Local(list.OrderBy(f => f.Face.Italic ? 1 : 0).ThenBy(f => Math.Abs(f.Face.Weight - style.Font.Weight)).First(), style.Font.Weight);
                    if (missing.Any(face.Has))
                    {
                        chosen.Add(face);
                        missing = Without();
                    }
                }
                catch (Exception ex)
                {
                    DiagLog.Debug(ex, $"Body Studio: {name} can't be used");
                }
            }
        }
        if (missing.Count > 0)
        {
            // Letters copied from elsewhere, drawn as symbols: the plain ones say the same.
            var plain = new StringBuilder();
            foreach (var r in style.Text.EnumerateRunes())
                plain.Append(missing.Contains(r.Value) && r.ToString().Normalize(NormalizationForm.FormKC) is var k && k.EnumerateRunes().All(p => chosen.Any(f => f.Has(p.Value))) ? k : r.ToString());
            style = style with { Text = plain.ToString() };
            needed = TextLayout.Characters(style);
            missing = Without();
        }
        return new ReadyText(style, new TextFonts(chosen[0], chosen.Skip(1).ToList()), missing.Select(char.ConvertFromUtf32).ToList(), offline);
    }

    private static TextStyle Leaning(TextStyle style) => style with { Slant = Math.Clamp(style.Slant + 12, -45, 45) };

    /// <summary>Adds the files of a family that have characters no font has yet. False when one couldn't be downloaded.</summary>
    private async Task<bool> Cover(List<TextFace> chosen, OnlineFonts.Detail family, IReadOnlyCollection<int> needed, int weight, bool italic, CancellationToken ct)
    {
        var tried = new HashSet<string>();
        var good = true;
        foreach (var c in needed)
        {
            // What a file says it has is what all fonts of its kind may have, not what this one does.
            foreach (var chunk in family.With(c).Append(family.Main))
            {
                if (chosen.Any(f => f.Has(c)))
                    break;
                if (!tried.Add(chunk.Name) || tried.Count > 40)
                    continue;
                try
                {
                    var face = await FromLibrary(family, chunk, weight, italic, ct).ConfigureAwait(false);
                    if (!chosen.Contains(face) && needed.Any(n => face.Has(n) && !chosen.Any(f => f.Has(n))))
                        chosen.Add(face);
                }
                catch (FileNotFoundException)
                {
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    good = false;
                    DiagLog.Debug(ex, $"Body Studio: a part of {family.Id} could not be brought");
                }
            }
        }
        return good;
    }
}
