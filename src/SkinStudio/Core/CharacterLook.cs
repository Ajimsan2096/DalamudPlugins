using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Your character's colours as the game hands them to its shaders (character creation: skin, lips, hair, eyes, face
/// paint). Colours are linear (0–1), as the game keeps them.
/// </summary>
public sealed record CharacterColors
{
    /// <summary>The face paint chosen in the character's looks (0: none), whatever file it loads.</summary>
    public int FacePaintId { get; init; }
    public Vector3 Skin { get; init; } = new(1f);
    public Vector3 Lips { get; init; } = new(1f);
    /// <summary>How much of <see cref="Lips"/> covers the lips (lipstick).</summary>
    public float LipOpacity { get; init; }
    public Vector3 Hair { get; init; } = new(0.25f);
    public Vector3 Highlight { get; init; } = new(0.25f);
    /// <summary>Highlights are on (the hair's highlight colour shows).</summary>
    public bool Highlights { get; init; }
    public Vector3 LeftEye { get; init; } = new(0.3f);
    public Vector3 RightEye { get; init; } = new(0.3f);
    /// <summary>The race feature's colour (tattoos, scales, limbal rings).</summary>
    public Vector3 Feature { get; init; } = new(0.3f);
    /// <summary>Face paint colour (alpha: how strong).</summary>
    public Vector4 FacePaint { get; init; } = Vector4.One;
    /// <summary>Face paint horizontal placement on the face's second texture coordinates: u × scale + offset (flipped face paint).</summary>
    public float FacePaintScaleU { get; init; } = 1f;
    public float FacePaintOffsetU { get; init; }

    /// <summary>Neutral colours (nothing read from the game).</summary>
    public static readonly CharacterColors Neutral = new();

    public override string ToString() =>
        $"skin {Hex(Skin)}, lips {Hex(Lips)} ×{LipOpacity:0.##}, hair {Hex(Hair)}{(Highlights ? $" + {Hex(Highlight)}" : "")}, eyes {Hex(LeftEye)}/{Hex(RightEye)}, " +
        $"feature {Hex(Feature)}, face paint {Hex(new Vector3(FacePaint.X, FacePaint.Y, FacePaint.Z))} ×{FacePaint.W:0.##} (u × {FacePaintScaleU:0.##} + {FacePaintOffsetU:0.##})";

    private static string Hex(Vector3 c) => $"#{CharacterLook.ToSrgb(c.X):X2}{CharacterLook.ToSrgb(c.Y):X2}{CharacterLook.ToSrgb(c.Z):X2}";
}

/// <summary>Which eye a part of the eyes is (their colours can differ).</summary>
public enum EyeSide
{
    Both,
    Left,
    Right,
}

/// <summary>A material of something drawn around the skin (eyes, lashes, piercings, hair): its shader and textures.</summary>
public sealed class LookMaterial
{
    public required string Shader { get; init; }
    public RgbaImage? Diffuse { get; init; }
    public RgbaImage? Normal { get; init; }
    public RgbaImage? Mask { get; init; }
    public RgbaImage? Index { get; init; }
    /// <summary>Diffuse colour of each colour table row (linear).</summary>
    public Vector3[] Rows { get; init; } = Array.Empty<Vector3>();
    /// <summary>Part of the face (hair shader there colours with the race feature colour, not highlights).</summary>
    public bool OnFace { get; init; }

    public string Kind => Shader.ToLowerInvariant() switch
    {
        var s when s.StartsWith("iris") => "iris",
        var s when s.StartsWith("hair") => "hair",
        var s when s.StartsWith("skin") => "skin",
        _ => "character",
    };
}

/// <summary>
/// The look of your character around the skin you paint, worked out from the textures and your character's colours,
/// as close to the game as a picture without its lighting can be: the colour of each texel (alpha: drawn or not).
/// </summary>
public static class CharacterLook
{
    /// <summary>Texels with less alpha than this are not drawn (hair strands, lash cut-outs).</summary>
    public const byte AlphaCut = 128;

    private static readonly float[] ToLinearTable = BuildLinear();

