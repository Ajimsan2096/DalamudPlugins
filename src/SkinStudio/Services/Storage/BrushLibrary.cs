using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// The brushes the user imported. Only their settings are read at the start: the full picture of a brush when it is used,
/// and its small one in the background when it is first on screen.
/// </summary>
internal sealed class BrushLibrary : IDisposable
{
    private static readonly int MaxWorkers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    private readonly string folder;
    private readonly BrushFiles files;
    private readonly HashSet<string> unreadable = new();

    private readonly Dictionary<string, IDalamudTextureWrap> thumbs = new();
    private readonly HashSet<string> thumbsAsked = new();
    // The last one asked for goes first: it is what is on screen after scrolling.
    private readonly ConcurrentStack<string> thumbsPending = new();
    private readonly ConcurrentDictionary<string, BrushThumb?> thumbsMade = new();
    private int workers;
    private volatile bool disposed;

    /// <summary>The list with what is worked out from it, replaced as one (an import ends on another thread).</summary>
    private sealed class Shelf
    {
        public readonly List<BrushStamp> Tips;
        public readonly Dictionary<string, BrushStamp> ById = new();
        public readonly List<(string Pack, List<BrushStamp> Tips)> Packs;

        public Shelf(List<BrushStamp> tips)
        {
            Tips = tips;
            foreach (var t in tips)
                ById.TryAdd(t.Id, t);
            Packs = tips.GroupBy(t => t.Pack).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => (g.Key, g.ToList())).ToList();
        }
    }

    private volatile Shelf shelf = new(new());

    private List<BrushStamp> tips
    {
        get => shelf.Tips;
        set => shelf = new Shelf(value);
    }

    /// <summary>Another list each time a brush is added, removed or moved to another pack.</summary>
    public IReadOnlyList<BrushStamp> Tips => tips;

    public IReadOnlyList<(string Pack, List<BrushStamp> Tips)> Packs => shelf.Packs;

    public bool Importing { get; private set; }

    public BrushLibrary(string folder)
    {
        this.folder = folder;
        files = new BrushFiles(folder);
        Load();
    }

    public void Dispose()
    {
        disposed = true;
        foreach (var t in thumbs.Values)
            t.Dispose();
        thumbs.Clear();
    }

    public BrushStamp? Find(string id) => shelf.ById.GetValueOrDefault(id);

    /// <summary>A brush with its full picture, to paint with it.</summary>
    public BrushStamp? FindLoaded(string id)
    {
        var t = Find(id);
        if (t is { Loaded: false } && !unreadable.Contains(id) && !files.ReadTip(t))
            unreadable.Add(id);
        return t;
    }

    private string IndexPath => Path.Combine(folder, "index.json");

    private void Load()
    {
        try
        {
            if (!File.Exists(IndexPath))
                return;
            var list = JsonConvert.DeserializeObject<List<BrushStamp>>(File.ReadAllText(IndexPath)) ?? new();
            // The id is the name of the brush's own file.
            list.RemoveAll(t => t == null || !SafePath.IsName(t.Id));
            var there = Directory.EnumerateFiles(folder, "*.tip").Select(f => Path.GetFileNameWithoutExtension(f)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            list.RemoveAll(t => !there.Contains(t.Id));
            var hashed = false;
            foreach (var t in list)
            {
                if (t.Pack.Length == 0)
                    t.Pack = BrushImport.PackName(Path.GetFileNameWithoutExtension(t.Source));
                // Only brushes imported by old versions; saved, so it is done once.
                if (t.Hash.Length == 0 && files.ReadTip(t))
                {
                    t.Hash = BrushStamp.HashOf(t.Width, t.Height, t.Alpha);
                    t.Alpha = Array.Empty<byte>();
                    hashed = true;
                }
            }
            tips = list;
            if (hashed)
                Save();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Body Studio: could not read the brush library");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(folder);
            AtomicFile.WriteAllText(IndexPath, JsonConvert.SerializeObject(tips, Formatting.Indented));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Body Studio: could not save the brush library");
        }
    }

    public sealed record ImportResult(List<BrushStamp> Added, int AlreadyThere, List<BrushProblem> Problems);

    public Task<ImportResult> Import(IReadOnlyList<string> paths) => Run(paths.Select(f => (f, (string?)null)).ToList());

    public Task<ImportResult> ImportFolder(string root)
    {
        var rootName = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        var paths = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 12 })
                             .Where(f => BrushImport.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()) &&
                                         !f.Contains("__MACOSX", StringComparison.Ordinal) && !Path.GetFileName(f).StartsWith("._", StringComparison.Ordinal))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                             .Select(f =>
                             {
                                 var rel = Path.GetRelativePath(root, f);
                                 var first = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                                 if (first != rel)
                                     return (f, (string?)first);
                                 var ext = Path.GetExtension(f).ToLowerInvariant();
                                 return (f, ext is ".abr" or ".brushset" || BrushImport.ArchiveExtensions.Contains(ext) ? null : (string?)rootName);
                             })
                             .ToList();
        return Run(paths);
    }

    private async Task<ImportResult> Run(List<(string File, string? Pack)> paths)
    {
        Importing = true;
        try
        {
            var problems = new List<BrushProblem>();
            var known = tips.Select(t => (t.Pack, t.Hash)).ToHashSet();
            var already = 0;
            var added = await Task.Run(async () =>
            {
                var found = new List<BrushStamp>();
                foreach (var (f, pack) in paths)
                {
                    try
                    {
                        foreach (var t in await BrushImport.FromFile(f, await File.ReadAllBytesAsync(f), b => ImageLoader.Decode(b, "SkinStudio brush"), problems, 0, pack))
                        {
                            if (!known.Add((t.Pack, t.Hash)))
                            {
                                already++;
                                continue;
                            }
                            files.WriteTip(t);
                            files.MakeThumb(t);
                            // Hundreds of full pictures would fill the memory: each is read when it is used.
                            t.Alpha = Array.Empty<byte>();
                            found.Add(t);
                        }
                    }
                    catch (Exception ex)
                    {
                        problems.Add(new BrushProblem(BrushProblemKind.Unreadable, Path.GetFileName(f), ex.Message));
                    }
                }
                return found;
            });
            tips = tips.Concat(added).ToList();
            Save();
            return new ImportResult(added, already, problems);
        }
        finally
        {
            Importing = false;
        }
    }

    public void Remove(IEnumerable<BrushStamp> gone)
    {
        var set = gone.ToHashSet();
        if (set.Count == 0)
            return;
        tips = tips.Where(x => !set.Contains(x)).ToList();
        foreach (var t in set)
        {
            if (thumbs.Remove(t.Id, out var wrap))
                wrap.Dispose();
            thumbsAsked.Remove(t.Id);
            thumbsMade.TryRemove(t.Id, out _);
            files.Delete(t.Id);
        }
        Save();
    }

    public void RenamePack(string from, string to)
    {
        to = to.Trim();
        if (to.Length == 0 || to == from)
            return;
        foreach (var t in tips.Where(t => t.Pack == from))
            t.Pack = to;
        tips = tips.ToList();
        Save();
    }

    public BrushStamp Duplicate(BrushStamp t, string name)
    {
        FindLoaded(t.Id);
        var copy = t.CopySettings();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = name;
        files.WriteTip(copy);
        var list = tips.ToList();
        list.Insert(Math.Max(0, list.IndexOf(t)) + 1, copy);
        tips = list;
        Save();
        return copy;
    }

    /// <summary>The brush's small picture, or null while it is being read in the background. Ask only for those on screen.</summary>
    public IDalamudTextureWrap? Thumb(BrushStamp t)
    {
        if (thumbs.TryGetValue(t.Id, out var wrap))
            return wrap;
        if (thumbsMade.TryGetValue(t.Id, out var made))
        {
            if (made == null)
                return null;
            if (!t.Loaded)
                (t.Width, t.Height) = (made.Width, made.Height);
            wrap = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(BrushThumb.Side, BrushThumb.Side), made.Rgba(), "SkinStudio brush");
            thumbs[t.Id] = wrap;
            thumbsMade.TryRemove(t.Id, out _);
            return wrap;
        }
        if (thumbsAsked.Add(t.Id))
            thumbsPending.Push(t.Id);
        if (!thumbsPending.IsEmpty && Volatile.Read(ref workers) < MaxWorkers)
        {
            Interlocked.Increment(ref workers);
            _ = Task.Run(MakeThumbs);
        }
        return null;
    }

    private void MakeThumbs()
    {
        try
        {
            while (!disposed && thumbsPending.TryPop(out var id))
            {
                BrushThumb? made = null;
                try
                {
                    made = files.Thumb(id);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "Body Studio: could not make a brush's small picture");
                }
                thumbsMade[id] = made;
            }
        }
        finally
        {
            Interlocked.Decrement(ref workers);
        }
    }
}
