using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>Tangent-space normal helpers: decoding, strength, frames and Reoriented Normal Mapping.</summary>
public static class NormalMath
{
    /// <summary>A normal from the red and green of a texel (blue is rebuilt, so 2-channel maps work too).</summary>
    public static Vector3 Decode(byte r, byte g, bool flipGreen)
    {
        float x = r / 255f * 2 - 1, y = g / 255f * 2 - 1;
        if (flipGreen)
            y = -y;
        return new Vector3(x, y, MathF.Sqrt(MathF.Max(0f, 1 - x * x - y * y)));
    }

    public static (byte R, byte G) Encode(Vector3 n, bool flipGreen)
    {
        n = Vector3.Normalize(n);
        var y = flipGreen ? -n.Y : n.Y;
        return (ToByte(n.X * 0.5f + 0.5f), ToByte(y * 0.5f + 0.5f));
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    /// <summary>
    /// A picture's normal (red and green in 0–1) in the game's convention, scaled by <paramref name="strength"/>
    /// (0 = flat, 1 = as drawn, 2 = twice as steep).
    /// </summary>
    public static Vector3 FromPicture(float r, float g, bool openGl, float strength)
    {
        float x = r * 2 - 1, y = g * 2 - 1;
        if (openGl)
            y = -y;
        x *= strength;
        y *= strength;
        var len2 = x * x + y * y;
        if (len2 > 0.999f)
        {
            var k = MathF.Sqrt(0.999f / len2);
            x *= k;
            y *= k;
            len2 = 0.999f;
        }
        return new Vector3(x, y, MathF.Sqrt(1 - len2));
    }

    /// <summary>Tangent and bitangent made perpendicular to the normal (keeping the bitangent's side).</summary>
    public static (Vector3 T, Vector3 B, Vector3 N) Orthonormal(Vector3 t, Vector3 b, Vector3 n)
    {
        n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.Normalize(Vector3.Cross(t, b));
        var to = t - n * Vector3.Dot(n, t);
        to = to.LengthSquared() > 1e-12f ? Vector3.Normalize(to) : Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var bo = b - n * Vector3.Dot(n, b) - to * Vector3.Dot(to, b);
        if (bo.LengthSquared() > 1e-12f)
            bo = Vector3.Normalize(bo);
        else
            bo = Vector3.Normalize(Vector3.Cross(n, to));
        return (to, bo, n);
    }

    /// <summary>
    /// Reoriented Normal Mapping (Barré-Brisebois and Hill): the detail normal follows the base's surface, so the
    /// skin's own relief stays and the new one sits on top of it.
    /// </summary>
    public static Vector3 Rnm(Vector3 baseN, Vector3 detail)
    {
        var t = baseN + new Vector3(0, 0, 1);
        var u = detail * new Vector3(-1, -1, 1);
        var r = t * Vector3.Dot(t, u) / t.Z - u;
        return r.LengthSquared() > 1e-12f ? Vector3.Normalize(r) : baseN;
    }

    private static readonly ConditionalWeakTable<RgbaImage, RgbaImage> heightCache = new();
    private static readonly ConditionalWeakTable<RgbaImage, object> flatCache = new();
    private static readonly ConditionalWeakTable<RgbaImage, Dictionary<(bool, Vector3, float, ReliefSource, bool), RgbaImage>> inkCache = new();

    /// <summary>
    /// A normal map (green down) of a tattoo's ink raised on the skin: the height is the ink (its opacity, a little
    /// more where it is darker), softened, and only its slopes are kept: the alpha follows the steepness, so the flat
    /// inside of the ink and the empty background leave the skin's own relief alone (a flat normal projected on a
    /// curved body would tilt it). <paramref name="key"/>: a background colour made transparent first. Cached.
    /// </summary>
    public static RgbaImage FromInk(RgbaImage img, Vector3? key = null, float tolerance = 0.15f,
                                    ReliefSource source = ReliefSource.Edges, bool sinks = false)
    {
        var byKey = inkCache.GetValue(img, _ => new Dictionary<(bool, Vector3, float, ReliefSource, bool), RgbaImage>());
        var id = (key != null, key ?? Vector3.Zero, key != null ? tolerance : 0f, source, sinks);
        lock (byKey)
        {
            if (!byKey.TryGetValue(id, out var made))
                byKey[id] = made = MakeFromInk(img, key, tolerance, source, sinks);
            return made;
        }
    }

    private static RgbaImage MakeFromInk(RgbaImage img, Vector3? key, float tolerance, ReliefSource source, bool sinks)
    {
        var detail = source == ReliefSource.Detail;
        int w = img.Width, h = img.Height;
        var src = img.Pixels;
        var height = new float[w * h];
        for (var i = 0; i < height.Length; i++)
        {
            var o = i * 4;
            var a = src[o + 3] / 255f;
            var c = new Vector3(src[o], src[o + 1], src[o + 2]) / 255f;
            if (key is { } k)
            {
                // The same removal as Adjust.Alpha: gone within the tolerance, back over a soft margin.
                var d = Vector3.Distance(c, k) / MathF.Sqrt(3f);
                var soft = MathF.Max(0.04f, tolerance * 0.5f);
                a *= Smooth(Math.Clamp((d - tolerance) / soft, 0f, 1f));
            }
            var lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
            // Edges: the ink as a plateau (a little higher where darker). Detail: the darkness itself, every line and
            // shade (fading out where the picture is transparent).
            var raised = detail ? a * (1f - lum) : a * (0.8f + 0.2f * (1f - lum));
            height[i] = sinks ? -raised : raised;
        }
        // Soften: two box blurs (close to a Gaussian), a little wider on big pictures; barely for detail, to keep it.
        var r = Math.Max(1, (int)MathF.Round(MathF.Max(w, h) / (detail ? 1024f : 256f)));
        for (var pass = 0; pass < 2; pass++)
        {
            height = BoxBlur(height, w, h, r, true);
            height = BoxBlur(height, w, h, r, false);
        }
        float H(int x, int y) => height[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];
        // Edges: the softened edge rises over about 4r pixels, k makes that about 35° at strength 1. Detail: a full
        // change from light to dark over a 128th of the picture is about 45° (like height maps, a little gentler).
        var steep = detail ? MathF.Max(w, h) / 128f : 2.8f * r;
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var gx = (H(x + 1, y) - H(x - 1, y)) * 0.5f * steep;
                var gy = (H(x, y + 1) - H(x, y - 1)) * 0.5f * steep;
                var n = Vector3.Normalize(new Vector3(-gx, -gy, 1f));
                var o = (y * w + x) * 4;
                px[o] = ToByte(n.X * 0.5f + 0.5f);
                px[o + 1] = ToByte(n.Y * 0.5f + 0.5f);
                px[o + 2] = ToByte(n.Z * 0.5f + 0.5f);
                // Only the slopes: about 6° and steeper count fully.
                px[o + 3] = ToByte(Smooth(Math.Clamp(MathF.Sqrt(gx * gx + gy * gy) / 0.1f, 0f, 1f)));
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>A running-sum box blur of radius <paramref name="r"/> along rows or columns (edges clamped).</summary>
    private static float[] BoxBlur(float[] v, int w, int h, int r, bool rows)
    {
        var o = new float[v.Length];
        int lines = rows ? h : w, len = rows ? w : h;
        var inv = 1f / (2 * r + 1);
        for (var line = 0; line < lines; line++)
        {
            int At(int i) => rows ? line * w + Math.Clamp(i, 0, len - 1) : Math.Clamp(i, 0, len - 1) * w + line;
            var sum = 0f;
            for (var i = -r; i <= r; i++)
                sum += v[At(i)];
            for (var i = 0; i < len; i++)
            {
                o[rows ? line * w + i : i * w + line] = sum * inv;
                sum += v[At(i + r + 1)] - v[At(i - r)];
            }
        }
        return o;
    }

    /// <summary>The flat blue of a normal map (pointing straight out), as a colour 0–1.</summary>
    public static readonly Vector3 FlatColor = new(128 / 255f, 128 / 255f, 1f);

    /// <summary>
    /// Tolerance for removing <see cref="FlatColor"/>: only near-flat pixels go, so gentle relief stays.
    /// </summary>
    public const float FlatTolerance = 0.03f;

    /// <summary>
    /// True when most of the picture's border is opaque flat blue: a normal map with a background instead of
    /// transparency. Flat is harmless on the texture, but a sticker on the body points it along the projection, so
    /// the whole rectangle would show where the body curves. Cached per picture.
    /// </summary>
    public static bool HasFlatBackground(RgbaImage img) => (bool)flatCache.GetValue(img, i => (object)MeasureFlatBackground(i));

    private static bool MeasureFlatBackground(RgbaImage img)
    {
        int w = img.Width, h = img.Height;
        if (w < 2 || h < 2 || img.Pixels.Length < w * h * 4)
            return false;
        int flat = 0, total = 0;
        void Test(int x, int y)
        {
            var o = (y * w + x) * 4;
            var p = img.Pixels;
            total++;
            if (p[o + 3] < 230)
                return;
            var d = new Vector3(p[o] / 255f, p[o + 1] / 255f, p[o + 2] / 255f) - FlatColor;
            if (d.Length() < 0.08f)
                flat++;
        }
        var step = Math.Max(1, Math.Max(w, h) / 256);
        for (var x = 0; x < w; x += step)
        {
            Test(x, 0);
            Test(x, h - 1);
        }
        for (var y = 0; y < h; y += step)
        {
            Test(0, y);
            Test(w - 1, y);
        }
        return total > 0 && flat >= total * 0.6f;
    }

    /// <summary>
    /// A normal map (green down, like the game's) from a height map: the picture's lightness is the height, white
    /// raised. Slopes come from a Sobel filter; a rise from black to white over a 64th of the picture's width is 45°.
    /// The alpha is kept. Made once per picture.
    /// </summary>
    public static RgbaImage FromHeight(RgbaImage height) => heightCache.GetValue(height, MakeFromHeight);

    private static RgbaImage MakeFromHeight(RgbaImage img)
    {
        int w = img.Width, h = img.Height;
        var src = img.Pixels;
        var lum = new float[w * h];
        for (var i = 0; i < lum.Length; i++)
            lum[i] = (0.2126f * src[i * 4] + 0.7152f * src[i * 4 + 1] + 0.0722f * src[i * 4 + 2]) / 255f;
        float H(int x, int y) => lum[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];
        var k = MathF.Max(w, h) / 64f;
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var gx = (H(x + 1, y - 1) + 2 * H(x + 1, y) + H(x + 1, y + 1) - H(x - 1, y - 1) - 2 * H(x - 1, y) - H(x - 1, y + 1)) / 8f;
                var gy = (H(x - 1, y + 1) + 2 * H(x, y + 1) + H(x + 1, y + 1) - H(x - 1, y - 1) - 2 * H(x, y - 1) - H(x + 1, y - 1)) / 8f;
                // Downhill: x towards the picture's right, y towards its bottom (green down).
                var n = Vector3.Normalize(new Vector3(-gx * k, -gy * k, 1f));
                var o = (y * w + x) * 4;
                px[o] = ToByte(n.X * 0.5f + 0.5f);
                px[o + 1] = ToByte(n.Y * 0.5f + 0.5f);
                px[o + 2] = ToByte(n.Z * 0.5f + 0.5f);
                px[o + 3] = src[o + 3];
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }
}