    private static float[] BuildLinear()
    {
        var t = new float[256];
        for (var i = 0; i < 256; i++)
        {
            var c = i / 255f;
            t[i] = c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
        return t;
    }

    public static float ToLinear(byte c) => ToLinearTable[c];

    private const int SrgbSteps = 8192;
    private static readonly byte[] ToSrgbTable = BuildSrgb();

    private static byte[] BuildSrgb()
    {
        var t = new byte[SrgbSteps + 1];
        for (var i = 0; i <= SrgbSteps; i++)
            t[i] = SrgbOf((float)i / SrgbSteps);
        return t;
    }

    private static byte SrgbOf(float c)
    {
        var s = c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
        return (byte)Math.Clamp((int)MathF.Round(s * 255f), 0, 255);
    }

    /// <summary>A linear colour channel (0–1) as an sRGB byte; dark values exactly, the rest from a table.</summary>
    public static byte ToSrgb(float linear)
    {
        var c = Math.Clamp(linear, 0f, 1f);
        return c < 0.01f ? SrgbOf(c) : ToSrgbTable[(int)(c * SrgbSteps + 0.5f)];
    }

    private static Vector3 Linear(byte[] p, int o) => new(ToLinearTable[p[o]], ToLinearTable[p[o + 1]], ToLinearTable[p[o + 2]]);

    /// <summary>A texel of <paramref name="img"/> at the place of texel (x, y) of a w × h picture (nearest).</summary>
    private static int At(RgbaImage img, int x, int y, int w, int h) =>
        ((int)((long)y * img.Height / h) * img.Width + (int)((long)x * img.Width / w)) * 4;

    /// <summary>
    /// The colour of a material around the skin, texel by texel, the way its shader colours it: eyes with your eye
    /// colour, hair and brows with your hair colours (highlights, or the race feature colour on the face), gear and
    /// piercings from their colour table, skin with your skin colour.
    /// </summary>
    public static RgbaImage Albedo(LookMaterial m, CharacterColors c, EyeSide side = EyeSide.Both)
    {
        var size = Largest(m.Diffuse, m.Normal, m.Mask, m.Index);
        var (w, h) = size ?? (4, 4);
        var result = New(w, h);
        var o = result.Pixels;
        var kind = m.Kind;
        var eye = side == EyeSide.Right ? c.RightEye : c.LeftEye;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var color = Vector3.One;
                var alpha = 1f;
                byte[]? n = m.Normal?.Pixels, k = m.Mask?.Pixels, d = m.Diffuse?.Pixels, ix = m.Index?.Pixels;
                int no = m.Normal != null ? At(m.Normal, x, y, w, h) : 0, ko = m.Mask != null ? At(m.Mask, x, y, w, h) : 0;
                int d0 = m.Diffuse != null ? At(m.Diffuse, x, y, w, h) : 0, i0 = m.Index != null ? At(m.Index, x, y, w, h) : 0;
                switch (kind)
                {
                    case "iris":
                        color = d != null ? Linear(d, d0) : new Vector3(0.8f);
                        if (k != null)
                            color *= Vector3.Lerp(Vector3.One, eye, k[ko + 2] / 255f);
                        break;
                    case "hair":
                    {
                        var influence = n != null ? n[no + 2] / 255f : 0f;
                        color = m.OnFace ? Vector3.Lerp(c.Hair, c.Feature, influence)
                                         : c.Highlights ? Vector3.Lerp(c.Hair, c.Highlight, influence) : c.Hair;
                        if (k != null)
                            color *= 0.25f + 0.75f * (k[ko + 3] / 255f); // the mask's alpha darkens (ambient occlusion)
                        if (n != null)
                            alpha = n[no + 3] / 255f;
                        break;
                    }
                    case "skin":
                        color = d != null ? Linear(d, d0) : new Vector3(0.8f);
                        if (n != null)
                            color *= Vector3.Lerp(Vector3.One, c.Skin, n[no + 2] / 255f);
                        if (d != null)
                            alpha = d[d0 + 3] / 255f;
                        break;
                    default:
                        color = RowColor(m, ix, i0, n, no) ?? Vector3.One;
                        if (d != null)
                        {
                            color *= Linear(d, d0);
                            alpha = d[d0 + 3] / 255f;
                        }
                        else if (ix == null && m.Rows.Length == 0)
                            color = new Vector3(0.6f);
                        if (n != null)
                            alpha = MathF.Min(alpha, n[no + 2] / 255f); // the normal's blue is the opacity
                        break;
                }
                var p = (y * w + x) * 4;
                o[p] = ToSrgb(color.X);
                o[p + 1] = ToSrgb(color.Y);
                o[p + 2] = ToSrgb(color.Z);
                o[p + 3] = alpha * 255f >= AlphaCut ? (byte)255 : (byte)0;
            }
        return result;
    }

