using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace SkinStudio.Core;

/// <summary>Settings of a bake.</summary>
public sealed class BakeOptions
{
    /// <summary>
    /// The game's normal maps store green along +v (texture down, the DirectX convention). False if they turn out to
    /// be the other way; layers are converted either way.
    /// </summary>
    public bool GameNormalGreenDown { get; init; } = true;
    /// <summary>Paint small textures enlarged (see <see cref="WorkSize"/>), so layers come out sharp in game.</summary>
    public bool Sharp { get; init; }
    /// <summary>Texels this far outside the triangles (in texels) are painted too, so seams and mipmaps show no gaps.</summary>
    public float RimTexels { get; init; } = 1.5f;
    /// <summary>
    /// Colour layers also paint the alpha ("over", as on a transparent picture): for a texture whose alpha is what shows,
    /// such as the face paint (<see cref="SkinStudio.Body.FacePaintSkin"/>). Otherwise the alpha is the game's data and stays.
    /// </summary>
    public bool PaintAlpha { get; init; }

    /// <summary>
    /// The whole body, to find the limb a wrapped layer goes round (null: the surfaces painted): the same limb for
    /// every skin, so a band over two of them (the neck: face and body) matches at their join.
    /// </summary>
    public IReadOnlyList<BakeSurface>? Body { get; init; }

    public BakeOptions With(bool paintAlpha) => With(paintAlpha, Body);

    public BakeOptions With(bool paintAlpha, IReadOnlyList<BakeSurface>? body) =>
        new() { Body = body, GameNormalGreenDown = GameNormalGreenDown, Sharp = Sharp, RimTexels = RimTexels, PaintAlpha = paintAlpha };
}

/// <summary>
/// Paints layers onto a skin texture. Every triangle of the surfaces is rasterised in texture space; each covered texel
/// (and a thin rim around the islands) is found on the body (position, normal, tangent frame), mapped into each layer's
/// picture and blended once, in layer order. Works in horizontal bands in parallel; a texel is painted by one triangle
/// only, so shared edges and rims are never blended twice.
/// </summary>
public static class Baker
{
    private const int BandRows = 32;

