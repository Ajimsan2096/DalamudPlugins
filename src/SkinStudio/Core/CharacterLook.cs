using System;
using System.Collections.Generic;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public sealed record CharacterColors
{
    public static readonly CharacterColors Neutral = new();

    public int FacePaintId { get; init; }
    public Vector3 Skin { get; init; } = new(1f);
    public Vector3 Lips { get; init; } = new(1f);
    public float LipOpacity { get; init; }
    public Vector3 Hair { get; init; } = new(0.25f);
    public Vector3 Highlight { get; init; } = new(0.25f);
    public bool Highlights { get; init; }
    public Vector3 LeftEye { get; init; } = new(0.3f);
    public Vector3 RightEye { get; init; } = new(0.3f);
    public Vector3 Feature { get; init; } = new(0.3f);
    public Vector4 FacePaint { get; init; } = Vector4.One;
    public float FacePaintScaleU { get; init; } = 1f;
    public float FacePaintOffsetU { get; init; }

    public override string ToString() =>
        $"skin {Hex(Skin)}, lips {Hex(Lips)} ×{LipOpacity:0.##}, hair {Hex(Hair)}{(Highlights ? $" + {Hex(Highlight)}" : "")}, eyes {Hex(LeftEye)}/{Hex(RightEye)}, " +
        $"feature {Hex(Feature)}, face paint {Hex(new Vector3(FacePaint.X, FacePaint.Y, FacePaint.Z))} ×{FacePaint.W:0.##} (u × {FacePaintScaleU:0.##} + {FacePaintOffsetU:0.##})";

    private static string Hex(Vector3 c) => $"#{CharacterLook.ToSrgb(c.X):X2}{CharacterLook.ToSrgb(c.Y):X2}{CharacterLook.ToSrgb(c.Z):X2}";
}

public enum EyeSide
{
    Both,
    Left,
    Right,
}

public sealed class LookMaterial
{
    public required string Shader { get; init; }
    public RgbaImage? Diffuse { get; init; }
    public RgbaImage? Normal { get; init; }
    public RgbaImage? Mask { get; init; }
    public RgbaImage? Index { get; init; }
    public Vector3[] Rows { get; init; } = Array.Empty<Vector3>();
    public bool OnFace { get; init; }

    public string Kind => Shader.ToLowerInvariant() switch
    {
        var s when s.StartsWith("iris") => "iris",
        var s when s.StartsWith("hair") => "hair",
        var s when s.StartsWith("skin") => "skin",
        var s when s.StartsWith("charactertattoo") => "tattoo",
        _ => "character",
    };
}

public static class CharacterLook
{
    public const byte AlphaCut = 128;

    private static readonly float[] ToLinearTable = BuildLinear();

    private const int SrgbSteps = 8192;
    private static readonly byte[] ToSrgbTable = BuildSrgb();

    public const float MaxLipCoverage = 0.2f;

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

    public static byte ToSrgb(float linear)
    {
        var c = Math.Clamp(linear, 0f, 1f);
        return c < 0.01f ? SrgbOf(c) : ToSrgbTable[(int)(c * SrgbSteps + 0.5f)];
    }

    private static Vector3 Linear(byte[] p, int o) => new(ToLinearTable[p[o]], ToLinearTable[p[o + 1]], ToLinearTable[p[o + 2]]);

    private static int At(RgbaImage img, int x, int y, int w, int h) =>
        ((int)((long)y * img.Height / h) * img.Width + (int)((long)x * img.Width / w)) * 4;

    public static RgbaImage Albedo(LookMaterial m, CharacterColors c, EyeSide side = EyeSide.Both)
    {
        var size = Largest(m.Diffuse, m.Normal, m.Mask, m.Index);
        var (w, h) = size ?? (4, 4);
        var result = New(w, h);
        var o = result.Pixels;
        var kind = m.Kind;
        var shapeInAlpha = kind == "tattoo" && HasClearParts(m.Normal);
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
                            color *= 0.25f + 0.75f * (k[ko + 3] / 255f);
                        if (n != null)
                            alpha = n[no + 3] / 255f;
                        break;
                    }
                    // Markings on the face: one colour, the one chosen for the facial features. The picture is only their shape.
                    case "tattoo":
                        color = c.Feature;
                        alpha = n == null ? 0f : n[no + (shapeInAlpha ? 3 : 2)] / 255f;
                        break;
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
                            alpha = MathF.Min(alpha, n[no + 2] / 255f);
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

    private static bool HasClearParts(RgbaImage? image)
    {
        if (image != null)
            for (var i = 3; i < image.Pixels.Length; i += 4)
                if (image.Pixels[i] < AlphaCut)
                    return true;
        return false;
    }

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

