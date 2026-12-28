using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <param name="Into">What takes its place, from below to above. Empty when nothing of it reaches the other body.</param>
/// <param name="Covered">How much of what it paints has a place on the other body, from 0 to 1.</param>
public sealed record MovedLayer(Guid Id, List<Layer> Into, float Covered);

/// <summary>
/// Brings layers made on one body to another whose textures are laid out in another way: each point goes to the nearest one
/// of the other body. A picture that only has to be moved, turned or resized stays a picture; any other, and what was
/// painted, is painted again on the other texture.
/// </summary>
public static class BodyMove
{
    /// <summary>From this much of a layer on, what is missing is not worth a word.</summary>
    public const float Whole = 0.97f;

    private const float SameReach = 0.08f, OtherReach = 0.14f;
    /// <summary>Beyond the edge of the other body, nothing is painted: only this much, so no line shows (metres).</summary>
    private const float PastEdge = 0.01f;
    private const float Fit = 0.03f;
    private const int Points = 700, MinSide = 1024;
    private const float Rim = 3f;
    private const float CullCell = 0.05f;
    private const float Level = PaintCanvas.FlatHeight / 255f;

    private enum Ink
    {
        Picture,
        Height,
        Normals,
    }

    private sealed class Job
    {
        public required Layer Layer;
        public required Projection Projection;
        public required RgbaImage Source;
        public required Adjust Adjust;
        public required Ink Ink;
        public required int Skin;
        public bool Flat;
        public float Opacity = 1;
        public required bool[] OnOld;
        public required HashSet<(int, int, int)> Near;
    }

    private sealed class Canvas
    {
        public required Job Job;
        public required RgbaImage Image;
        public double Zoom, Weight;
        public bool Any;
    }

    /// <summary>Two bodies seen in the same space.</summary>
    private sealed class Pair
    {
        public required SurfaceIndex Old, Now;
        public required List<ShapeSkin> OldSkins, NowSkins;
        public required bool SameModel;
        public float Reach => SameModel ? SameReach : OtherReach;

        public IReadOnlyList<BakeSurface> NowSurfaces(int skin) => SameModel ? NowSkins[skin].Surfaces : NowSkins[skin].First!;

        public static Pair? Of(BodyShape from, BodyShape to, bool ofBody)
        {
            List<ShapeSkin> old = from.Skins.Where(s => s.OfBody == ofBody).ToList(), now = to.Skins.Where(s => s.OfBody == ofBody).ToList();
            var same = from.SameModel(to);
            if (old.Count == 0 || now.Count == 0 || !same && old.Concat(now).Any(s => s.First == null))
                return null;
            SurfaceIndex Index(List<ShapeSkin> skins) => new(skins.Select((s, i) => (i, (IEnumerable<BakeSurface>)(same ? s.Surfaces : s.First!))));
            return new Pair { Old = Index(old), Now = Index(now), OldSkins = old, NowSkins = now, SameModel = same };
        }

        /// <summary>The point of one body that takes the place of a point of the other, unless it is past its edge.</summary>
        public bool Meet(SurfaceIndex on, Vector3 at, Vector3 normal, SurfaceIndex.Search search, out SurfaceIndex.Hit hit)
        {
            if (!on.Nearest(at, normal, Reach, search, out hit))
                return false;
            var off = at - on.Position(hit);
            var up = Vector3.Dot(off, on.Normal(hit));
            var along = (off - on.Normal(hit) * up).Length();
            return along <= PastEdge || along <= MathF.Abs(up);
        }
    }

