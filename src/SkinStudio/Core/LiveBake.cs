using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public static class LayerLook
{
    private static readonly HashSet<string> Unseen = new()
    {
        nameof(Layer.Id), nameof(Layer.Name), nameof(Layer.ImagePath), nameof(Layer.ImageError), nameof(Layer.LinkId), nameof(Layer.LinkName),
        nameof(Layer.GroupId), nameof(Layer.PaintValue), nameof(Layer.Image), nameof(Layer.Mask), nameof(Layer.InkRelief), nameof(Layer.Makeup),
        nameof(Layer.CheckPlace), nameof(Layer.From), nameof(Layer.Glow), nameof(Layer.GlowOnly), nameof(Layer.GlowColour), nameof(Layer.GlowPower),
        nameof(Layer.Text), nameof(Layer.TextKey), nameof(Layer.TextSize),
    };

    private static readonly PropertyInfo[] Properties =
        typeof(Layer).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && !Unseen.Contains(p.Name)).ToArray();

    private static readonly PropertyInfo[] Kept =
        typeof(Layer).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanWrite && p.GetCustomAttribute<Newtonsoft.Json.JsonIgnoreAttribute>() == null).ToArray();

    /// <summary>Whether everything that is saved with the project is equal.</summary>
    public static bool Stored(Layer a, Layer b) =>
        a.Text != null && b.Text != null ? Kept.All(p => Drawn.Contains(p.Name) || Equals(p.GetValue(a), p.GetValue(b))) && Near(a.Size, a, b.Size, b) && Near(a.WorldSize, a, b.WorldSize, b)
                                         : Kept.All(p => Equals(p.GetValue(a), p.GetValue(b)));

    /// <summary>What changes by itself when the picture of a text is drawn. Its size does too, but not that of its letters.</summary>
    private static readonly HashSet<string> Drawn = new() { nameof(Layer.TextKey), nameof(Layer.TextSize), nameof(Layer.ImagePath), nameof(Layer.Size), nameof(Layer.WorldSize) };

    private static bool Near(Vector2 a, Layer of, Vector2 b, Layer other)
    {
        // One that has no picture yet has no size either.
        if (of.TextSize == Vector2.Zero || other.TextSize == Vector2.Zero)
            return true;
        a /= of.TextSize;
        b /= other.TextSize;
        return Vector2.Distance(a, b) <= 1e-4f * MathF.Max(a.Length(), b.Length());
    }

    /// <summary>Whether both paint the same, leaving aside their picture and mask.</summary>
    public static bool Same(Layer a, Layer b) => Properties.All(p => Equals(p.GetValue(a), p.GetValue(b)));
}

/// <summary>A painted texture that is kept, and repainted only where its layers changed.</summary>
public sealed class LiveBake
{
    private sealed record Entry(Layer Layer, Baker.Prepared Prepared, Seen Image, Seen Mask);

    private readonly LayerKind kind;
    private readonly IReadOnlyList<BakeSurface> surfaces;
    private readonly RgbaImage original;
    private readonly HashSet<Guid> reached = new();
    private List<Entry> shown = new();
    private readonly TileSet owed;
    private BakeOptions? last;
    /// <summary>The alpha of <see cref="Output"/> is light, not what the skin's own alpha meant.</summary>
    private bool dark;

    public RgbaImage Output { get; }
    public RgbaImage Original => original;
    public IReadOnlyCollection<Guid> Reached => reached;
    /// <summary>Whether a layer left light on it. Without any, a normal map keeps the alpha it had.</summary>
    public bool Lit { get; private set; }
    /// <summary>Whether any texel is not as it was.</summary>
    public bool Changed => !Output.Pixels.AsSpan().SequenceEqual(original.Pixels);

    public LiveBake(RgbaImage original, LayerKind kind, IReadOnlyList<BakeSurface> surfaces)
    {
        this.original = original;
        this.kind = kind;
        this.surfaces = surfaces;
        Output = new RgbaImage { Width = original.Width, Height = original.Height, Pixels = (byte[])original.Pixels.Clone() };
        TileLog.Continue(original.Pixels, Output.Pixels, original.Width, original.Height);
        owed = new TileSet(original.Width, original.Height);
    }

    public bool From(RgbaImage image, IReadOnlyList<BakeSurface> on) => ReferenceEquals(image, original) && on.SequenceEqual(surfaces);

