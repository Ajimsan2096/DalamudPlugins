using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

internal sealed record InstalledMod(string Name, string Folder);

/// <summary>What was picked to become make-up: a colour, the shine and relief that go with it, and a bare face to compare with.</summary>
internal sealed record MakeupPick(MakeupPiece? Colour, MakeupPiece? Shine, MakeupPiece? Relief, string? BareFile, BodyScan Scan);

/// <summary>
/// Opens make-up mods and prepares what is picked from them, in the background. It belongs to the window's thread:
/// <see cref="Tick"/> takes in what is ready.
/// </summary>
internal sealed class MakeupImport : IDisposable
{
    private Task<(ModPack Pack, List<MakeupLook> Looks)>? opening;
    private Task<List<InstalledMod>>? listing;
    private Task<MakeupWork>? loading;
    private MakeupPick? wanted, asked;
    private ModPack? pack;
    private (BodyScan Scan, Task<GameFace?> Face)? game;
    private bool disposed;

    public IReadOnlyList<MakeupLook> Looks { get; private set; } = Array.Empty<MakeupLook>();
    public string? PackName => pack?.Name;
    public IReadOnlyList<string> Problems => pack?.Problems ?? (IReadOnlyList<string>)Array.Empty<string>();
    public List<InstalledMod>? Installed { get; private set; }
    public MakeupWork? Work { get; private set; }
    /// <summary>What <see cref="Work"/> was made from.</summary>
    public MakeupPick? Loaded { get; private set; }
    public string? Error { get; private set; }
    public bool Opening => opening != null;
    public bool Listing => listing != null;
    public bool Loading => loading != null;

    public static SkinGroup? FaceOf(BodyScan? scan) => scan?.Groups.FirstOrDefault(g => g.Key == scan.MainFaceKey && g.Diffuse != null);

    /// <summary>The face that is worn, as mods name it: "c0801f0001".</summary>
    public static string? FaceId(BodyScan? scan) => FaceOf(scan)?.Parts.Select(p => GameFace.FaceOf(p.ModelGamePath)).FirstOrDefault(f => f != null);

    public void Open(IReadOnlyList<string> paths, string? face)
    {
        Close();
        opening = Task.Run(() =>
        {
            var p = ModPack.Open(paths);
            try
            {
                return (p, MakeupFinder.Find(p, face));
            }
            catch
            {
                p.Dispose();
                throw;
            }
        });
    }