    /// <param name="size">How big the texture of a kind of layer is on a skin of the new body, or null if it has none.</param>
    /// <param name="layers">The layers, each with the key of the skin of <paramref name="from"/> it is on. They are not changed.</param>
    public static List<MovedLayer> Run(BodyShape from, BodyShape to, Func<string, LayerKind, (int W, int H)?> size,
                                       IReadOnlyList<(Layer Layer, string Skin)> layers, CancellationToken ct = default)
    {
        if (!from.Meets(to))
            throw new InvalidOperationException("bodies of different races, and at least one can't be compared");
        var pairs = new Dictionary<bool, Pair?>();
        Pair? PairFor(bool ofBody) => pairs.TryGetValue(ofBody, out var known) ? known : pairs[ofBody] = Pair.Of(from, to, ofBody);
        var results = new Dictionary<Guid, MovedLayer>();
        var paint = new List<(Pair Pair, Job Job, float Covered)>();
        foreach (var (layer, key) in layers)
        {
            ct.ThrowIfCancellationRequested();
            if (layer.Mode == PlacementMode.Projected)
            {
                results[layer.Id] = PairFor(true) is { } b && Sticker(layer, from, to, b) is { } moved ? new MovedLayer(layer.Id, new() { moved }, 1f) : new MovedLayer(layer.Id, new(), 0f);
                continue;
            }
            var skin = from.Skins.FirstOrDefault(s => s.Key == key);
            if (skin == null || layer.Image is not { } image || !CanMove(layer) || PairFor(skin.OfBody) is not { } pair)
            {
                results[layer.Id] = new MovedLayer(layer.Id, new(), 0f);
                continue;
            }
            var at = pair.OldSkins.IndexOf(skin);
            var placed = Place(layer, image, at, pair, out var covered);
            if (placed != null && size(placed.GroupKey, layer.Kind) != null)
            {
                results[layer.Id] = new MovedLayer(layer.Id, new() { placed }, covered);
                continue;
            }
            foreach (var job in Jobs(layer, image, at, pair))
                paint.Add((pair, job, covered));
        }

        var made = new ConcurrentBag<(Job Job, int Skin, Canvas Canvas)>();
        foreach (var byPair in paint.GroupBy(p => p.Pair))
            for (var s = 0; s < byPair.Key.NowSkins.Count; s++)
            {
                var skin = s;
                foreach (var group in byPair.Select(p => (p.Job, Size: SizeFor(p.Job, size(byPair.Key.NowSkins[skin].Key, p.Job.Layer.Kind)))).Where(p => p.Size != null)
                                            .GroupBy(p => p.Size!.Value))
                {
                    var canvases = group.Select(p => new Canvas { Job = p.Job, Image = Blank(p.Job.Ink, group.Key.W, group.Key.H) }).ToList();
                    Draw(byPair.Key, skin, canvases, group.Key.W, group.Key.H, ct);
                    foreach (var c in canvases.Where(c => c.Any))
                        made.Add((c.Job, skin, c));
                }
            }
        foreach (var byLayer in paint.GroupBy(p => p.Job.Layer.Id))
        {
            var original = layers.First(l => l.Layer.Id == byLayer.Key).Layer;
            var into = new List<Layer>();
            foreach (var (pair, job, _) in byLayer)
                foreach (var (_, skin, canvas) in made.Where(m => ReferenceEquals(m.Job, job)).OrderBy(m => m.Skin))
                    into.Add(Result(job, canvas, pair.NowSkins[skin].Key));
            // The first one is still the same layer: the others are new, but of the same group and effect.
            for (var i = 0; i < into.Count; i++)
                into[i].Id = i == 0 ? original.Id : Guid.NewGuid();
            results[byLayer.Key] = new MovedLayer(byLayer.Key, into, into.Count == 0 ? 0f : byLayer.First().Covered);
        }
        return layers.Select(l => results[l.Layer.Id]).ToList();
    }

    /// <summary>Whether a flat layer has a place on its texture: a pattern over the whole body doesn't, and the clean skin of one body is not that of another.</summary>
    public static bool CanMove(Layer l) => l.Mode == PlacementMode.Uv && !l.Tiled && l.PatternId.Length == 0 && l.Kind != LayerKind.Material && !l.Restores;

    // ---------------------------------------------------------------- as a picture