    private readonly struct Tri
    {
        public readonly int Surface, I0, I1, I2;
        public readonly Vector2 P0, P1, P2;        // texel space, unwrapped (shifted so the triangle starts in tile 0)
        public readonly int MinY, MaxY, MinX, MaxX;
        public readonly ulong Layers;
        public readonly Vector3 T, B;              // world tangent (+u) and bitangent (+v)

        public Tri(int surface, int i0, int i1, int i2, Vector2 p0, Vector2 p1, Vector2 p2, float rim, ulong layers, Vector3 t, Vector3 b)
        {
            Surface = surface; I0 = i0; I1 = i1; I2 = i2; P0 = p0; P1 = p1; P2 = p2; Layers = layers; T = t; B = b;
            MinX = (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X)) - rim);
            MaxX = (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X)) + rim);
            MinY = (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y)) - rim);
            MaxY = (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y)) + rim);
        }
    }

    private sealed class Prepared
    {
        public required Layer Layer;
        public required Projection Projection;
        public required RgbaImage Image;
        public Vector2 UvMin, UvMax;
        public float Radius;
        public LayerMask? Mask;
        public Adjust Adjust;
        /// <summary>Normal layers: read the picture's green as OpenGL (green up).</summary>
        public bool OpenGl;
        /// <summary>Repeated over the body in 3D (<see cref="Layer.Tiled"/>): how.</summary>
        public Triplanar? Tiles;
    }

    /// <summary>Most layers painted on one texture; the ones above are left out (see <see cref="Dropped"/>).</summary>
    public const int MaxLayers = 64;

    private static IEnumerable<Layer> Painted(IEnumerable<Layer> layers, LayerKind kind) =>
        layers.Where(l => l.Visible && l.Kind == kind && l.Image != null && l.Opacity > 0);

    /// <summary>How many of <paramref name="layers"/> are left out of a texture for being past <see cref="MaxLayers"/>.</summary>
    public static int Dropped(IEnumerable<Layer> layers, LayerKind kind) => Math.Max(0, Painted(layers, kind).Count() - MaxLayers);

    /// <summary>
    /// The base texture with the layers of <paramref name="kind"/> painted on. Layers that are hidden, have no
    /// picture or are of the other kind are skipped. At most <see cref="MaxLayers"/> layers per texture.
    /// </summary>
    public static RgbaImage Bake(RgbaImage baseImage, LayerKind kind, IReadOnlyList<BakeSurface> surfaces, IReadOnlyList<Layer> layers,
                                 BakeOptions? options = null, CancellationToken ct = default) =>
        Bake(baseImage, kind, surfaces, layers, null, options, ct);

    /// <summary>
    /// As <see cref="Bake(RgbaImage, LayerKind, IReadOnlyList{BakeSurface}, IReadOnlyList{Layer}, BakeOptions?, CancellationToken)"/>;
    /// <paramref name="reached"/> receives the ids of the layers that landed on at least one texel of the surfaces.
    /// </summary>
    public static RgbaImage Bake(RgbaImage baseImage, LayerKind kind, IReadOnlyList<BakeSurface> surfaces, IReadOnlyList<Layer> layers,
                                 ISet<Guid>? reached, BakeOptions? options = null, CancellationToken ct = default)
    {
        options ??= new BakeOptions();
        int w = baseImage.Width, h = baseImage.Height;
        var output = new RgbaImage { Width = w, Height = h, Pixels = (byte[])baseImage.Pixels.Clone() };
        var prepared = Painted(layers, kind).Take(MaxLayers).Select(l => Prepare(l, options.Body ?? surfaces)).ToArray();
        if (prepared.Length == 0 || surfaces.Count == 0)
            return output;

        // ---- triangles that some layer can reach, bucketed by band
        var rim = Math.Max(0f, options.RimTexels);
        var bandCount = (h + BandRows - 1) / BandRows;
        var bands = new List<Tri>[bandCount];
        for (var i = 0; i < bandCount; i++)
            bands[i] = new List<Tri>();
        var lastTri = new int[bandCount];
        var triId = 0;
        for (var s = 0; s < surfaces.Count; s++)
        {
            var surf = surfaces[s];
            for (var k = 0; k + 2 < surf.Indices.Length; k += 3)
            {
                int i0 = surf.Indices[k], i1 = surf.Indices[k + 1], i2 = surf.Indices[k + 2];
                Vector2 u0 = surf.Uvs[i0], u1 = surf.Uvs[i1], u2 = surf.Uvs[i2];
                var shift = new Vector2(MathF.Floor(MathF.Min(u0.X, MathF.Min(u1.X, u2.X))), MathF.Floor(MathF.Min(u0.Y, MathF.Min(u1.Y, u2.Y))));
                u0 -= shift; u1 -= shift; u2 -= shift;
                var mask = Reach(prepared, surf, i0, i1, i2, u0, u1, u2);
                if (mask == 0)
                    continue;
                var (t, b) = TangentFrame(surf.Positions[i0], surf.Positions[i1], surf.Positions[i2], u0, u1, u2);
                var size = new Vector2(w, h);
                var tri = new Tri(s, i0, i1, i2, u0 * size, u1 * size, u2 * size, rim, mask, t, b);
                // A triangle that crosses the bottom edge wraps to the top rows: list it in those bands too.
                triId++;
                for (var y = tri.MinY; y <= tri.MaxY + BandRows; y += BandRows)
                {
                    var band = Mod(Math.Min(y, tri.MaxY), h) / BandRows;
                    if (lastTri[band] == triId)
                        continue;
                    lastTri[band] = triId;
                    bands[band].Add(tri);
                }
            }
        }

        var src = baseImage.Pixels;
        var dst = output.Pixels;
        Parallel.For(0, bandCount, new ParallelOptions { CancellationToken = ct }, band =>
        {
            int y0 = band * BandRows, y1 = Math.Min(h, y0 + BandRows);
            var done = new bool[(y1 - y0) * w];
            var hits = new bool[prepared.Length];
            var tris = bands[band];
            // Pass 1: texels inside a triangle. Pass 2: the rim around the islands.
            for (var pass = 0; pass < 2; pass++)
                foreach (var tri in tris)
                {
                    ct.ThrowIfCancellationRequested();
                    Raster(tri, pass == 0 ? 0f : rim, y0, y1, w, h, done, hits, surfaces[tri.Surface], prepared, kind, options, src, dst);
                }
            if (reached != null)
                lock (reached)
                    for (var i = 0; i < hits.Length; i++)
                        if (hits[i])
                            reached.Add(prepared[i].Layer.Id);
        });
        return output;
    }

    private static int Mod(int a, int m) => (a % m + m) % m;

    private static Prepared Prepare(Layer l, IReadOnlyList<BakeSurface> surfaces)
    {
        var limb = l.Mode == PlacementMode.Projected && l.Wrap ? LimbFit.Fit(l.Origin, l.Direction, surfaces) : null;
        var mask = l.Mask is { } m && m.Alpha.Length == m.Width * m.Height ? m : null;
        // A height map becomes a normal map once (cached per picture); it is made with green down, like the game's.
        // The relief of a tattoo's ink (InkRelief) is made from its picture; its removed background colour is taken
        // out there, so the adjustments then only fade it.
        var ink = l.Kind == LayerKind.Normal && l.FromInk;
        var height = l.Kind == LayerKind.Normal && l.FromHeight && !ink;
        var image = ink ? NormalMath.FromInk(l.Image!, l.RemoveColor ? l.KeyColor : null, l.KeyTolerance, l.ReliefFrom, l.ReliefSinks)
                  : height ? NormalMath.FromHeight(l.Image!) : l.Image!;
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
                // The arc between two points of the outline goes a little past them.
                var over = (p.UvMax - p.UvMin) * 0.01f;
                p.UvMin -= over;
                p.UvMax += over;
            }
        }
        else if (limb is { } f)
        {
            // All the way around the limb, as far along it as the picture reaches.
            var across = 2 * f.Radius + f.Radius * 0.6f + 0.01f;
            var along = l.Bender.Reach(l.WorldSize); // turned, its corners reach furthest
            p.Radius = MathF.Sqrt(across * across + along * along);
        }
        else
            p.Radius = Projection.WorldRadius(l);
        return p;
    }

    /// <summary>Which layers can reach a triangle (bit i = layer i).</summary>
    private static ulong Reach(Prepared[] layers, BakeSurface s, int i0, int i1, int i2, Vector2 u0, Vector2 u1, Vector2 u2)
    {
        ulong mask = 0;
        var tmin = Vector2.Min(u0, Vector2.Min(u1, u2));
        var tmax = Vector2.Max(u0, Vector2.Max(u1, u2));
        Vector3 p0 = s.Positions[i0], p1 = s.Positions[i1], p2 = s.Positions[i2];
        var pmin = Vector3.Min(p0, Vector3.Min(p1, p2));
        var pmax = Vector3.Max(p0, Vector3.Max(p1, p2));
        for (var i = 0; i < layers.Length; i++)
        {
            var l = layers[i];
            bool hit;
            if (l.Layer.Mode == PlacementMode.Uv)
            {
                // The triangle may wrap (its texels are written modulo the texture size); test the tile it lands in.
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

    /// <summary>World directions of +u and +v on a triangle (from its positions and texture coordinates).</summary>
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
        // Lengths of the edges opposite each vertex: turn edge functions into distances in texels.
        float lbc = Vector2.Distance(b, c), lca = Vector2.Distance(c, a), lab = Vector2.Distance(a, b);
        var invArea = 1f / area;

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
                var pos = s.Positions[tri.I0] * b0 + s.Positions[tri.I1] * b1 + s.Positions[tri.I2] * b2;
                var nrm = s.Normals[tri.I0] * b0 + s.Normals[tri.I1] * b1 + s.Normals[tri.I2] * b2;
                var uv = new Vector2((wx + 0.5f) / w, (wy + 0.5f) / h);
                var o4 = (wy * w + wx) * 4;
                if (kind == LayerKind.Color)
                    ShadeColor(uv, pos, nrm, tri.Layers, layers, hits, src, dst, o4, o.PaintAlpha);
                else if (kind == LayerKind.Normal)
                    ShadeNormal(uv, pos, nrm, tri, layers, hits, o, src, dst, o4);
                else
                    ShadeMask(uv, pos, nrm, tri.Layers, layers, hits, dst, o4);
            }
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    // ------------------------------------------------------------------ colour

    private static void ShadeColor(Vector2 uv, Vector3 pos, Vector3 nrm, ulong mask, Prepared[] layers, bool[] hits, byte[] src, byte[] dst, int o4,
                                   bool paintAlpha = false)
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
            var raw = l.Tiles is { } tiles ? tiles.Sample(l.Image, pos, nrm) : l.Adjust.Sample(l.Image, st);
            var alpha = Layer.Solidify(raw.W, l.Layer.Solidity) * l.Layer.Tint.W * l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
            if (alpha > 0 && !l.Adjust.None && l.Tiles == null)
                alpha *= l.Adjust.Alpha(st, raw);
            if (alpha <= 0)
                continue;
            var tint = new Vector3(l.Layer.Tint.X, l.Layer.Tint.Y, l.Layer.Tint.Z);
            var s = l.Layer.TintMode == TintMode.Replace ? tint : l.Adjust.Colour(new Vector3(raw.X, raw.Y, raw.Z)) * tint;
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
                // Over a picture that may be transparent here: the colour weighed by how much of each is there.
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
        dst[o4] = ToByte(col.X);
        dst[o4 + 1] = ToByte(col.Y);
        dst[o4 + 2] = ToByte(col.Z);
        if (paintAlpha)
            dst[o4 + 3] = ToByte(cover);
    }

    private static float Overlay(float b, float s) => b < 0.5f ? 2 * b * s : 1 - 2 * (1 - b) * (1 - s);

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    // ------------------------------------------------------------------ normal maps

    private static void ShadeNormal(Vector2 uv, Vector3 pos, Vector3 nrm, in Tri tri, Prepared[] layers, bool[] hits, BakeOptions o, byte[] src, byte[] dst, int o4)
    {
        var flipBase = !o.GameNormalGreenDown;
        var baseN = NormalMath.Decode(src[o4], src[o4 + 1], flipBase);
        var result = baseN;
        var changed = false;
        Vector3 n = default, t = default, bt = default;
        var frame = false;
        for (var i = 0; i < layers.Length; i++)
        {
            if ((tri.Layers >> i & 1) == 0)
                continue;
            var l = layers[i];
            if (!l.Projection.Map(uv, pos, nrm, out var st, out var weight))
                continue;
            hits[i] = true;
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
            var px = l.Adjust.Sample(l.Image, st);
            var amount = px.W * l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
            if (amount > 0 && !l.Adjust.None)
                amount *= l.Adjust.Alpha(st, px);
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
        if (!changed)
            return;
        var (r, g) = NormalMath.Encode(result, flipBase);
        dst[o4] = r;
        dst[o4 + 1] = g;
    }

    // ------------------------------------------------------------------ mask texture (shine)

    /// <summary>
    /// One channel of the skin's mask texture, painted towards the picture's lightness (or its opposite), as much as
    /// the picture covers; the other channels are kept. A wet layer (<see cref="MaskPaint.Wet"/>) instead takes red,
    /// green towards wet skin (<see cref="WetSkin.TargetFor"/>) by the picture's lightness times its coverage, as
    /// Drenched lays its patterns over the skin, and blue towards <see cref="WetSkin.DarkBlue"/> by
    /// <see cref="Layer.WetDarken"/> (raising it darkens the skin, as Drenched does).
    /// </summary>
    private static void ShadeMask(Vector2 uv, Vector3 pos, Vector3 nrm, ulong mask, Prepared[] layers, bool[] hits, byte[] dst, int o4)
    {
        for (var i = 0; i < layers.Length; i++)
        {
            if ((mask >> i & 1) == 0)
                continue;
            var l = layers[i];
            if (!l.Projection.Map(uv, pos, nrm, out var st, out var weight))
                continue;
            hits[i] = true;
            var raw = l.Tiles is { } tiles ? tiles.Sample(l.Image, pos, nrm) : l.Adjust.Sample(l.Image, st);
            var cover = raw.W * l.Layer.Opacity * weight * (l.Mask?.Sample(st) ?? 1f);
            if (cover > 0 && !l.Adjust.None && l.Tiles == null)
                cover *= l.Adjust.Alpha(st, raw);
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
