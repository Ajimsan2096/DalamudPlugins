using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>What a saved mod has of the layers. <paramref name="Textures"/> are only those that changed.</summary>
internal sealed record PaintedSkin(IReadOnlyList<(TextureJob Job, RgbaImage Image)> Textures, Dictionary<string, byte[]> Materials);

/// <summary>
/// Paints twice: at once for the window, only where something changed (the draft), and whole, at full size, for the game
/// when nothing has changed for a moment.
/// </summary>
internal sealed class Painter
{
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(250);
    public const int DisplaySize = 2048;

    private sealed class Session
    {
        public required BodyScan Scan { get; init; }
        public object Gate { get; } = new();
        public ConcurrentDictionary<string, RgbaImage> Originals { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<(string Path, TextureSize Size), RgbaImage> Bases { get; } = new();
        public Dictionary<string, LiveBake> Drafts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<string, LiveBake> Finals { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, TileSet> Rough { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, TileSet> Fine { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HeightReliefs Heights { get; } = new();
        public volatile Dictionary<string, RgbaImage> Shown = new(StringComparer.OrdinalIgnoreCase);
        public volatile HashSet<string> Painted = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>The light painted on each normal map that has some.</summary>
        public volatile Dictionary<string, Vector3> Lights = new(StringComparer.OrdinalIgnoreCase);
        public volatile bool Ready;
    }

    private readonly Configuration config;
    private readonly LivePreview preview;
    private readonly Func<bool> stopped;

    private Session? session;
    private volatile HashSet<Guid> offSkin = new();
    private volatile Dictionary<string, int> dropped = new(StringComparer.OrdinalIgnoreCase);

    private int wanted, drafted, finished, revision;
    private long changedAt;
    private DateTime heldAt;
    private long caughtUpAt;
    private CancellationTokenSource? cts;
    private Task? draft, final;

    public Painter(Configuration config, LivePreview preview, Func<bool> stopped)
    {
        this.config = config;
        this.preview = preview;
        this.stopped = stopped;
    }

    public int Revision => Volatile.Read(ref revision);
    public bool Baking => final is { IsCompleted: false };
    public bool Drafting => Volatile.Read(ref drafted) != Volatile.Read(ref wanted);
    /// <summary>The window has been showing something old for long enough to say so.</summary>
    public bool Late => Drafting && Environment.TickCount64 - Volatile.Read(ref caughtUpAt) > 400;

    public bool Ready => session is { Ready: true };

    public string? Error { get; private set; }
    public IReadOnlySet<Guid> OffSkin => offSkin;
    public IReadOnlyDictionary<string, int> Dropped => dropped;

    /// <summary>May be called from any thread.</summary>
    public void MarkDirty()
    {
        Volatile.Write(ref changedAt, Environment.TickCount64);
        Interlocked.Increment(ref wanted);
    }

    /// <summary>Called while something is being dragged: the game waits until it is let go.</summary>
    public void Hold() => heldAt = DateTime.UtcNow;

    public void Reset()
    {
        cts?.Cancel();
        session = null;
        dropped = new(StringComparer.OrdinalIgnoreCase);
        Interlocked.Increment(ref revision);
        MarkDirty();
    }

    /// <summary>The pictures it keeps to paint quickly, some of them more than once.</summary>
    public IEnumerable<RgbaImage> Held => session is not { } s ? Enumerable.Empty<RgbaImage>() :
        s.Finals.Values.SelectMany(b => new[] { b.Output, b.Original }).Concat(s.Originals.Values).Concat(s.Shown.Values);

    public long ReliefBytes => session?.Heights.Bytes ?? 0;

    public void Cancel() => cts?.Cancel();

    /// <summary>
    /// With the window closed, lets go of the paintings at full size, up to 128 MB for each texture. The game keeps what it shows, and the
    /// next change makes them again. False while there is something to finish first.
    /// </summary>
    public bool LetGo()
    {
        if (session is not { } s)
            return true;
        if (Baking || Drafting || finished != Volatile.Read(ref wanted))
            return false;
        s.Finals.Clear();
        WorkSize.Forget();
        preview.LetGo();
        Garbage.Tidy(true);
        return true;
    }

    public void Tick(BodyScan? scan, IEnumerable<Layer> layers)
    {
        if (scan == null)
            return;
        if (!ReferenceEquals(session?.Scan, scan))
            session = new Session { Scan = scan };
        var now = session!;
        var version = Volatile.Read(ref wanted);
        if (version == Volatile.Read(ref drafted))
            Volatile.Write(ref caughtUpAt, Environment.TickCount64);
        if (version != finished && Baking && version != finalVersion)
            cts?.Cancel();
        if ((version != Volatile.Read(ref drafted) || !now.Ready) && draft is not { IsCompleted: false })
        {
            var copy = layers.Select(l => l.Snapshot()).ToList();
            var options = new BakeOptions { GameNormalGreenDown = config.GameNormalGreenDown, Size = config.TextureSize, Heights = now.Heights, KeepInk = true };
            draft = Task.Run(() => Draft(now, copy, options, version));
            return;
        }
        if (version == finished || Drafting || Baking || Environment.TickCount64 - Volatile.Read(ref changedAt) < Rest.TotalMilliseconds ||
            DateTime.UtcNow - heldAt < HoldTime)
            return;
        var whole = layers.Select(l => l.Snapshot()).ToList();
        var token = (cts = new CancellationTokenSource()).Token;
        var full = new BakeOptions { GameNormalGreenDown = config.GameNormalGreenDown, Size = config.TextureSize, Heights = now.Heights, Calm = true };
        var live = config.LivePreview;
        var divisor = Math.Clamp(config.PreviewDivisor, 1, 4);
        finalVersion = version;
        final = Task.Run(() => Finish(now, whole, full, live, divisor, version, token));
    }

    private int finalVersion = -1;

    private void Draft(Session s, List<Layer> layers, BakeOptions options, int version)
    {
        using var time = Perf.Time(Job.Draft);
        try
        {
            lock (s.Gate)
            {
                if (!s.Ready)
                {
                    foreach (var tex in s.Scan.Skins.Concat(s.Scan.Groups).SelectMany(g => new[] { g.Diffuse, g.Normal, g.Mask }))
                        if (tex != null)
                            s.Originals.GetOrAdd(tex.GamePath, _ => ForDisplay(tex.Image));
                    s.Ready = true;
                }
                var jobs = TextureJob.Plan(s.Scan.Skins, layers);
                var painted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var shown = new Dictionary<string, RgbaImage>(StringComparer.OrdinalIgnoreCase);
                var reached = new HashSet<Guid>();
                var lights = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
                foreach (var job in jobs)
                {
                    var path = job.Texture.GamePath;
                    var from = DraftBase(s, job.Texture, options.Size);
                    if (!s.Drafts.TryGetValue(path, out var bake) || !bake.From(from, job.Surfaces))
                    {
                        s.Drafts[path] = bake = new LiveBake(from, job.Kind, job.Surfaces);
                        s.Rough.Remove(path);
                    }
                    Repaint(path, bake, job.Layers, options.With(job.Texture.Overlay, job.Body, job.Dark));
                    if (bake.Lit)
                        lights[path] = job.Light;
                    reached.UnionWith(bake.Reached);
                    painted.Add(path);
                }
                foreach (var (path, bake) in s.Drafts)
                {
                    if (!painted.Contains(path))
                        Repaint(path, bake, Array.Empty<Layer>(), options);
                    shown[path] = bake.Output;
                }
                s.Shown = shown;
                s.Painted = painted;
                s.Lights = lights;
                if (ReferenceEquals(session, s))
                    offSkin = jobs.SelectMany(j => j.Layers).Select(l => l.Id).Where(id => !reached.Contains(id)).ToHashSet();
            }

            void Repaint(string path, LiveBake bake, IReadOnlyList<Layer> on, BakeOptions with)
            {
                var tiles = bake.Update(on, with);
                if (s.Rough.TryGetValue(path, out var rough))
                    rough.Add(tiles);
                else
                    s.Rough[path] = tiles;
            }
        }
        catch (Exception ex)
        {
            s.Ready = true;
            Report(ex);
        }
        Volatile.Write(ref caughtUpAt, Environment.TickCount64);
        Volatile.Write(ref drafted, version);
        Interlocked.Increment(ref revision);
    }

    private static RgbaImage DraftBase(Session s, SkinTexture tex, TextureSize size)
    {
        if (s.Bases.TryGetValue((tex.GamePath, size), out var known))
            return known;
        var from = s.Originals.GetOrAdd(tex.GamePath, _ => ForDisplay(tex.Image));
        var (w, h) = WorkSize.For(tex.Image.Width, tex.Image.Height, size);
        while (w > DisplaySize || h > DisplaySize)
            (w, h) = (Math.Max(1, w / 2), Math.Max(1, h / 2));
        if (w > from.Width || h > from.Height)
            from = WorkSize.Resize(from, w, h);
        foreach (var old in s.Bases.Keys.Where(k => k.Path == tex.GamePath).ToList())
            s.Bases.Remove(old);
        return s.Bases[(tex.GamePath, size)] = from;
    }

    private async Task Finish(Session s, List<Layer> layers, BakeOptions options, bool live, int divisor, int version, CancellationToken ct)
    {
        using var time = Perf.Time(Job.Final);
        try
        {
            var jobs = TextureJob.Plan(s.Scan.Skins, layers);
            var result = new Dictionary<string, RgbaImage>(StringComparer.OrdinalIgnoreCase);
            var lights = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in jobs)
            {
                var path = job.Texture.GamePath;
                var from = WorkSize.Base(job.Texture.Image, options.Size);
                if (!s.Finals.TryGetValue(path, out var bake) || !bake.From(from, job.Surfaces))
                    s.Finals[path] = bake = new LiveBake(from, job.Kind, job.Surfaces);
                var tiles = bake.Update(job.Layers, options.With(job.Texture.Overlay, job.Body, job.Dark), ct);
                if (bake.Lit)
                    lights[path] = job.Light;
                if (s.Fine.TryGetValue(path, out var fine) && fine.Width == tiles.Width && fine.Height == tiles.Height)
                    fine.Add(tiles);
                else
                    s.Fine[path] = tiles;
                result[path] = bake.Output;
            }
            foreach (var path in s.Finals.Keys.Where(p => !result.ContainsKey(p)).ToList())
                s.Finals.TryRemove(path, out _);
            ct.ThrowIfCancellationRequested();
            Settle(s, result, version);
            var problems = new List<string>();
            var materials = MaterialJob.Plan(s.Scan.Groups, layers, problems, lights);
            foreach (var p in problems)
                DiagLog.Warning($"Body Studio: could not change a material: {p}");
            ct.ThrowIfCancellationRequested();
            var facePaints = jobs.Where(j => j.Texture.Overlay).Select(j => j.Texture.GamePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = live && (result.Count > 0 || materials.Count > 0) ? preview.Write(result, materials, divisor, s.Scan.FaceSplit?.Complete(result.Keys, materials.Keys), facePaints, lights) : null;
            ct.ThrowIfCancellationRequested();
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (stopped() || ct.IsCancellationRequested)
                    return;
                dropped = jobs.Where(j => j.Dropped > 0).ToDictionary(j => j.Texture.GamePath, j => j.Dropped, StringComparer.OrdinalIgnoreCase);
                finished = version;
                Error = null;
                if (!config.LivePreview)
                    return;
                if (files == null)
                    preview.Stop();
                else
                    preview.Show(s.Scan.Collection, files);
            });
            ct.ThrowIfCancellationRequested();
            preview.Clean(files);
            Garbage.Tidy();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            finished = version;
            Report(ex);
        }
    }

    /// <summary>Shows the full-size painting where the window had the draft.</summary>
    private void Settle(Session s, Dictionary<string, RgbaImage> finals, int version)
    {
        lock (s.Gate)
        {
            if (Volatile.Read(ref wanted) != version || Volatile.Read(ref drafted) != version)
                return;
            foreach (var (path, image) in finals)
            {
                if (!s.Drafts.TryGetValue(path, out var bake))
                    continue;
                var tiles = s.Fine.Remove(path, out var fine) ? fine.Scaled(bake.Output.Width, bake.Output.Height) : new TileSet(bake.Output.Width, bake.Output.Height);
                if (s.Rough.Remove(path, out var rough))
                    tiles.Add(rough);
                if (tiles.Any)
                    WorkSize.Reduce(image, bake.Output, tiles);
            }
        }
        Interlocked.Increment(ref revision);
    }

    private void Report(Exception ex)
    {
        DiagLog.Warning(ex, "Body Studio: painting failed");
        if (!stopped())
            Plugin.Framework.RunOnFrameworkThread(() => Error = ex.Message);
    }

    /// <summary>The texture as it is shown now, or null while it is being prepared.</summary>
    public RgbaImage? Display(SkinTexture tex) =>
        session is not { Ready: true } s ? null : s.Shown.TryGetValue(tex.GamePath, out var img) ? img : Original(tex);

    public RgbaImage? Original(SkinTexture tex) => session is { Ready: true } s ? s.Originals.GetOrAdd(tex.GamePath, _ => ForDisplay(tex.Image)) : null;

    public RgbaImage? PaintedDisplay(SkinTexture tex) =>
        session is { } s && s.Painted.Contains(tex.GamePath) ? s.Shown.GetValueOrDefault(tex.GamePath) : null;

    /// <summary>The light a skin gives off as it is painted now, or its own.</summary>
    public Vector3? Light(SkinGroup skin, bool before = false) =>
        !before && skin.Normal is { } n && session is { } s && s.Lights.TryGetValue(n.GamePath, out var painted) ? painted : SkinGlow.Own(skin)?.Value;

    private static RgbaImage ForDisplay(RgbaImage src)
    {
        var px = src.Pixels;
        int w = src.Width, h = src.Height;
        while (w > DisplaySize || h > DisplaySize)
            (px, w, h) = TexWriter.Downsample(px, w, h);
        return ReferenceEquals(px, src.Pixels) ? src : new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    /// <summary>
    /// What the mod would weigh with each <see cref="TextureSize"/>, from what is painted now. Compares whole textures:
    /// not for the game's thread.
    /// </summary>
    public IReadOnlyList<ModWeight>? Weigh(IReadOnlyList<Layer> layers)
    {
        if (session is not { Ready: true } s)
            return null;
        List<SkinTexture> painted;
        lock (s.Gate)
            painted = TextureJob.Plan(s.Scan.Skins, layers).Select(j => j.Texture)
                                .Where(t => s.Drafts.TryGetValue(t.GamePath, out var draft) && draft.Changed).ToList();
        var materials = MaterialJob.Plan(s.Scan.Groups, layers, null, s.Lights);
        return Enum.GetValues<TextureSize>().Select(size => ModWeight.Of(painted, materials, s.Scan.FaceSplit, size)).ToList();
    }

    public Task<PaintedSkin> PaintForSave(BodyScan scan, IEnumerable<Layer> layers)
    {
        var copy = layers.Select(l => l.Snapshot()).ToList();
        var options = new BakeOptions { GameNormalGreenDown = config.GameNormalGreenDown, Size = config.TextureSize };
        return Task.Run(() =>
        {
            var textures = new List<(TextureJob Job, RgbaImage Image)>();
            var lights = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
            foreach (var job in TextureJob.Plan(scan.Skins, copy))
            {
                var image = job.Bake(options, CancellationToken.None);
                if (job.Lit)
                    lights[job.Texture.GamePath] = job.Light;
                if (Changed(job, image, options))
                    textures.Add((job, image));
            }
            var problems = new List<string>();
            var materials = MaterialJob.Plan(scan.Groups, copy, problems, lights);
            if (problems.Count > 0)
                throw new InvalidOperationException(string.Join("\n", problems));
            return new PaintedSkin(textures, materials);
        });
    }

    /// <summary>A sticker is painted on every skin it could reach. Those it doesn't would only make the mod heavier, and hide other mods.</summary>
    private static bool Changed(TextureJob job, RgbaImage painted, BakeOptions options) =>
        !painted.Pixels.AsSpan().SequenceEqual(WorkSize.Base(job.Texture.Image, options.Size).Pixels);
}