    /// <summary>The same picture in its new place, or null if it doesn't fit there without being bent out of shape.</summary>
    private static Layer? Place(Layer l, RgbaImage image, int skin, Pair pair, out float covered)
    {
        var painted = PaintedPoints(l, image);
        var projection = new Projection(l);
        var search = new SurfaceIndex.Search();
        var hits = new List<SurfaceIndex.Hit>();
        var points = new List<(Vector2 St, Vector2 Old, Vector2 New)>();
        var outside = new List<Vector2>();
        int target = -1, lost = 0;
        var fits = !l.Painted;
        foreach (var st in painted)
        {
            var old = projection.ToUv(st);
            pair.Old.AtUv(skin, old, hits);
            if (hits.Count == 0)
            {
                outside.Add(st);
                continue;
            }
            Vector2? there = null;
            foreach (var h in hits)
            {
                if (!pair.Meet(pair.Now, pair.Old.Position(h), pair.Old.Normal(h), search, out var met))
                {
                    lost++;
                    continue;
                }
                var uv = pair.Now.Uv(met);
                if (target < 0)
                    target = pair.Now.SkinOf(met);
                // Both sides of a body that share the texture need two places on one that doesn't.
                if (target != pair.Now.SkinOf(met) || there is { } known && Vector2.Distance(known, uv) > 0.01f)
                    fits = false;
                there ??= uv;
            }
            if (there is { } t)
                points.Add((st, old, t));
        }
        covered = points.Count + lost == 0 ? 0f : points.Count / (float)(points.Count + lost);
        if (!fits || points.Count < 6 || covered < Whole || Affine(points) is not { } map)
            return null;
        foreach (var bend in l.Bend != 0 ? new[] { 1f, -1f } : new[] { 1f })
        {
            var moved = Moved(l, map, bend);
            moved.GroupKey = pair.NowSkins[target].Key;
            var now = new Projection(moved);
            var low = points.Select(p => p.New).Aggregate(Vector2.Min);
            var high = points.Select(p => p.New).Aggregate(Vector2.Max);
            var most = MathF.Max(high.X - low.X, high.Y - low.Y) * Fit;
            if (most <= 0 || points.Any(p => Vector2.Distance(now.ToUv(p.St), p.New) > most))
                continue;
            // What was out of the skin must not end up on it.
            if (outside.Any(st => { pair.Now.AtUv(target, now.ToUv(st), hits); return hits.Count > 0; }))
                continue;
            return moved;
        }
        return null;
    }

    private static Layer Moved(Layer l, (Vector2 X, Vector2 Y, Vector2 C) map, float bend)
    {
        Vector2 Turn(Vector2 v) => map.X * v.X + map.Y * v.Y;
        float c = MathF.Cos(l.Rotation), s = MathF.Sin(l.Rotation);
        Vector2 right = Turn(new Vector2(c, s)), down = Turn(new Vector2(-s, c));
        var m = l.Snapshot();
        if (right.X * down.Y - right.Y * down.X < 0)
        {
            right = -right;
            m.Mirror = !l.Mirror;
        }
        m.Bend *= bend;
        var turn = Vector2.Normalize(right) + new Vector2(down.Y, -down.X) / MathF.Max(1e-9f, down.Length());
        m.Rotation = MathF.Atan2(turn.Y, turn.X);
        m.Size = new Vector2(l.Size.X * right.Length(), l.Size.Y * down.Length());
        m.Center = Turn(l.Center) + map.C;
        m.From = string.Empty;
        m.CheckPlace = false;
        return m;
    }

    /// <summary>The turn, sizes and shift that best take the old places to the new ones.</summary>
    private static (Vector2 X, Vector2 Y, Vector2 C)? Affine(List<(Vector2 St, Vector2 Old, Vector2 New)> points)
    {
        Vector2 a = Vector2.Zero, b = Vector2.Zero;
        foreach (var p in points)
        {
            a += p.Old;
            b += p.New;
        }
        a /= points.Count;
        b /= points.Count;
        double xx = 0, xy = 0, yy = 0, xu = 0, xv = 0, yu = 0, yv = 0;
        foreach (var p in points)
        {
            Vector2 o = p.Old - a, n = p.New - b;
            xx += o.X * o.X;
            xy += o.X * o.Y;
            yy += o.Y * o.Y;
            xu += o.X * n.X;
            xv += o.X * n.Y;
            yu += o.Y * n.X;
            yv += o.Y * n.Y;
        }
        var det = xx * yy - xy * xy;
        // All in a line, or in a point: nothing says how it is across.
        if (det <= 1e-4 * xx * yy || det <= 0)
            return null;
        var x = new Vector2((float)((xu * yy - yu * xy) / det), (float)((xv * yy - yv * xy) / det));
        var y = new Vector2((float)((yu * xx - xu * xy) / det), (float)((yv * xx - xv * xy) / det));
        if (!(x.Length() > 1e-4f) || !(y.Length() > 1e-4f))
            return null;
        return (x, y, b - x * a.X - y * a.Y);
    }

    private static bool PaintsAt(Layer l, RgbaImage image, int pixel) =>
        image.Pixels[pixel * 4 + 3] > 12 && (l.Kind != LayerKind.Normal || !l.Painted || !l.FromHeight || Math.Abs(image.Pixels[pixel * 4] - PaintCanvas.FlatHeight) > 2);

