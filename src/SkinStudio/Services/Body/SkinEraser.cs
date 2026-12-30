using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>Looks for the skin under a tattoo among the installed mods, in the background. It belongs to the window's thread.</summary>
internal sealed class SkinEraser : IDisposable
{
    internal sealed record Ready(LayerKind Kind, string File, int Width, int Height);

    /// <summary>Each picture takes tens of megabytes while it is compared.</summary>
    private const int AtOnce = 2;
    private const int MaxLoose = 40;

    /// <summary>One look for one skin: what is late of an earlier one stays in it.</summary>
    private sealed class Search
    {
        public required BodyScan Scan;
        public required SkinGroup Skin;
        public required string Root;
        public required bool OwnMod;
        public readonly CancellationTokenSource Stop = new();
        public readonly List<CleanSkin> Found = new();
        public readonly List<ModPack> Packs = new();
        public readonly List<Task> Tasks = new();
        public string? Error;
        public int Revision;

        public void Add(CleanSkin skin)
        {
            lock (Found)
            {
                Found.Add(skin);
                Revision++;
            }
        }

        public void End()
        {
            Stop.Cancel();
            Task.WhenAll(Tasks).ContinueWith(t =>
            {
                _ = t.Exception;
                foreach (var p in Packs)
                    p.Dispose();
            }, TaskScheduler.Default);
        }
    }

    private Search? now;
    private List<(CleanSkin Skin, bool PaintedOn)> shown = new();
    private int shownRevision;

    public bool Busy => now?.Tasks.Any(t => !t.IsCompleted) == true;
    public string? Error => now?.Error;

    /// <summary>What was found, the best first.</summary>
    public IReadOnlyList<(CleanSkin Skin, bool PaintedOn)> Found
    {
        get
        {
            if (now is not { } s)
                return Array.Empty<(CleanSkin, bool)>();
            lock (s.Found)
                if (s.Revision != shownRevision)
                    (shown, shownRevision) = (CleanSkinFinder.Order(s.Found, s.OwnMod), s.Revision);
            return shown;
        }
    }

    public bool Looked(BodyScan scan, SkinGroup skin) => now is { } s && s.Scan == scan && s.Skin == skin;

    /// <param name="on">The folders of the mods that are on: the only ones looked into.</param>
    public void Look(BodyScan scan, SkinGroup skin, string root, IReadOnlySet<string> on)
    {
        Close();
        var owner = CleanSkinFinder.OwnerOf(root, skin.Diffuse!.Source);
        var s = now = new Search { Scan = scan, Skin = skin, Root = root, OwnMod = scan.SavedMods.Any(m => string.Equals(m.Folder, owner, StringComparison.OrdinalIgnoreCase)) };
        Run(s, () => LookIn(s, on));
    }

    /// <summary>Also looks in mods that are not installed, and in loose pictures.</summary>
    public void Open(IReadOnlyList<string> files)
    {
        if (now is not { } s)
            return;
        Run(s, () =>
        {
            var pack = ModPack.Open(files);
            lock (s.Packs)
                s.Packs.Add(pack);
            var before = Count(s);
            var pieces = CleanSkinFinder.In(pack, s.Skin, s.Root, true);
            foreach (var p in pieces.Take(MaxLoose))
                Try(s, p, p.Colour.Pack.Length > 0 ? p.Colour.Pack : Path.GetFileName(p.Colour.Name));
            if (Count(s) == before)
                s.Error = Text.T("Nothing in that file fits this skin: it has to be the same texture, laid out the same way, and not the one you are wearing.",
                                 "Nada de ese archivo sirve para esta piel: tiene que ser la misma textura, con la misma distribución, y no la que llevas puesta.");
        });
    }

    private static int Count(Search s)
    {
        lock (s.Found)
            return s.Found.Count;
    }

    private static void Run(Search s, Action work)
    {
        s.Error = null;
        s.Tasks.Add(Task.Run(() =>
        {
            try
            {
                work();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: looking for clean skin");
                s.Error = ex.GetBaseException().Message;
            }
        }));
    }

    private static void LookIn(Search s, IReadOnlySet<string> on)
    {
        var path = s.Skin.Diffuse!.GamePath;
        if (CleanSkinFinder.OfGame(s.Skin, s.Root, new GameFiles(null, p => p).Read) is { } game)
            Try(s, game, string.Empty);
        if (s.Root.Length == 0 || !Directory.Exists(s.Root))
            return;
        Parallel.ForEach(on.Select(m => Path.Combine(s.Root, m)).Where(Directory.Exists), new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = s.Stop.Token }, folder =>
        {
            try
            {
                // What Body Studio saved has its own layers on it.
                if (File.Exists(Path.Combine(folder, ProjectFile.Folder, ProjectFile.File)) ||
                    !Directory.EnumerateFiles(folder, "*.json").Any(j => CleanSkinFinder.Mentions(File.ReadAllText(j), path)))
                    return;
                // The files of a folder are only opened while they are read: there is nothing to keep.
                using var pack = ModPack.Open(new[] { folder });
                foreach (var p in CleanSkinFinder.In(pack, s.Skin, s.Root))
                    Try(s, p, pack.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiagLog.Debug(ex, $"Body Studio: could not look into {folder}");
            }
        });
    }

    private static void Try(Search s, (PackFile Colour, PackFile? Relief, PackFile? Shine) files, string mod)
    {
        s.Stop.Token.ThrowIfCancellationRequested();
        try
        {
            if (CleanSkinFinder.Compare(s.Skin, files, MakeupImport.Read(files.Colour).Result, mod) is { } skin)
                s.Add(skin);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DiagLog.Debug(ex, $"Body Studio: a skin of {mod} could not be read");
        }
    }

    /// <summary>Copies the pictures of a skin for the layers, so they last without the mod. The relief and the shine only if they change.</summary>
    public Task<List<Ready>> Prepare(CleanSkin skin)
    {
        if (now is not { } s)
            return Task.FromResult(new List<Ready>());
        var task = Task.Run(async () =>
        {
            var ready = new List<Ready>();
            foreach (var (kind, file) in new[] { (LayerKind.Mask, skin.Shine), (LayerKind.Color, skin.Colour), (LayerKind.Normal, skin.Relief) })
            {
                if (file == null || s.Skin.TextureFor(kind)?.Image is not { } worn)
                    continue;
                RgbaImage picture;
                byte[] data;
                try
                {
                    picture = await MakeupImport.Read(file);
                    data = file.Read() ?? throw new FileNotFoundException(file.Name);
                }
                catch (Exception ex) when (kind != LayerKind.Color && ex is not OutOfMemoryException)
                {
                    DiagLog.Warning(ex, $"Body Studio: the {kind} of a clean skin could not be read");
                    continue;
                }
                if (kind != LayerKind.Color && (!CleanSkinFinder.SameShape(worn, picture) || !CleanSkinFinder.Differ(worn, picture)))
                    continue;
                var extension = file.GamePath.Length > 0 ? ".tex" : Path.GetExtension(file.Name).ToLowerInvariant();
                ready.Add(new Ready(kind, MakeupFiles.Keep(data, extension), picture.Width, picture.Height));
            }
            return ready;
        });
        s.Tasks.Add(task);
        return task;
    }

    /// <summary>Forgets what was found.</summary>
    public void Close()
    {
        now?.End();
        now = null;
        (shown, shownRevision) = (new(), 0);
    }

    public void Dispose() => Close();
}