    public static RgbaImage Skin(RgbaImage color, RgbaImage? normal, CharacterColors c, bool face, RgbaImage? facePaint = null,
                                 IEnumerable<BakeSurface>? surfaces = null)
    {
        var result = New(color.Width, color.Height);
        Skin(result.Pixels, color, normal, c, face, facePaint, surfaces, new TileSet(color.Width, color.Height, true));
        return result;
    }

    internal static void Skin(byte[] dst, RgbaImage color, RgbaImage? normal, CharacterColors c, bool face, RgbaImage? facePaint,
                              IEnumerable<BakeSurface>? surfaces, TileSet tiles)
    {
        int w = color.Width, h = color.Height;
        var src = color.Pixels;
        var n = normal?.Pixels;
        void Row(int y, int x0, int x1)
        {
            for (var x = x0; x <= x1; x++)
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
        }
        System.Threading.Tasks.Parallel.ForEach(tiles.Rects(), Work.Quick(), r =>
        {
            for (var y = r.Y0; y <= r.Y1; y++)
                Row(y, r.X0, r.X1);
        });
        if (face && facePaint != null && surfaces != null && c.FacePaint.W > 0)
            LayFacePaint(dst, w, h, facePaint, c, surfaces, tiles);
    }

    private static void LayFacePaint(byte[] dst, int w, int h, RgbaImage paint, CharacterColors c, IEnumerable<BakeSurface> surfaces, TileSet tiles)
    {
        var tint = new Vector3(c.FacePaint.X, c.FacePaint.Y, c.FacePaint.Z);
        var done = new bool[w * h];
        foreach (var s in surfaces)
        {
            if (s.Uvs2 == null)
                continue;
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int a = s.Indices[t], b = s.Indices[t + 1], d = s.Indices[t + 2];
                var mid = (s.Uvs[a] + s.Uvs[b] + s.Uvs[d]) / 3f;
                var shift = new Vector2(MathF.Floor(mid.X), MathF.Floor(mid.Y));
                Vector2 pa = (s.Uvs[a] - shift) * new Vector2(w, h), pb = (s.Uvs[b] - shift) * new Vector2(w, h), pc = (s.Uvs[d] - shift) * new Vector2(w, h);
                Vector2 qa = PaintUv(s.Uvs2[a], c), qb = PaintUv(s.Uvs2[b], c), qc = PaintUv(s.Uvs2[d], c);
                var area = Cross(pb - pa, pc - pa);
                if (MathF.Abs(area) < 1e-6f)
                    continue;
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.X, MathF.Min(pb.X, pc.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(pa.X, MathF.Max(pb.X, pc.X))));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y))));
                if (x0 > x1 || y0 > y1 || !tiles.TouchesWrapped(x0, y0, x1, y1))
                    continue;
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        if (!tiles[x >> TileLog.Shift, y >> TileLog.Shift])
                            continue;
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float wa = Cross(pc - pb, p - pb) / area, wb = Cross(pa - pc, p - pc) / area, wc = 1 - wa - wb;
                        const float eps = -0.02f;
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

    private static RgbaImage New(int w, int h) => new() { Width = w, Height = h, Pixels = new byte[w * h * 4] };

    private static Vector2 PaintUv(Vector2 uv, CharacterColors c) => new(uv.X * c.FacePaintScaleU + c.FacePaintOffsetU, uv.Y);

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}

/// <summary>A skin texture with the character's colours, kept up to date square by square.</summary>
public sealed class TintedSkin
{
    private RgbaImage? result, normal;
    private Seen color, paint;
    private CharacterColors? tones;

    public RgbaImage Update(RgbaImage from, RgbaImage? normalMap, CharacterColors c, bool face, RgbaImage? facePaint, IEnumerable<BakeSurface> surfaces)
    {
        Seen now = Seen.Now(from.Pixels), paintNow = Seen.Now(facePaint?.Pixels);
        TileSet? tiles = null;
        if (result != null && result.Width == from.Width && result.Height == from.Height && ReferenceEquals(normal, normalMap) && tones == c && paintNow.Same(paint))
            tiles = now.Since(color, from.Width, from.Height);
        if (tiles == null)
        {
            if (result == null || result.Width != from.Width || result.Height != from.Height)
                result = new RgbaImage { Width = from.Width, Height = from.Height, Pixels = new byte[from.Pixels.Length] };
            tiles = new TileSet(from.Width, from.Height, true);
        }
        if (tiles.Any)
        {
            CharacterLook.Skin(result!.Pixels, from, normalMap, c, face, facePaint, surfaces, tiles);
            var log = TileLog.Of(result.Pixels, result.Width, result.Height);
            log.Touch(tiles);
            log.Commit();
        }
        (color, paint, normal, tones) = (now, paintNow, normalMap, c);
        return result!;
    }
}