    private static List<Vector2> PaintedPoints(Layer l, RgbaImage image)
    {
        // Over what is painted, which can be a small part of a big picture.
        var found = new List<Vector2>();
        var step = Math.Max(1, (int)MathF.Sqrt(image.Width * (float)image.Height / (512 * 512)));
        for (var y = step / 2; y < image.Height; y += step)
            for (var x = step / 2; x < image.Width; x += step)
                if (PaintsAt(l, image, y * image.Width + x))
                    found.Add(new Vector2((x + 0.5f) / image.Width, (y + 0.5f) / image.Height));
        if (l.Mask is { } mask)
            found.RemoveAll(st => mask.Sample(st) < 0.05f);
        if (found.Count <= Points)
            return found;
        var few = new List<Vector2>(Points);
        for (var i = 0; i < Points; i++)
            few.Add(found[(int)((long)i * found.Count / Points)]);
        return few;
    }

    // ---------------------------------------------------------------- painted again

    private static IEnumerable<Job> Jobs(Layer l, RgbaImage image, int skin, Pair pair)
    {
        var ink = l.Kind != LayerKind.Normal ? Ink.Picture : l.FromHeight && l.Painted ? Ink.Height : Ink.Normals;
        var source = ink == Ink.Normals && l.FromHeight ? NormalMath.FromHeight(image) : image;
        var layer = l;
        // The relief of a tattoo depends on the size of its picture: it goes as it is now, as one more layer.
        if (l.Kind == LayerKind.Color && l.InkRelief > 0 && !l.Painted)
        {
            layer = l.Snapshot();
            layer.InkRelief = 0;
        }
        yield return Make(layer, source, ink);
        if (ReferenceEquals(layer, l))
            yield break;
        var relief = l.Snapshot();
        (relief.Kind, relief.FromHeight, relief.OpenGlNormal, relief.Strength, relief.InkRelief, relief.Glow) = (LayerKind.Normal, false, false, l.InkRelief, 0, 0);
        relief.Name = l.Name.Length > 0 ? l.Name + " · " + Text.T("Relief", "Relieve") : string.Empty;
        var key = l.RemoveColor;
        relief.RemoveColor = false;
        yield return Make(relief, NormalMath.FromInk(image, key ? l.KeyColor : null, l.KeyTolerance, l.ReliefFrom, l.ReliefSinks), Ink.Normals);

        Job Make(Layer of, RgbaImage from, Ink kind)
        {
            var projection = new Projection(of);
            var on = OldTriangles(of, from, kind, skin, pair.Old, projection);
            return new Job
            {
                Layer = of, Projection = projection, Source = from, Adjust = new Adjust(of), Ink = kind, Skin = skin, OnOld = on, Near = Nearby(pair, on),
                // What depends on the place in the picture is painted in; plain colour settings can still be changed later.
                Flat = of.Mask != null || of.Age > 0 || of.RemoveColor || of.EdgeFade > 0 || of.FadeAmount > 0,
            };
        }
    }