    /// <summary>Forgets the mod that is open. Its files are let go once nothing reads them.</summary>
    public void Close()
    {
        if (opening is { } late)
            late.ContinueWith(t => t.Result.Pack.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
        opening = null;
        if (pack is { } old)
            Task.WhenAny(loading ?? Task.CompletedTask).ContinueWith(_ => old.Dispose());
        pack = null;
        Looks = Array.Empty<MakeupLook>();
        wanted = null;
        if (loading == null)
            asked = null;
        Work = null;
        Loaded = null;
        Error = null;
    }

    public void List(string modFolder)
    {
        if (listing != null)
            return;
        Error = null;
        listing = Task.Run(() => FindInstalled(modFolder));
    }

    private static List<InstalledMod> FindInstalled(string root)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<InstalledMod>();
        Parallel.ForEach(Directory.EnumerateDirectories(root), Core.Work.Calm(), folder =>
        {
            try
            {
                var jsons = Directory.GetFiles(folder, "*.json");
                if (!jsons.Any(j => MakeupFinder.Mentioned(File.ReadAllText(j))))
                    return;
                var meta = jsons.FirstOrDefault(j => Path.GetFileName(j).Equals("meta.json", StringComparison.OrdinalIgnoreCase));
                string? name = null;
                try
                {
                    name = meta == null ? null : JObject.Parse(File.ReadAllText(meta))["Name"]?.ToString();
                }
                catch (Newtonsoft.Json.JsonException)
                {
                }
                found.Add(new InstalledMod(string.IsNullOrWhiteSpace(name) ? Path.GetFileName(folder) : name, folder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiagLog.Debug(ex, $"Body Studio: could not look into {folder}");
            }
        });
        return found.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Prepares a pick; the last one asked for wins.</summary>
    public void Want(MakeupPick pick)
    {
        wanted = pick;
        if (loading == null && !pick.Equals(asked))
            Start(pick);
    }

    private void Start(MakeupPick pick)
    {
        asked = pick;
        Error = null;
        var original = Original(pick.Scan);
        loading = Task.Run(async () => await Prepare(pick, await original));
    }

    private Task<GameFace?> Original(BodyScan scan)
    {
        if (game is { } g && g.Scan == scan)
            return g.Face;
        var model = FaceOf(scan)?.Parts.Select(p => p.ModelGamePath).FirstOrDefault(p => GameFace.FaceOf(p) != null);
        var face = Task.Run(() =>
        {
            try
            {
                return model == null ? null : GameFace.Read(new GameFiles(null, p => p).Read, model);
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: could not read the game's own face");
                return null;
            }
        });
        game = (scan, face);
        return face;
    }

    private static async Task<MakeupWork> Prepare(MakeupPick pick, GameFace? original)
    {
        var face = FaceOf(pick.Scan) ?? throw new InvalidOperationException(Text.T("Your face was not read.", "No se ha leído tu cara."));
        var map = FaceMap.Build(face, pick.Scan.Look);
        var bare = pick.BareFile == null ? null : await ImageLoader.Load(pick.BareFile);
        var pictures = pick.Colour is { } colour
            ? new MakeupPictures
            {
                Colour = await Read(colour.File), Shine = pick.Shine == null ? null : await Read(pick.Shine.File), Relief = pick.Relief == null ? null : await Read(pick.Relief.File),
                Bare = bare, FacePaint = colour.FacePaint, Texture = colour.File.GamePath.Length > 0, Split = colour.Split,
            }
            : new MakeupPictures { Colour = face.Diffuse!.Image, Bare = bare, Texture = true, Split = face.SidesSplit };
        return new MakeupWork(face, map, pick.Scan.Colors, original, pictures);
    }

    internal static async Task<RgbaImage> Read(PackFile file)
    {
        var bytes = file.Read() ?? throw new FileNotFoundException(Text.TF("The mod does not have the file {0}.", "El mod no tiene el archivo {0}.", file.Name));
        return file.GamePath.Length > 0 || file.Name.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)
            ? TexReader.Read(bytes) : await ImageLoader.Decode(bytes, "SkinStudio make-up");
    }

    public void Tick()
    {
        if (listing is { IsCompleted: true } listed)
        {
            listing = null;
            if (listed.IsCompletedSuccessfully)
                Installed = listed.Result;
            else
                Fail(listed.Exception!);
        }
        if (opening is { IsCompleted: true } opened)
        {
            opening = null;
            if (opened.IsCompletedSuccessfully)
            {
                (pack, Looks) = opened.Result;
                foreach (var p in pack.Problems)
                    DiagLog.Info($"Body Studio: make-up mod {pack.Name}: {p}");
            }
            else
                Fail(opened.Exception!);
        }
        if (loading is { IsCompleted: true } loaded)
        {
            loading = null;
            if (asked is { } done && done.Equals(wanted))
            {
                if (loaded.IsCompletedSuccessfully)
                    (Work, Loaded) = (loaded.Result, done);
                else
                {
                    (Work, Loaded) = (null, null);
                    Fail(loaded.Exception!);
                }
            }
            else
            {
                _ = loaded.Exception;
                asked = null;
            }
            if (wanted is { } next && !next.Equals(asked))
                Start(next);
        }
    }

    /// <summary>With the window closed, forgets what was made for a body that has been read again since.</summary>
    public void LetGo(BodyScan? now)
    {
        if (loading != null)
            return;
        if (game is { } g && g.Scan != now && g.Face.IsCompleted)
            game = null;
        if (Loaded is { } made && made.Scan != now)
            (Work, Loaded) = (null, null);
        if (asked is { } a && a.Scan != now)
            asked = null;
        if (wanted is { } w && w.Scan != now)
            wanted = null;
    }

    private void Fail(AggregateException ex)
    {
        var inner = ex.GetBaseException();
        DiagLog.Warning(inner, "Body Studio: make-up");
        if (!disposed)
            Error = inner.Message;
    }

    public void Dispose()
    {
        disposed = true;
        Close();
    }
}

/// <summary>The pictures taken from mods (make-up reliefs, clean skin), which the layers read from a file.</summary>
internal static class MakeupFiles
{
    private static string Folder => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "makeup");

    public static string Write(RgbaImage picture)
    {
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, $"{Guid.NewGuid():N}.tex");
        TexWriter.Write(file, picture);
        return file;
    }

    /// <summary>Keeps a picture as it came, with its own compression.</summary>
    public static string Keep(byte[] data, string extension)
    {
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, $"{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(file, data);
        return file;
    }

    /// <summary>Deletes the pictures no layer uses, at the start, when there is nothing to undo.</summary>
    public static void RemoveOrphans(IEnumerable<Layer> layers)
    {
        try
        {
            if (!Directory.Exists(Folder))
                return;
            var used = layers.Select(l => Path.GetFileName(l.ImagePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(Folder))
                if (!used.Contains(Path.GetFileName(file)))
                    File.Delete(file);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the make-up folder");
        }
    }
}
