using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public sealed class BakeOptions
{
    public bool GameNormalGreenDown { get; init; } = true;
    public TextureSize Size { get; init; }
    public float RimTexels { get; init; } = 1.5f;
    public bool PaintAlpha { get; init; }
    /// <summary>With <see cref="PaintAlpha"/>: where there is nothing under a layer, its blending has nothing to mix with.</summary>
    public bool Isolated { get; init; }
    /// <summary>For a normal map with light: its alpha starts at none, as the skin's own meant something else.</summary>
    public bool Dark { get; init; }

    public IReadOnlyList<BakeSurface>? Body { get; init; }

    public HeightReliefs? Heights { get; init; }
    public bool Calm { get; init; }
    public bool KeepInk { get; init; }

    public BakeOptions With(bool paintAlpha, IReadOnlyList<BakeSurface>? body, bool dark = false) =>
        new() { Body = body, GameNormalGreenDown = GameNormalGreenDown, Size = Size, RimTexels = RimTexels, PaintAlpha = paintAlpha, Isolated = Isolated, Dark = dark, Heights = Heights, Calm = Calm, KeepInk = KeepInk };
}

public static partial class Baker
{
    private const int BandRows = 32;

    public const int MaxLayers = 64;

    private readonly struct Tri
    {
        public readonly int Surface, I0, I1, I2;
        public readonly Vector2 P0, P1, P2;
        public readonly int MinY, MaxY, MinX, MaxX;
        public readonly ulong Layers;
        public readonly Vector3 T, B;

        public Tri(int surface, int i0, int i1, int i2, Vector2 p0, Vector2 p1, Vector2 p2, float rim, ulong layers, Vector3 t, Vector3 b)
        {
            Surface = surface; I0 = i0; I1 = i1; I2 = i2; P0 = p0; P1 = p1; P2 = p2; Layers = layers; T = t; B = b;
            MinX = (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X)) - rim);
            MaxX = (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X)) + rim);
            MinY = (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y)) - rim);
            MaxY = (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y)) + rim);
        }
    }

    internal sealed class Prepared
    {
        public required Layer Layer;
        public required Projection Projection;
        public required RgbaImage Image;
        public Vector2 UvMin, UvMax;
        public float Radius;
        public LayerMask? Mask;
        public Adjust Adjust;
        public bool OpenGl;
        public Triplanar? Tiles;

        public Footprint Over(Vector2 uv, Vector3 pos, Vector3 nrm, Vector2 st, in TexelStep texel)
        {
            var (right, down) = Projection.Step(uv, pos, nrm, st, texel);
            // Aged ink is blurred, so it is averaged already: fewer points are enough.
            return new Footprint(right, down, Image, Adjust.Blurs ? Footprint.MostInDraft : texel.Most);
        }
    }

    private static IEnumerable<Layer> Painted(IEnumerable<Layer> layers, LayerKind kind) =>
        layers.Where(l => l.Visible && l.Kind == kind && l.Image != null && l.Opacity > 0);

    internal static IEnumerable<Layer> Shown(IEnumerable<Layer> layers, LayerKind kind) => Painted(layers, kind).Take(MaxLayers);

    public static int Dropped(IEnumerable<Layer> layers, LayerKind kind) => Math.Max(0, Painted(layers, kind).Count() - MaxLayers);

    public static RgbaImage Bake(RgbaImage baseImage, LayerKind kind, IReadOnlyList<BakeSurface> surfaces, IReadOnlyList<Layer> layers,
                                 BakeOptions? options = null, CancellationToken ct = default) =>
        Bake(baseImage, kind, surfaces, layers, null, options, ct);

    public static RgbaImage Bake(RgbaImage baseImage, LayerKind kind, IReadOnlyList<BakeSurface> surfaces, IReadOnlyList<Layer> layers,
                                 ISet<Guid>? reached, BakeOptions? options = null, CancellationToken ct = default)
    {
        options ??= new BakeOptions();
        var output = new RgbaImage { Width = baseImage.Width, Height = baseImage.Height, Pixels = (byte[])baseImage.Pixels.Clone() };
        if (options.Dark)
            NoLight(output.Pixels);
        var prepared = Shown(layers, kind).Select(l => Prepare(l, options, surfaces)).ToArray();
        if (prepared.Length > 0 && surfaces.Count > 0)
            Paint(baseImage, output.Pixels, kind, surfaces, prepared, options, null, reached, ct);
        return output;
    }

    private sealed class Boxes
    {
        private static readonly ConditionalWeakTable<BakeSurface, Boxes> Known = new();

        public required Vector2[] UvMin, UvMax;
        public required Vector3[] Min, Max;

        public static Boxes Of(BakeSurface s) => Known.GetValue(s, Make);

        private static Boxes Make(BakeSurface s)
        {
            var n = s.Indices.Length / 3;
            var b = new Boxes { UvMin = new Vector2[n], UvMax = new Vector2[n], Min = new Vector3[n], Max = new Vector3[n] };
            for (var t = 0; t < n; t++)
            {
                int i0 = s.Indices[t * 3], i1 = s.Indices[t * 3 + 1], i2 = s.Indices[t * 3 + 2];
                Vector2 u0 = s.Uvs[i0], u1 = s.Uvs[i1], u2 = s.Uvs[i2];
                var shift = Shift(u0, u1, u2);
                b.UvMin[t] = Vector2.Min(u0, Vector2.Min(u1, u2)) - shift;
                b.UvMax[t] = Vector2.Max(u0, Vector2.Max(u1, u2)) - shift;
                b.Min[t] = Vector3.Min(s.Positions[i0], Vector3.Min(s.Positions[i1], s.Positions[i2]));
                b.Max[t] = Vector3.Max(s.Positions[i0], Vector3.Max(s.Positions[i1], s.Positions[i2]));
            }
            return b;
        }
    }

    private static Vector2 Shift(Vector2 u0, Vector2 u1, Vector2 u2) =>
        new(MathF.Floor(MathF.Min(u0.X, MathF.Min(u1.X, u2.X))), MathF.Floor(MathF.Min(u0.Y, MathF.Min(u1.Y, u2.Y))));

    private static (int X0, int Y0, int X1, int Y1) PixelBox(Vector2 min, Vector2 max, int w, int h, float rim) =>
        ((int)MathF.Floor(min.X * w - rim) - 1, (int)MathF.Floor(min.Y * h - rim) - 1, (int)MathF.Ceiling(max.X * w + rim) + 1, (int)MathF.Ceiling(max.Y * h + rim) + 1);

    /// <summary>The squares of the texture that the layers can reach.</summary>
    internal static void AddReach(TileSet tiles, IReadOnlyList<BakeSurface> surfaces, Prepared[] layers, float rim)
    {
        if (layers.Length == 0)
            return;
        foreach (var s in surfaces)
        {
            var boxes = Boxes.Of(s);
            for (var t = 0; t < boxes.Min.Length; t++)
            {
                if (Reach(layers, boxes.UvMin[t], boxes.UvMax[t], boxes.Min[t], boxes.Max[t]) == 0)
                    continue;
                var (x0, y0, x1, y1) = PixelBox(boxes.UvMin[t], boxes.UvMax[t], tiles.Width, tiles.Height, rim);
                tiles.AddWrapped(x0, y0, x1, y1);
            }
        }
    }

    internal static void Paint(RgbaImage baseImage, byte[] output, LayerKind kind, IReadOnlyList<BakeSurface> surfaces, Prepared[] prepared,
                               BakeOptions options, TileSet? only, ISet<Guid>? reached, CancellationToken ct)
    {
        int w = baseImage.Width, h = baseImage.Height;
        var rim = Math.Max(0f, options.RimTexels);
        var bandCount = (h + BandRows - 1) / BandRows;
        var bands = new List<Tri>?[bandCount];
        var lastTri = new int[bandCount];
        var triId = 0;
        var size = new Vector2(w, h);
        for (var s = 0; s < surfaces.Count; s++)
        {
            var surf = surfaces[s];
            var boxes = Boxes.Of(surf);
            ct.ThrowIfCancellationRequested();
            for (var n = 0; n < boxes.Min.Length; n++)
            {
                if (only != null)
                {
                    var (x0, y0, x1, y1) = PixelBox(boxes.UvMin[n], boxes.UvMax[n], w, h, rim);
                    if (!only.TouchesWrapped(x0, y0, x1, y1))
                        continue;
                }
                var mask = Reach(prepared, boxes.UvMin[n], boxes.UvMax[n], boxes.Min[n], boxes.Max[n]);
                if (mask == 0)
                    continue;
                int i0 = surf.Indices[n * 3], i1 = surf.Indices[n * 3 + 1], i2 = surf.Indices[n * 3 + 2];
                Vector2 u0 = surf.Uvs[i0], u1 = surf.Uvs[i1], u2 = surf.Uvs[i2];
                var shift = Shift(u0, u1, u2);
                u0 -= shift; u1 -= shift; u2 -= shift;
                var (t, b) = TangentFrame(surf.Positions[i0], surf.Positions[i1], surf.Positions[i2], u0, u1, u2);
                var tri = new Tri(s, i0, i1, i2, u0 * size, u1 * size, u2 * size, rim, mask, t, b);
                triId++;
                for (var y = tri.MinY; y <= tri.MaxY + BandRows; y += BandRows)
                {
                    var band = Mod(Math.Min(y, tri.MaxY), h) / BandRows;
                    if (lastTri[band] == triId)
                        continue;
                    lastTri[band] = triId;
                    if (only == null || only.HasRow(band * BandRows >> TileLog.Shift))
                        (bands[band] ??= new List<Tri>()).Add(tri);
                }
            }
        }

        var src = baseImage.Pixels;
        Parallel.For(0, bandCount, options.Calm ? Work.Calm(ct) : Work.Quick(ct), band =>
        {
            int y0 = band * BandRows, y1 = Math.Min(h, y0 + BandRows), row = y0 >> TileLog.Shift;
            if (bands[band] == null && only == null || only != null && !only.HasRow(row))
                return;
            var count = (y1 - y0) * w;
            var done = ArrayPool<bool>.Shared.Rent(count);
            var fresh = ArrayPool<byte>.Shared.Rent(count * 4);
            try
            {
                Array.Fill(done, only != null, 0, count);
                CopySquares(src, y0 * w * 4, fresh, 0, w, y1 - y0, only, row);
                if (options.Dark)
                    NoLight(fresh.AsSpan(0, count * 4));
                if (only != null)
                    for (var c = 0; c < only.Columns; c++)
                        if (only[c, row])
                            for (var y = 0; y < y1 - y0; y++)
                                Array.Clear(done, y * w + c * TileLog.Side, Math.Min(w, (c + 1) * TileLog.Side) - c * TileLog.Side);
                if (bands[band] is { } tris)
                {
                    var hits = new bool[prepared.Length];
                    for (var pass = 0; pass < 2; pass++)
                        foreach (var tri in tris)
                        {
                            ct.ThrowIfCancellationRequested();
                            Raster(tri, pass == 0 ? 0f : rim, y0, y1, w, h, done, hits, surfaces[tri.Surface], prepared, kind, options, src, fresh);
                        }
                    if (reached != null)
                        lock (reached)
                            for (var i = 0; i < hits.Length; i++)
                                if (hits[i])
                                    reached.Add(prepared[i].Layer.Id);
                }
                CopySquares(fresh, 0, output, y0 * w * 4, w, y1 - y0, only, row);
            }
            finally
            {
                ArrayPool<bool>.Shared.Return(done);
                ArrayPool<byte>.Shared.Return(fresh);
            }
        });
    }

    private static void CopySquares(byte[] from, int fromAt, byte[] to, int toAt, int w, int rows, TileSet? only, int row)
    {
        if (only == null)
        {
            Buffer.BlockCopy(from, fromAt, to, toAt, w * rows * 4);
            return;
        }
        for (var c = 0; c < only.Columns; c++)
        {
            if (!only[c, row])
                continue;
            int x = c * TileLog.Side * 4, length = Math.Min(w * 4, x + TileLog.Side * 4) - x;
            for (var y = 0; y < rows; y++)
                Buffer.BlockCopy(from, fromAt + y * w * 4 + x, to, toAt + y * w * 4 + x, length);
        }
    }

    internal static void NoLight(Span<byte> pixels)
    {
        for (var o = 3; o < pixels.Length; o += 4)
            pixels[o] = 0;
    }

    /// <summary>Whether any texel has light (alpha over 0).</summary>
    internal static bool HasLight(RgbaImage image) => MemoryMarshal.Cast<byte, uint>(image.Pixels.AsSpan()).IndexOfAnyExceptInRange(0u, 0x00FFFFFFu) >= 0;

    internal static void CopyAlpha(RgbaImage from, RgbaImage to)
    {
        byte[] a = from.Pixels, b = to.Pixels;
        for (var o = 3; o < b.Length; o += 4)
            b[o] = a[o];
    }

    private static int Mod(int a, int m) => (a % m + m) % m;

    internal static bool InkReady(Layer l) => NormalMath.InkReady(l.Image!, l.RemoveColor ? l.KeyColor : null, l.KeyTolerance, l.ReliefFrom, l.ReliefSinks);

    internal static bool SameInk(Layer a, Layer b) =>
        a.FromInk == b.FromInk && a.RemoveColor == b.RemoveColor && a.KeyColor == b.KeyColor && a.KeyTolerance == b.KeyTolerance &&
        a.ReliefFrom == b.ReliefFrom && a.ReliefSinks == b.ReliefSinks;

    internal static Prepared Prepare(Layer l, BakeOptions options, IReadOnlyList<BakeSurface>? surfaces = null, RgbaImage? relief = null)
    {
        var limb = l.Mode == PlacementMode.Projected && l.Wrap ? LimbFit.Known(l.Origin, l.Direction, options.Body ?? surfaces ?? Array.Empty<BakeSurface>()) : null;
        var mask = l.Mask is { } m && m.Alpha.Length == m.Width * m.Height ? m : null;
        var ink = l.Kind == LayerKind.Normal && l.FromInk;
        var height = l.Kind == LayerKind.Normal && l.FromHeight && !ink;
        var image = ink ? relief ?? NormalMath.FromInk(l.Image!, l.RemoveColor ? l.KeyColor : null, l.KeyTolerance, l.ReliefFrom, l.ReliefSinks)
                  : height ? options.Heights?.Of(l.Image!) ?? NormalMath.FromHeight(l.Image!) : l.Image!;
        var adjusted = l;
        if (ink && l.RemoveColor)
        {
            adjusted = l.Snapshot();
            adjusted.RemoveColor = false;
        }
        var p = new Prepared
        {
            Layer = l, Projection = new Projection(l, limb), Image = image, Mask = mask, Adjust = new Adjust(adjusted),
            OpenGl = l.OpenGlNormal && !height && !ink,
            Tiles = l.Tiled && l.Mode == PlacementMode.Uv ? new Triplanar(l, image) : null,
        };
        if (l.Mode == PlacementMode.Uv)
        {
            var c = l.Bender.Active ? Projection.BentUvOutline(l) : Projection.UvCorners(l);
            p.UvMin = c.Aggregate(Vector2.Min);
            p.UvMax = c.Aggregate(Vector2.Max);
            if (l.Bender.Active)
            {
                var over = (p.UvMax - p.UvMin) * 0.01f;
                p.UvMin -= over;
                p.UvMax += over;
            }
        }
        else if (limb is { } f)
        {
            var across = 2 * f.Radius + f.Radius * 0.6f + 0.01f;
            var along = l.Bender.Reach(l.WorldSize);
            p.Radius = MathF.Sqrt(across * across + along * along);
        }
        else
            p.Radius = Projection.WorldRadius(l);
        return p;
    }

    private static ulong Reach(Prepared[] layers, Vector2 tmin, Vector2 tmax, Vector3 pmin, Vector3 pmax)
    {
        ulong mask = 0;
        for (var i = 0; i < layers.Length; i++)
        {
            var l = layers[i];
            bool hit;
            if (l.Layer.Mode == PlacementMode.Uv)
            {
                var wrapMax = tmax - Vector2.One;
                hit = Overlap(tmin, tmax, l.UvMin, l.UvMax) || (tmax.X > 1 || tmax.Y > 1) && Overlap(Vector2.Zero, Vector2.Max(wrapMax, Vector2.Zero), l.UvMin, l.UvMax);
            }
            else
            {
                var closest = Vector3.Clamp(l.Layer.Origin, pmin, pmax);
                hit = Vector3.DistanceSquared(closest, l.Layer.Origin) <= l.Radius * l.Radius;
            }
            if (hit)
                mask |= 1UL << i;
        }
        return mask;
    }

    private static bool Overlap(Vector2 amin, Vector2 amax, Vector2 bmin, Vector2 bmax) =>
        amin.X <= bmax.X && amax.X >= bmin.X && amin.Y <= bmax.Y && amax.Y >= bmin.Y;

    public static (Vector3 T, Vector3 B) TangentFrame(Vector3 p0, Vector3 p1, Vector3 p2, Vector2 u0, Vector2 u1, Vector2 u2)
    {
        Vector3 e1 = p1 - p0, e2 = p2 - p0;
        Vector2 d1 = u1 - u0, d2 = u2 - u0;
        var det = d1.X * d2.Y - d2.X * d1.Y;
        if (MathF.Abs(det) < 1e-12f)
            return (Vector3.UnitX, -Vector3.UnitY);
        var r = 1f / det;
        return ((e1 * d2.Y - e2 * d1.Y) * r, (e2 * d1.X - e1 * d2.X) * r);
    }

    private static void Raster(in Tri tri, float rim, int y0, int y1, int w, int h, bool[] done, bool[] hits, BakeSurface s, Prepared[] layers,
                               LayerKind kind, BakeOptions o, byte[] src, byte[] dst)
    {
        Vector2 a = tri.P0, b = tri.P1, c = tri.P2;
        var area = Edge(a, b, c);
        if (MathF.Abs(area) < 1e-8f)
            return;
        var sign = area > 0 ? 1f : -1f;
        float lbc = Vector2.Distance(b, c), lca = Vector2.Distance(c, a), lab = Vector2.Distance(a, b);
        var invArea = 1f / area;
        Vector3 v0 = s.Positions[tri.I0], v1 = s.Positions[tri.I1], v2 = s.Positions[tri.I2];
        var step = new TexelStep(new Vector2(1f / w, 1f / h), (v0 * (b.Y - c.Y) + v1 * (c.Y - a.Y) + v2 * (a.Y - b.Y)) * invArea,
                                 (v0 * (c.X - b.X) + v1 * (a.X - c.X) + v2 * (b.X - a.X)) * invArea, o.KeepInk ? Footprint.MostInDraft : Footprint.Most);

        for (var py = tri.MinY; py <= tri.MaxY; py++)
        {
            var wy = Mod(py, h);
            if (wy < y0 || wy >= y1)
                continue;
            for (var px = tri.MinX; px <= tri.MaxX; px++)
            {
                var wx = Mod(px, w);
                var di = (wy - y0) * w + wx;
                if (done[di])
                    continue;
                var p = new Vector2(px + 0.5f, py + 0.5f);
                float e0 = Edge(b, c, p) * sign, e1 = Edge(c, a, p) * sign, e2 = Edge(a, b, p) * sign;
                if (rim <= 0)
                {
                    if (e0 < 0 || e1 < 0 || e2 < 0)
                        continue;
                }
                else if (e0 < -rim * lbc || e1 < -rim * lca || e2 < -rim * lab)
                    continue;
                done[di] = true;
                float b0 = Edge(b, c, p) * invArea, b1 = Edge(c, a, p) * invArea, b2 = 1f - b0 - b1;
                var pos = v0 * b0 + v1 * b1 + v2 * b2;
                var nrm = s.Normals[tri.I0] * b0 + s.Normals[tri.I1] * b1 + s.Normals[tri.I2] * b2;
                var uv = new Vector2((wx + 0.5f) / w, (wy + 0.5f) / h);
                int o4 = (wy * w + wx) * 4, d4 = di * 4;
                if (kind == LayerKind.Color)
                    ShadeColor(uv, pos, nrm, step, tri.Layers, layers, hits, src, dst, o4, d4, o.PaintAlpha, o.Isolated);
                else if (kind == LayerKind.Normal)
                    ShadeNormal(uv, pos, nrm, step, tri, layers, hits, o, src, dst, o4, d4);
                else
                    ShadeMask(uv, pos, nrm, step, tri.Layers, layers, hits, dst, d4);
            }
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    private static void ShadeColor(Vector2 uv, Vector3 pos, Vector3 nrm, in TexelStep step, ulong mask, Prepared[] layers, bool[] hits, byte[] src, byte[] dst, int o4, int d4,
                                   bool paintAlpha = false, bool isolated = false)
    {
        var col = new Vector3(src[o4], src[o4 + 1], src[o4 + 2]) / 255f;
        var cover = src[o4 + 3] / 255f;
        var changed = false;
        for (var i = 0; i < layers.Length; i++)
        {
            if ((mask >> i & 1) == 0)
                continue;
            var l = layers[i];
            if (!l.Projection.Map(uv, pos, nrm, out var st, out var weight))
                continue;
            hits[i] = true;
            var alpha = Ink(l, uv, st, pos, nrm, weight, step, out var s);
            if (alpha <= 0)
                continue;
            var blended = l.Layer.Blend switch
            {
                BlendMode.Multiply => col * s,
                BlendMode.Screen => Vector3.One - (Vector3.One - col) * (Vector3.One - s),
                BlendMode.Overlay => new Vector3(Overlay(col.X, s.X), Overlay(col.Y, s.Y), Overlay(col.Z, s.Z)),
                _ => s,
            };
            var k = Math.Min(1f, alpha);
            if (paintAlpha)
            {
                if (isolated)
                    blended = Vector3.Lerp(s, blended, cover);
                var a = cover + k * (1 - cover);
                if (a > 1e-5f)
                    col = (col * cover * (1 - k) + Vector3.Clamp(blended, Vector3.Zero, Vector3.One) * k) / a;
                cover = a;
            }
            else
                col = Vector3.Lerp(col, Vector3.Clamp(blended, Vector3.Zero, Vector3.One), k);
            changed = true;
        }
        if (!changed)
            return;
        dst[d4] = ToByte(col.X);
        dst[d4 + 1] = ToByte(col.Y);
        dst[d4 + 2] = ToByte(col.Z);
        if (paintAlpha)
            dst[d4 + 3] = ToByte(cover);
    }

    /// <summary>How opaque a colour layer is at a point, over 1 where it is more than solid, and its colour there.</summary>
    private static float Ink(Prepared l, Vector2 uv, Vector2 st, Vector3 pos, Vector3 nrm, float weight, in TexelStep step, out Vector3 colour)
    {
        colour = default;
        var whole = l.Layer.Tint.W * l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
        if (whole <= 0)
            return 0f;
        float alpha;
        if (l.Tiles is { } tiles)
        {
            var raw = tiles.Sample(l.Image, pos, nrm);
            alpha = Layer.Solidify(raw.W, l.Layer.Solidity);
            colour = Tinted(l, raw);
        }
        else if (l.Over(uv, pos, nrm, st, step) is { Single: false } over)
        {
            var sum = Vector3.Zero;
            alpha = 0f;
            for (var y = 0; y < over.Rows; y++)
                for (var x = 0; x < over.Columns; x++)
                {
                    var a = InkAt(l, over.At(st, x, y), out var c);
                    alpha += a;
                    sum += c * a;
                }
            if (alpha <= 0)
                return 0f;
            colour = sum / alpha;
            alpha /= over.Rows * over.Columns;
        }
        else
            alpha = InkAt(l, st, out colour);
        return alpha * whole;
    }

    private static float InkAt(Prepared l, Vector2 st, out Vector3 colour)
    {
        colour = default;
        // Outside the picture there is nothing, not its last pixel again.
        if (st.X is < 0f or > 1f || st.Y is < 0f or > 1f)
            return 0f;
        // The alpha of a skin is not how opaque it is.
        var raw = l.Layer.Restores ? Sampler.Channels(l.Image, st) : l.Adjust.Sample(l.Image, st);
        var alpha = l.Layer.Restores ? 1f : Layer.Solidify(raw.W, l.Layer.Solidity);
        if (alpha > 0 && !l.Adjust.None)
            alpha *= l.Adjust.Alpha(st, raw);
        if (alpha <= 0)
            return 0f;
        colour = Tinted(l, raw);
        return alpha;
    }

    private static Vector3 Tinted(Prepared l, Vector4 raw)
    {
        var tint = new Vector3(l.Layer.Tint.X, l.Layer.Tint.Y, l.Layer.Tint.Z);
        return l.Layer.TintMode == TintMode.Replace ? tint : l.Adjust.Colour(new Vector3(raw.X, raw.Y, raw.Z)) * tint;
    }

    /// <summary>The picture of a layer at a texel, with what its adjustments take away from it.</summary>
    private static Vector4 Look(Prepared l, Vector2 uv, Vector2 st, Vector3 pos, Vector3 nrm, in TexelStep step)
    {
        var over = l.Over(uv, pos, nrm, st, step);
        if (over.Single)
            return LookAt(l, st);
        var sum = Vector4.Zero;
        for (var y = 0; y < over.Rows; y++)
            for (var x = 0; x < over.Columns; x++)
            {
                var at = over.At(st, x, y);
                if (at.X is < 0f or > 1f || at.Y is < 0f or > 1f)
                    continue;
                var px = LookAt(l, at);
                sum += new Vector4(px.X * px.W, px.Y * px.W, px.Z * px.W, px.W);
            }
        return sum.W <= 1e-6f ? Vector4.Zero : new Vector4(sum.X / sum.W, sum.Y / sum.W, sum.Z / sum.W, sum.W / (over.Rows * over.Columns));
    }

    /// <summary>How much of the skin under it a layer that restores it brings back at a point, and all four channels of that skin.</summary>
    private static float Restored(Prepared l, Vector2 uv, Vector2 st, Vector3 pos, Vector3 nrm, float weight, in TexelStep step, out Vector4 skin)
    {
        skin = default;
        var amount = Math.Min(1f, l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f));
        if (amount <= 0f)
            return 0f;
        var over = l.Over(uv, pos, nrm, st, step);
        if (over.Single)
        {
            skin = Sampler.Channels(l.Image, st);
            return amount;
        }
        for (var y = 0; y < over.Rows; y++)
            for (var x = 0; x < over.Columns; x++)
                skin += Sampler.Channels(l.Image, Vector2.Clamp(over.At(st, x, y), Vector2.Zero, Vector2.One));
        skin /= over.Rows * over.Columns;
        return amount;
    }

    private static byte Towards(byte from, float to, float k) => ToByte(from / 255f + (to - from / 255f) * k);

    private static Vector4 LookAt(Prepared l, Vector2 st)
    {
        var px = l.Adjust.Sample(l.Image, st);
        if (px.W > 0 && !l.Adjust.None)
            px.W *= l.Adjust.Alpha(st, px);
        return px;
    }

    private static float Overlay(float b, float s) => b < 0.5f ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s);

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    private static void ShadeNormal(Vector2 uv, Vector3 pos, Vector3 nrm, in TexelStep step, in Tri tri, Prepared[] layers, bool[] hits, BakeOptions o, byte[] src, byte[] dst, int o4, int d4)
    {
        var flipBase = !o.GameNormalGreenDown;
        var baseN = NormalMath.Decode(src[o4], src[o4 + 1], flipBase);
        var result = baseN;
        var changed = false;
        Vector3 n = default, t = default, bt = default;
        var frame = false;
        var light = 0f;
        for (var i = 0; i < layers.Length; i++)
        {
            if ((tri.Layers >> i & 1) == 0)
                continue;
            var l = layers[i];
            if (!l.Projection.Map(uv, pos, nrm, out var st, out var weight))
                continue;
            hits[i] = true;
            if (l.Layer.Restores)
            {
                var back = Restored(l, uv, st, pos, nrm, weight, step, out var skin);
                if (back <= 0)
                    continue;
                var clean = NormalMath.Decode(ToByte(skin.X), ToByte(skin.Y), flipBase);
                result = back >= 1f ? clean : Vector3.Normalize(Vector3.Lerp(result, clean, back));
                dst[d4 + 2] = Towards(dst[d4 + 2], skin.Z, back);
                // While only what is painted gives off light, the alpha is no longer that of the skin.
                if (!o.Dark)
                    dst[d4 + 3] = Towards(dst[d4 + 3], skin.W, back);
                changed = true;
                continue;
            }
            if (l.Layer.Lights)
            {
                var ink = Math.Min(1f, Ink(l, uv, st, pos, nrm, weight, step, out var colour));
                // Only the shape fades: how much light the layer gives stays as it was chosen.
                if (l.Layer.Dazzle > 0f && ink > 0f)
                    ink = Math.Clamp(l.Layer.Opacity, 0f, 1f) is var whole && ink < whole ? whole * LightFade.Fade(ink / whole, l.Layer.Dazzle) : ink;
                ink *= Math.Clamp(l.Layer.Strength, 0f, 1f);
                if (l.Layer.GlowFrom == GlowSource.LightParts)
                    ink *= Math.Clamp(0.2126f * colour.X + 0.7152f * colour.Y + 0.0722f * colour.Z, 0f, 1f);
                light = MathF.Max(light, ink);
                continue;
            }
            if (l.Tiles is { } tiles)
            {
                if (!frame)
                {
                    (t, bt, n) = NormalMath.Orthonormal(tri.T, tri.B, nrm);
                    frame = true;
                }
                var factor = l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
                if (factor <= 0)
                    continue;
                var drops = tiles.SampleRelief(l.Image, pos, t, bt, n, l.OpenGl, l.Layer.Strength, factor, out var covered);
                if (covered <= 0)
                    continue;
                result = NormalMath.Rnm(result, drops);
                changed = true;
                continue;
            }
            var px = Look(l, uv, st, pos, nrm, step);
            var amount = px.W * l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
            if (amount <= 0)
                continue;
            var detail = NormalMath.FromPicture(px.X, px.Y, l.OpenGl, l.Layer.Strength * Math.Min(1f, amount));
            if (l.Layer.Mode == PlacementMode.Projected && !frame)
            {
                (t, bt, n) = NormalMath.Orthonormal(tri.T, tri.B, nrm);
                frame = true;
            }
            var inSkin = l.Projection.ToSkinTangent(detail, t, bt, n, st);
            if (inSkin.Z <= 0.01f)
                inSkin.Z = 0.01f;
            result = NormalMath.Rnm(result, Vector3.Normalize(inSkin));
            changed = true;
        }
        if (light > 0)
            dst[d4 + 3] = Math.Max(dst[d4 + 3], ToByte(light));
        if (!changed)
            return;
        var (r, g) = NormalMath.Encode(result, flipBase);
        dst[d4] = r;
        dst[d4 + 1] = g;
    }

    private static void ShadeMask(Vector2 uv, Vector3 pos, Vector3 nrm, in TexelStep step, ulong mask, Prepared[] layers, bool[] hits, byte[] dst, int o4)
    {
        for (var i = 0; i < layers.Length; i++)
        {
            if ((mask >> i & 1) == 0)
                continue;
            var l = layers[i];
            if (!l.Projection.Map(uv, pos, nrm, out var st, out var weight))
                continue;
            hits[i] = true;
            if (l.Layer.Restores)
            {
                var back = Restored(l, uv, st, pos, nrm, weight, step, out var skin);
                if (back <= 0)
                    continue;
                for (var channel = 0; channel < 4; channel++)
                    dst[o4 + channel] = Towards(dst[o4 + channel], skin[channel], back);
                continue;
            }
            var raw = l.Tiles is { } tiles ? tiles.Sample(l.Image, pos, nrm) : Look(l, uv, st, pos, nrm, step);
            var cover = raw.W * l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
            if (cover <= 0)
                continue;
            var c = l.Adjust.Colour(new Vector3(raw.X, raw.Y, raw.Z));
            var target = Math.Clamp(0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z, 0f, 1f);
            if (l.Layer.InvertMask)
                target = 1 - target;
            if (l.Layer.Paint == MaskPaint.Wet)
            {
                var k = Math.Min(1f, cover * target);
                if (k <= 0)
                    continue;
                var (shine, roughness) = WetSkin.TargetFor(l.Layer.WetGloss);
                dst[o4] = ToByte(dst[o4] / 255f + (shine - dst[o4] / 255f) * k);
                dst[o4 + 1] = ToByte(dst[o4 + 1] / 255f + (roughness - dst[o4 + 1] / 255f) * k);
                var dark = k * Math.Clamp(l.Layer.WetDarken, 0f, 1f);
                if (dark > 0)
                    dst[o4 + 2] = ToByte(dst[o4 + 2] / 255f + (WetSkin.DarkBlue - dst[o4 + 2] / 255f) * dark);
                continue;
            }
            var o = o4 + (int)l.Layer.Channel;
            dst[o] = ToByte(dst[o] / 255f + (target - dst[o] / 255f) * Math.Min(1f, cover));
        }
    }
}