    /// <summary>The triangles of the old body that have some of it.</summary>
    private static bool[] OldTriangles(Layer l, RgbaImage image, Ink ink, int skin, SurfaceIndex old, Projection projection)
    {
        const int side = 64;
        var paint = new bool[side * side];
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var at = (y * image.Width + x) * 4;
                if (image.Pixels[at + 3] > 0 && (ink != Ink.Height || image.Pixels[at] != PaintCanvas.FlatHeight))
                    paint[y * side / image.Height * side + x * side / image.Width] = true;
            }
        var result = new bool[old.Triangles];
        for (var t = 0; t < result.Length; t++)
        {
            if (old.SkinOf(t) != skin)
                continue;
            var (a, b, c) = old.CornerUvs(t);
            for (var wrap = 0; wrap < 4 && !result[t]; wrap++)
            {
                var off = new Vector2(wrap & 1, wrap >> 1);
                projection.Map(a - off, default, default, out var sa, out _);
                projection.Map(b - off, default, default, out var sb, out _);
                projection.Map(c - off, default, default, out var sc, out _);
                Vector2 low = Vector2.Min(sa, Vector2.Min(sb, sc)) * side, high = Vector2.Max(sa, Vector2.Max(sb, sc)) * side;
                for (var y = Math.Max(0, (int)MathF.Floor(low.Y) - 1); y <= Math.Min(side - 1, (int)MathF.Floor(high.Y) + 1) && !result[t]; y++)
                    for (var x = Math.Max(0, (int)MathF.Floor(low.X) - 1); x <= Math.Min(side - 1, (int)MathF.Floor(high.X) + 1); x++)
                        if (paint[y * side + x])
                        {
                            result[t] = true;
                            break;
                        }
            }
        }
        return result;
    }

    private static (int, int, int) CullAt(Vector3 p) => ((int)MathF.Floor(p.X / CullCell), (int)MathF.Floor(p.Y / CullCell), (int)MathF.Floor(p.Z / CullCell));

    /// <summary>Where the new body can have some of it.</summary>
    private static HashSet<(int, int, int)> Nearby(Pair pair, bool[] on)
    {
        var cells = new HashSet<(int, int, int)>();
        var reach = new Vector3(pair.Reach);
        for (var t = 0; t < on.Length; t++)
        {
            if (!on[t])
                continue;
            var (a, b, c) = pair.Old.Corners(t);
            var (x0, y0, z0) = CullAt(Vector3.Min(a, Vector3.Min(b, c)) - reach);
            var (x1, y1, z1) = CullAt(Vector3.Max(a, Vector3.Max(b, c)) + reach);
            for (var z = z0; z <= z1; z++)
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                        cells.Add((x, y, z));
        }
        return cells;
    }

    /// <summary>As big as the texture it goes on, unless its picture has much more detail, or much less.</summary>
    private static (int W, int H)? SizeFor(Job job, (int W, int H)? texture)
    {
        if (texture is not { W: > 0, H: > 0 } t)
            return null;
        float detail = MathF.Max(job.Source.Width / MathF.Max(1e-3f, job.Layer.Size.X), job.Source.Height / MathF.Max(1e-3f, job.Layer.Size.Y)), most = Math.Max(t.W, t.H);
        while (most * 1.5f < detail && most * 2 <= PaintCanvas.MaxSide)
            (t, most) = ((t.W * 2, t.H * 2), most * 2);
        while ((most >= detail * 2 || most > PaintCanvas.MaxSide) && most > MinSide && t.W % 2 == 0 && t.H % 2 == 0)
            (t, most) = ((t.W / 2, t.H / 2), most / 2);
        return t;
    }

    private static RgbaImage Blank(Ink ink, int w, int h)
    {
        var px = new byte[w * h * 4];
        if (ink == Ink.Height)
            for (var i = 0; i < px.Length; i += 4)
            {
                px[i] = px[i + 1] = px[i + 2] = PaintCanvas.FlatHeight;
                px[i + 3] = 255;
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private readonly struct Tri
    {
        public readonly BakeSurface Surface;
        public readonly int I0, I1, I2;
        public readonly Vector2 P0, P1, P2;
        public readonly Vector3 T, B;
        public readonly int MinX, MinY, MaxX, MaxY;

        public Tri(BakeSurface s, int i0, int i1, int i2, Vector2 size)
        {
            Surface = s;
            (I0, I1, I2) = (i0, i1, i2);
            Vector2 a = s.Uvs[i0], b = s.Uvs[i1], c = s.Uvs[i2];
            var low = Vector2.Min(a, Vector2.Min(b, c));
            var shift = new Vector2(MathF.Floor(low.X), MathF.Floor(low.Y));
            (a, b, c) = (a - shift, b - shift, c - shift);
            (T, B) = Baker.TangentFrame(s.Positions[i0], s.Positions[i1], s.Positions[i2], a, b, c);
            (P0, P1, P2) = (a * size, b * size, c * size);
            Vector2 min = Vector2.Min(P0, Vector2.Min(P1, P2)) - new Vector2(Rim), max = Vector2.Max(P0, Vector2.Max(P1, P2)) + new Vector2(Rim);
            (MinX, MinY, MaxX, MaxY) = ((int)MathF.Floor(min.X), (int)MathF.Floor(min.Y), (int)MathF.Ceiling(max.X), (int)MathF.Ceiling(max.Y));
        }
    }

    private static int Mod(int a, int m) => (a % m + m) % m;

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    private static void Draw(Pair pair, int skin, List<Canvas> canvases, int w, int h, CancellationToken ct)
    {
        const int rows = 16;
        var bands = new List<Tri>[(h + rows - 1) / rows];
        for (var i = 0; i < bands.Length; i++)
            bands[i] = new List<Tri>();
        foreach (var s in pair.NowSurfaces(skin))
            for (var k = 0; k + 2 < s.Indices.Length; k += 3)
            {
                int i0 = s.Indices[k], i1 = s.Indices[k + 1], i2 = s.Indices[k + 2];
                if (!canvases.Any(c => c.Job.Near.Contains(CullAt(s.Positions[i0])) || c.Job.Near.Contains(CullAt(s.Positions[i1])) || c.Job.Near.Contains(CullAt(s.Positions[i2]))))
                    continue;
                var tri = new Tri(s, i0, i1, i2, new Vector2(w, h));
                if (MathF.Abs(Edge(tri.P0, tri.P1, tri.P2)) < 1e-8f)
                    continue;
                var last = -1;
                for (var y = tri.MinY; y <= tri.MaxY; y++)
                    if (Mod(y, h) / rows is var band && band != last)
                        bands[last = band].Add(tri);
            }

        Parallel.For(0, bands.Length, Work.Quick(ct), band =>
        {
            if (bands[band].Count == 0)
                return;
            var search = new SurfaceIndex.Search();
            int y0 = band * rows, y1 = Math.Min(h, y0 + rows);
            var done = new bool[(y1 - y0) * w];
            var zoom = new double[canvases.Count];
            var weight = new double[canvases.Count];
            for (var pass = 0; pass < 2; pass++)
            {
                var rim = pass == 0 ? 0f : Rim;
                // The edge around the skin is painted after all of the skin, and only once.
                var skinDone = pass == 0 ? null : (bool[])done.Clone();
                foreach (var t in bands[band])
                {
                    ct.ThrowIfCancellationRequested();
                    var area = Edge(t.P0, t.P1, t.P2);
                    var sign = area > 0 ? 1f : -1f;
                    float la = Vector2.Distance(t.P1, t.P2), lb = Vector2.Distance(t.P2, t.P0), lc = Vector2.Distance(t.P0, t.P1);
                    for (var py = t.MinY; py <= t.MaxY; py++)
                    {
                        var wy = Mod(py, h);
                        if (wy < y0 || wy >= y1)
                            continue;
                        for (var px = t.MinX; px <= t.MaxX; px++)
                        {
                            var wx = Mod(px, w);
                            var at = (wy - y0) * w + wx;
                            if (skinDone != null && done[at])
                                continue;
                            var p = new Vector2(px + 0.5f, py + 0.5f);
                            float ea = Edge(t.P1, t.P2, p) * sign, eb = Edge(t.P2, t.P0, p) * sign, ec = Edge(t.P0, t.P1, p) * sign;
                            if (ea < -rim * la || eb < -rim * lb || ec < -rim * lc)
                                continue;
                            done[at] = true;
                            float wa = ea * sign / area, wb = eb * sign / area, wc = 1 - wa - wb;
                            Texel(pair, t, new Vector3(wa, wb, wc), canvases, search, (wy * w + wx) * 4, w, h, zoom, weight);
                        }
                    }
                }
            }
            lock (canvases)
                for (var i = 0; i < canvases.Count; i++)
                {
                    canvases[i].Zoom += zoom[i];
                    canvases[i].Weight += weight[i];
                    canvases[i].Any |= weight[i] > 0;
                }
        });
    }

    private static void Texel(Pair pair, in Tri t, Vector3 at, List<Canvas> canvases, SurfaceIndex.Search search, int o, int w, int h, double[] zoom, double[] weight)
    {
        var s = t.Surface;
        var pos = s.Positions[t.I0] * at.X + s.Positions[t.I1] * at.Y + s.Positions[t.I2] * at.Z;
        var nrm = s.Normals[t.I0] * at.X + s.Normals[t.I1] * at.Y + s.Normals[t.I2] * at.Z;
        if (!pair.Meet(pair.Old, pos, nrm, search, out var hit))
            return;
        var any = false;
        foreach (var c in canvases)
            any |= c.Job.OnOld[hit.Triangle];
        if (!any)
            return;
        // How the old texture moves when the new one does, by a texel to the right and by one down.
        var (ot, ob) = pair.Old.Frame(hit.Triangle);
        var n = Vector3.Cross(ot, ob);
        Vector3 du = Vector3.Cross(ob, n), dv = Vector3.Cross(n, ot);
        float ku = Vector3.Dot(ot, du), kv = Vector3.Dot(ob, dv);
        if (MathF.Abs(ku) < 1e-20f || MathF.Abs(kv) < 1e-20f)
            return;
        du /= ku;
        dv /= kv;
        Vector3 px = t.T / w, py = t.B / h;
        Vector2 jx = new(Vector3.Dot(du, px), Vector3.Dot(dv, px)), jy = new(Vector3.Dot(du, py), Vector3.Dot(dv, py));
        var old = pair.Old.Uv(hit);
        old -= new Vector2(MathF.Floor(old.X), MathF.Floor(old.Y));
        for (var i = 0; i < canvases.Count; i++)
        {
            var c = canvases[i];
            if (!c.Job.OnOld[hit.Triangle])
                continue;
            var ink = Vector4.Zero;
            var lean = Vector2.Zero;
            for (var tap = 0; tap < 4; tap++)
            {
                var uv = old + jx * ((tap & 1) == 0 ? -0.25f : 0.25f) + jy * (tap < 2 ? -0.25f : 0.25f);
                if (!c.Job.Projection.Map(uv, default, default, out var st, out _))
                    continue;
                var v = Sample(c.Job, st);
                if (v.W <= 0)
                    continue;
                if (c.Job.Ink == Ink.Normals)
                {
                    var d = c.Job.Projection.ToSkinTangent(NormalMath.FromPicture(v.X, v.Y, c.Job.Layer.OpenGlNormal && !c.Job.Layer.FromHeight, 1f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, st);
                    lean += new Vector2(d.X, d.Y) * v.W;
                }
                ink += new Vector4(v.X * v.W, v.Y * v.W, v.Z * v.W, v.W);
            }
            if (ink.W <= 0)
                continue;
            var alpha = ink.W / 4;
            var colour = new Vector3(ink.X, ink.Y, ink.Z) / ink.W;
            var pixels = c.Image.Pixels;
            var strength = alpha;
            if (c.Job.Ink == Ink.Height)
            {
                // Out of the picture it is flat.
                var raised = (colour.X - Level) * alpha;
                strength = MathF.Abs(raised);
                if (strength <= MathF.Abs(pixels[o] / 255f - Level))
                    continue;
                pixels[o] = pixels[o + 1] = pixels[o + 2] = ToByte(Level + raised);
            }
            else
            {
                // Where both sides of the new body share the texture, the one with more paint stays.
                if (alpha * 255f <= pixels[o + 3])
                    continue;
                if (c.Job.Ink == Ink.Normals)
                {
                    lean /= ink.W;
                    var (to, bo, _) = NormalMath.Orthonormal(ot, ob, pair.Old.Normal(hit));
                    var (tn, bn, _) = NormalMath.Orthonormal(t.T, t.B, nrm);
                    var world = to * lean.X + bo * lean.Y;
                    float x = Vector3.Dot(world, tn), y = Vector3.Dot(world, bn), z = MathF.Sqrt(MathF.Max(1e-4f, 1 - x * x - y * y));
                    (pixels[o], pixels[o + 1]) = NormalMath.Encode(new Vector3(x, y, z), false);
                    pixels[o + 2] = ToByte(z * 0.5f + 0.5f);
                }
                else
                {
                    pixels[o] = ToByte(colour.X);
                    pixels[o + 1] = ToByte(colour.Y);
                    pixels[o + 2] = ToByte(colour.Z);
                }
                pixels[o + 3] = ToByte(alpha);
            }
            var bigger = MathF.Sqrt(MathF.Abs(jx.X * w * jy.Y * h - jx.Y * w * jy.X * h));
            if (bigger <= 0)
                continue;
            zoom[i] += Math.Log(bigger) * strength;
            weight[i] += strength;
        }
    }

    private static Vector4 Sample(Job job, Vector2 st)
    {
        if (!job.Flat)
            return Sampler.Bilinear(job.Source, st);
        var v = job.Adjust.Sample(job.Source, st);
        var alpha = (job.Layer.Kind == LayerKind.Color ? Layer.Solidify(v.W, job.Layer.Solidity) : v.W) * (job.Layer.Mask?.Sample(st) ?? 1f);
        if (alpha > 0)
            alpha *= job.Adjust.Alpha(st, v);
        var c = job.Adjust.Colour(new Vector3(v.X, v.Y, v.Z));
        return new Vector4(c, alpha);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    private static Layer Result(Job job, Canvas canvas, string key)
    {
        var m = job.Layer.Snapshot();
        m.GroupKey = key;
        m.From = string.Empty;
        m.CheckPlace = false;
        m.Image = canvas.Image;
        m.ImageError = null;
        m.FixText();
        (m.Center, m.Size, m.Rotation, m.Mirror, m.Bend, m.Tall) = (new Vector2(0.5f), Vector2.One, 0f, false, 0f, null);
        if (job.Flat)
        {
            m.Mask = null;
            (m.EdgeFade, m.FadeAmount, m.FadeAngle, m.RemoveColor, m.Age) = (0f, 0f, 0f, false, 0f);
            (m.Hue, m.Saturation, m.Brightness, m.Contrast) = (0f, 0f, 0f, 0f);
            m.Solidity = 1f;
        }
        // The brush can go on with it, except on a normal map: it only paints heights.
        m.Painted = job.Ink != Ink.Normals;
        if (job.Ink == Ink.Normals)
            (m.FromHeight, m.OpenGlNormal, m.LinkId, m.LinkName, m.ImagePath) = (false, false, string.Empty, string.Empty, string.Empty);
        var bigger = canvas.Weight > 0 ? (float)Math.Exp(canvas.Zoom / canvas.Weight) : 1f;
        // A slope drawn over fewer texels is steeper: heights are read against the size of the texture.
        if (job.Ink == Ink.Height)
            m.Strength = Math.Clamp(m.Strength / bigger, 0.05f, 4f);
        else if (m.InkRelief > 0 && m.ReliefFrom == ReliefSource.Detail)
            m.InkRelief = Math.Clamp(m.InkRelief / bigger, Layer.InkReliefMin, Layer.InkReliefMax);
        return m;
    }

    // ---------------------------------------------------------------- stickers

    /// <summary>A sticker is placed in the space of its body: only one for another race has to move.</summary>
    private static Layer? Sticker(Layer l, BodyShape from, BodyShape to, Pair pair)
    {
        if (pair.SameModel)
        {
            var same = l.Snapshot();
            (same.From, same.CheckPlace) = (string.Empty, false);
            return same;
        }
        // Each body's own space, triangle by triangle the same as the shared one.
        var oldOwn = new SurfaceIndex(pair.OldSkins.Select((s, i) => (i, (IEnumerable<BakeSurface>)s.Surfaces)));
        var nowOwn = new SurfaceIndex(pair.NowSkins.Select((s, i) => (i, (IEnumerable<BakeSurface>)s.Surfaces)));
        SurfaceIndex.Search first = new(), second = new();
        (Vector3 Old, Vector3 OldNormal, Vector3 New, Vector3 NewNormal)? Go(Vector3 p, Vector3 normal)
        {
            if (!oldOwn.Nearest(p, normal, pair.Reach, first, out var own) || oldOwn.On(pair.Old, own) is not { } a ||
                !pair.Meet(pair.Now, pair.Old.Position(a), pair.Old.Normal(a), second, out var met) || pair.Now.On(nowOwn, met) is not { } b)
                return null;
            return (oldOwn.Position(own), oldOwn.Normal(own), nowOwn.Position(b), nowOwn.Normal(b));
        }
        var (right, up, toward) = Projection.Frame(l);
        if (Go(l.Origin, toward) is not { } centre)
            return null;
        var step = Math.Clamp(MathF.Min(l.WorldSize.X, l.WorldSize.Y) * 0.4f, 0.01f, 0.04f);
        // How much the body grows around it, and which way its up goes.
        var grows = new List<float>();
        Vector3? newUp = null;
        foreach (var d in (ReadOnlySpan<Vector3>)[up, -up, right, -right])
        {
            if (Go(centre.Old + d * step, centre.OldNormal) is not { } side || Vector3.Distance(side.Old, centre.Old) < step * 0.3f)
                continue;
            var moved = side.New - centre.New;
            grows.Add(moved.Length() / Vector3.Distance(side.Old, centre.Old));
            if (d == up)
                newUp = moved;
            else if (d == -up)
                newUp ??= -moved;
        }
        var m = l.Snapshot();
        m.Origin = centre.New;
        var turn = Between(centre.OldNormal, centre.NewNormal);
        m.Direction = Vector3.Normalize(Vector3.Transform(-toward, turn));
        m.Up = newUp is { } nu && nu.LengthSquared() > 1e-10f ? Vector3.Normalize(nu) : Vector3.Normalize(Vector3.Transform(up, turn));
        if (grows.Count > 0)
        {
            var k = Math.Clamp(grows.OrderBy(g => g).ElementAt(grows.Count / 2), 0.4f, 2.5f);
            m.WorldSize = l.WorldSize * k;
            m.Depth = l.Depth * k;
        }
        m.From = string.Empty;
        m.CheckPlace = false;
        return m;
    }

    private static Quaternion Between(Vector3 a, Vector3 b)
    {
        var axis = Vector3.Cross(a, b);
        var dot = Vector3.Dot(a, b);
        if (axis.LengthSquared() < 1e-10f)
            return dot > 0 ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(dot, -1f, 1f)));
    }
}
