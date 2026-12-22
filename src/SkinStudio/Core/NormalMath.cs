using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public static class NormalMath
{
    private static readonly ConditionalWeakTable<RgbaImage, RgbaImage> heightCache = new();
    private static readonly ConditionalWeakTable<RgbaImage, Dictionary<(bool, Vector3, float, ReliefSource, bool), RgbaImage>> inkCache = new();

    public static readonly Vector3 FlatColor = new(128 / 255f, 128 / 255f, 1f);

    public const float FlatTolerance = 0.03f;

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

    public static Vector3 Rnm(Vector3 baseN, Vector3 detail)
    {
        var t = baseN + new Vector3(0, 0, 1);
        var u = detail * new Vector3(-1, -1, 1);
        var r = t * Vector3.Dot(t, u) / t.Z - u;
        return r.LengthSquared() > 1e-12f ? Vector3.Normalize(r) : baseN;
    }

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
                var d = Vector3.Distance(c, k) / MathF.Sqrt(3f);
                var soft = MathF.Max(0.04f, tolerance * 0.5f);
                a *= Smooth(Math.Clamp((d - tolerance) / soft, 0f, 1f));
            }
            var lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
            var raised = detail ? a * (1f - lum) : a * (0.8f + 0.2f * (1f - lum));
            height[i] = sinks ? -raised : raised;
        }
        var r = Math.Max(1, (int)MathF.Round(MathF.Max(w, h) / (detail ? 1024f : 256f)));
        for (var pass = 0; pass < 2; pass++)
        {
            height = BoxBlur(height, w, h, r, true);
            height = BoxBlur(height, w, h, r, false);
        }
        float H(int x, int y) => height[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];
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
                px[o + 3] = ToByte(Smooth(Math.Clamp(MathF.Sqrt(gx * gx + gy * gy) / 0.1f, 0f, 1f)));
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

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