    /// <summary>
    /// The colour table's colour at a texel: Dawntrail's index texture picks a pair of rows (red) and how far between
    /// them (green); older materials pick the row with the normal's alpha.
    /// </summary>
    private static Vector3? RowColor(LookMaterial m, byte[]? ix, int i0, byte[]? n, int no)
    {
        var rows = m.Rows;
        if (rows.Length == 0)
            return null;
        if (ix != null)
        {
            var pair = Math.Clamp((int)MathF.Round(ix[i0] / 17f), 0, rows.Length / 2 - 1);
            return Vector3.Lerp(rows[pair * 2], rows[Math.Min(rows.Length - 1, pair * 2 + 1)], ix[i0 + 1] / 255f);
        }
        if (n != null && rows.Length == 16)
        {
            var t = n[no + 3] / 255f * 15f;
            var r = Math.Clamp((int)MathF.Floor(t), 0, 15);
            return Vector3.Lerp(rows[r], rows[Math.Min(15, r + 1)], t - r);
        }
        return rows[0];
    }

    private static (int, int)? Largest(params RgbaImage?[] images)
    {
        (int, int)? best = null;
        foreach (var i in images)
            if (i != null && (best == null || i.Width * i.Height > best.Value.Item1 * best.Value.Item2))
                best = (i.Width, i.Height);
        return best;
    }