    /// <summary>Repaints what changed since the last call and returns those squares.</summary>
    public TileSet Update(IEnumerable<Layer> layers, BakeOptions options, CancellationToken ct = default)
    {
        var next = new List<Entry>();
        foreach (var l in Baker.Shown(layers, kind))
        {
            var image = Seen.Now(l.Image!.Pixels);
            var mask = Seen.Now(l.Mask?.Alpha);
            RgbaImage? relief = null;
            if (options.KeepInk && l.FromInk && !Baker.InkReady(l) && shown.Find(e => Continues(e, l, image)) is { } before)
                (relief, image) = (before.Prepared.Image, before.Image);
            next.Add(new Entry(l, Baker.Prepare(l, options, surfaces, relief), image, mask));
        }
        if (last != null && (last.GameNormalGreenDown != options.GameNormalGreenDown || last.Dark != options.Dark))
            owed.Add(new TileSet(owed.Width, owed.Height, true));
        last = options;
        var redone = new List<Baker.Prepared>();
        var (head, tail) = Matching(shown, next);
        for (var i = 0; i < shown.Count; i++)
            if (i >= head && i < shown.Count - tail)
                redone.Add(shown[i].Prepared);
        for (var i = 0; i < next.Count; i++)
        {
            if (i >= head && i < next.Count - tail)
            {
                redone.Add(next[i].Prepared);
                continue;
            }
            var old = shown[i < head ? i : i - next.Count + shown.Count];
            if (Partial(old, next[i], owed))
                continue;
            redone.Add(old.Prepared);
            redone.Add(next[i].Prepared);
        }
        for (var i = 0; i < redone.Count; i += Baker.MaxLayers)
            Baker.AddReach(owed, surfaces, redone.Skip(i).Take(Baker.MaxLayers).ToArray(), Math.Max(0f, options.RimTexels));
        foreach (var p in redone)
            reached.Remove(p.Layer.Id);
        shown = next;

        var tiles = new TileSet(owed.Width, owed.Height);
        tiles.Add(owed);
        if (!tiles.Any)
            return tiles;
        if (options.Dark && !dark)
            Baker.NoLight(Output.Pixels);
        Baker.Paint(original, Output.Pixels, kind, surfaces, next.Select(e => e.Prepared).ToArray(), options, tiles, reached, ct);
        Lit = options.Dark ? Baker.HasLight(Output) : next.Any(e => e.Layer.Lights && reached.Contains(e.Layer.Id));
        if (options.Dark && !Lit)
            Baker.CopyAlpha(original, Output);
        if (dark != (options.Dark && Lit))
            tiles = new TileSet(tiles.Width, tiles.Height, true);
        dark = options.Dark && Lit;
        owed.Clear();
        var log = TileLog.Of(Output.Pixels, Output.Width, Output.Height);
        log.Touch(tiles);
        log.Commit();
        return tiles;
    }

    private static bool Continues(Entry before, Layer l, Seen image) =>
        before.Layer.Id == l.Id && before.Layer.Mirror == l.Mirror && Baker.SameInk(before.Layer, l) && image.Since(before.Image, l.Image!.Width, l.Image.Height) != null;

    private static (int Head, int Tail) Matching(List<Entry> a, List<Entry> b)
    {
        if (a.Count == b.Count)
            return (a.Count, 0);
        int head = 0, tail = 0, n = Math.Min(a.Count, b.Count);
        while (head < n && SameLook(a[head], b[head]))
            head++;
        while (tail < n - head && SameLook(a[a.Count - 1 - tail], b[b.Count - 1 - tail]))
            tail++;
        return (head, tail);
    }

    private static bool SameLook(Entry a, Entry b) => a.Layer.Id == b.Layer.Id && LayerLook.Same(a.Layer, b.Layer);

    /// <summary>Adds only the squares that differ; false when the layer has to be repainted whole.</summary>
    private static bool Partial(Entry old, Entry now, TileSet tiles)
    {
        if (old.Layer.Id != now.Layer.Id || !LayerLook.Same(old.Layer, now.Layer))
            return false;
        var same = now.Image.Same(old.Image);
        if (same && now.Mask.Same(old.Mask))
            return true;
        var l = now.Layer;
        if (l.Mode != PlacementMode.Uv || l.Tiled || l.Bender.Active || l.FromInk || l.Age > 0 || l.Size != old.Layer.Size)
            return false;
        if (l.Image!.Width != old.Layer.Image!.Width || l.Image.Height != old.Layer.Image.Height)
            return false;
        var projection = new Projection(l);
        if (!same)
        {
            if (now.Image.Since(old.Image, l.Image.Width, l.Image.Height) is not { } image)
                return false;
            Place(image, projection, tiles, l.FromHeight ? 2 : 1);
        }
        if (now.Mask.Same(old.Mask))
            return true;
        if (l.Mask is not { } m || old.Layer.Mask is not { } om || om.Width != m.Width || om.Height != m.Height || now.Mask.Since(old.Mask, m.Width, m.Height) is not { } mask)
            return false;
        Place(mask, projection, tiles, 1);
        return true;
    }

    private static void Place(TileSet from, Projection projection, TileSet to, int grow)
    {
        foreach (var (x0, y0, x1, y1) in from.Rects())
        {
            Vector2 lo = new((x0 - grow) / (float)from.Width, (y0 - grow) / (float)from.Height), hi = new((x1 + 1 + grow) / (float)from.Width, (y1 + 1 + grow) / (float)from.Height);
            Vector2 a = projection.ToUv(lo), b = projection.ToUv(new Vector2(hi.X, lo.Y)), c = projection.ToUv(hi), d = projection.ToUv(new Vector2(lo.X, hi.Y));
            var size = new Vector2(to.Width, to.Height);
            var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)) * size;
            var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d)) * size;
            to.Add((int)MathF.Floor(min.X) - 1, (int)MathF.Floor(min.Y) - 1, (int)MathF.Ceiling(max.X) + 1, (int)MathF.Ceiling(max.Y) + 1);
        }
    }
}