    /// <summary>
    /// The skin as the game colours it: the colour texture times your skin colour where the normal map's blue lets it;
    /// on the face, your lip colour where the normal's alpha marks the lips, and the face paint (laid on the face's
    /// second texture coordinates). <paramref name="color"/> is not changed.
    /// </summary>
    public static RgbaImage Skin(RgbaImage color, RgbaImage? normal, CharacterColors c, bool face, RgbaImage? facePaint = null,
                                 IEnumerable<BakeSurface>? surfaces = null)
    {
        int w = color.Width, h = color.Height;
        var result = New(w, h);
        var src = color.Pixels;
        var dst = result.Pixels;
        var n = normal?.Pixels;
        System.Threading.Tasks.Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var p = (y * w + x) * 4;
                var col = Linear(src, p);
                if (n != null)
                {
                    var no = At(normal!, x, y, w, h);
                    col *= Vector3.Lerp(Vector3.One, c.Skin, n[no + 2] / 255f);
                    if (face)
                        col = Vector3.Lerp(col, c.Lips, n[no + 3] / 255f * c.LipOpacity);
                }
                else
                    col *= c.Skin;
                dst[p] = ToSrgb(col.X);
                dst[p + 1] = ToSrgb(col.Y);
                dst[p + 2] = ToSrgb(col.Z);
                dst[p + 3] = src[p + 3];
            }
        });
        if (face && facePaint != null && surfaces != null && c.FacePaint.W > 0)
            LayFacePaint(result, facePaint, c, surfaces);
        return result;
    }

    /// <summary>
    /// Lays the face paint on the face's colour: each triangle is filled in the colour texture's place, reading the
    /// face paint at the triangle's second texture coordinates (moved as the game moves them for flipped paint).
    /// </summary>
    private static void LayFacePaint(RgbaImage target, RgbaImage paint, CharacterColors c, IEnumerable<BakeSurface> surfaces)
    {
        int w = target.Width, h = target.Height;
        var dst = target.Pixels;
        var tint = new Vector3(c.FacePaint.X, c.FacePaint.Y, c.FacePaint.Z);
        var done = new bool[w * h];
        foreach (var s in surfaces)
        {
            if (s.Uvs2 == null)
                continue;
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int a = s.Indices[t], b = s.Indices[t + 1], d = s.Indices[t + 2];
                // The whole triangle moved into the texture together (by its middle), so it never splits across an edge.
                var mid = (s.Uvs[a] + s.Uvs[b] + s.Uvs[d]) / 3f;
                var shift = new Vector2(MathF.Floor(mid.X), MathF.Floor(mid.Y));
                Vector2 pa = (s.Uvs[a] - shift) * new Vector2(w, h), pb = (s.Uvs[b] - shift) * new Vector2(w, h), pc = (s.Uvs[d] - shift) * new Vector2(w, h);
                Vector2 qa = PaintUv(s.Uvs2[a], c), qb = PaintUv(s.Uvs2[b], c), qc = PaintUv(s.Uvs2[d], c);
                var area = Cross(pb - pa, pc - pa);
                if (MathF.Abs(area) < 1e-6f)
                    continue;
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.X, MathF.Min(pb.X, pc.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(pa.X, MathF.Max(pb.X, pc.X))));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y))));
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float wa = Cross(pc - pb, p - pb) / area, wb = Cross(pa - pc, p - pc) / area, wc = 1 - wa - wb;
                        const float eps = -0.02f; // a little over the edges, so seams don't show
                        if (wa < eps || wb < eps || wc < eps || done[y * w + x])
                            continue;
                        done[y * w + x] = true;
                        var q = qa * wa + qb * wb + qc * wc;
                        if (q.X < 0 || q.X > 1 || q.Y < 0 || q.Y > 1)
                            continue;
                        var po = ((int)Math.Min(paint.Height - 1, q.Y * paint.Height) * paint.Width + (int)Math.Min(paint.Width - 1, q.X * paint.Width)) * 4;
                        var pp = paint.Pixels;
                        var cover = pp[po + 3] / 255f * c.FacePaint.W;
                        if (cover <= 0)
                            continue;
                        var col = Linear(pp, po) * tint;
                        var o = (y * w + x) * 4;
                        var under = Linear(dst, o);
                        var mixed = Vector3.Lerp(under, col, cover);
                        dst[o] = ToSrgb(mixed.X);
                        dst[o + 1] = ToSrgb(mixed.Y);
                        dst[o + 2] = ToSrgb(mixed.Z);
                    }
            }
        }
    }

    /// <summary>
    /// Face paint as a shape in the alpha channel (its colour is the face paint colour). Face paint textures keep their
    /// shape in the alpha, or, in one-channel formats with no alpha (fully opaque), in the red channel: then the
    /// red becomes the alpha. Says which channel held it.
    /// </summary>
    public static (RgbaImage Paint, bool FromRed) FacePaintShape(RgbaImage paint)
    {
        var px = paint.Pixels;
        for (var i = 3; i < px.Length; i += 4)
            if (px[i] < 250)
                return (paint, false);
        var result = New(paint.Width, paint.Height);
        var o = result.Pixels;
        for (var i = 0; i < px.Length; i += 4)
        {
            o[i] = o[i + 1] = o[i + 2] = 255;
            o[i + 3] = px[i];
        }
        return (result, true);
    }

    /// <summary>
    /// How much of the face's colour texture the lips' mask (the normal map's alpha) covers, over the face's
    /// triangles (0–1). Lips are a small part of a face: a mask over much of it is not a lip mask (older textures).
    /// </summary>
    public static float LipCoverage(RgbaImage normal, IEnumerable<BakeSurface> surfaces)
    {
        int w = normal.Width, h = normal.Height, inside = 0, lips = 0;
        var seen = new bool[w * h];
        foreach (var s in surfaces)
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                var mid = (s.Uvs[s.Indices[t]] + s.Uvs[s.Indices[t + 1]] + s.Uvs[s.Indices[t + 2]]) / 3f;
                var shift = new Vector2(MathF.Floor(mid.X), MathF.Floor(mid.Y));
                Vector2 pa = (s.Uvs[s.Indices[t]] - shift) * new Vector2(w, h), pb = (s.Uvs[s.Indices[t + 1]] - shift) * new Vector2(w, h),
                        pc = (s.Uvs[s.Indices[t + 2]] - shift) * new Vector2(w, h);
                var area = Cross(pb - pa, pc - pa);
                if (MathF.Abs(area) < 1e-6f)
                    continue;
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.X, MathF.Min(pb.X, pc.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(pa.X, MathF.Max(pb.X, pc.X))));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y))));
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float wa = Cross(pc - pb, p - pb) / area, wb = Cross(pa - pc, p - pc) / area;
                        if (wa < 0 || wb < 0 || wa + wb > 1 || seen[y * w + x])
                            continue;
                        seen[y * w + x] = true;
                        inside++;
                        if (normal.Pixels[(y * w + x) * 4 + 3] >= 128)
                            lips++;
                    }
            }
        return inside == 0 ? 0 : (float)lips / inside;
    }

    /// <summary>More of the face than this under the lip mask: not a lip mask.</summary>
    public const float MaxLipCoverage = 0.2f;

    private static RgbaImage New(int w, int h) => new() { Width = w, Height = h, Pixels = new byte[w * h * 4] };

    private static Vector2 PaintUv(Vector2 uv, CharacterColors c) => new(uv.X * c.FacePaintScaleU + c.FacePaintOffsetU, uv.Y);

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
