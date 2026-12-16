using DalamudPlugins.Shared.Textures;
using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Reads a picture between its pixels.</summary>
public static class Sampler
{
    /// <summary>
    /// Bilinear sample at <paramref name="st"/> (0–1, top-left origin), edges clamped. Colours are weighted by alpha
    /// (premultiplied), so transparent pixels never leak their colour into the edges of a tattoo. Returns RGBA in 0–1.
    /// </summary>
    public static Vector4 Bilinear(RgbaImage img, Vector2 st)
    {
        int w = img.Width, h = img.Height;
        float fx = st.X * w - 0.5f, fy = st.Y * h - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        int xa = Math.Clamp(x0, 0, w - 1), xb = Math.Clamp(x0 + 1, 0, w - 1);
        int ya = Math.Clamp(y0, 0, h - 1), yb = Math.Clamp(y0 + 1, 0, h - 1);
        var p = img.Pixels;
        var acc = Vector4.Zero;
        Add(ref acc, p, (ya * w + xa) * 4, (1 - tx) * (1 - ty));
        Add(ref acc, p, (ya * w + xb) * 4, tx * (1 - ty));
        Add(ref acc, p, (yb * w + xa) * 4, (1 - tx) * ty);
        Add(ref acc, p, (yb * w + xb) * 4, tx * ty);
        if (acc.W <= 1e-6f)
            return Vector4.Zero;
        return new Vector4(acc.X / acc.W, acc.Y / acc.W, acc.Z / acc.W, acc.W);
    }

    /// <summary>As <see cref="Bilinear"/>, but the picture repeats: <paramref name="st"/> outside 0–1 wraps around.</summary>
    public static Vector4 BilinearWrap(RgbaImage img, Vector2 st)
    {
        int w = img.Width, h = img.Height;
        float fx = st.X * w - 0.5f, fy = st.Y * h - 0.5f;
        float x0f = MathF.Floor(fx), y0f = MathF.Floor(fy);
        float tx = fx - x0f, ty = fy - y0f;
        int xa = Wrap((long)x0f, w), xb = Wrap((long)x0f + 1, w);
        int ya = Wrap((long)y0f, h), yb = Wrap((long)y0f + 1, h);
        var p = img.Pixels;
        var acc = Vector4.Zero;
        Add(ref acc, p, (ya * w + xa) * 4, (1 - tx) * (1 - ty));
        Add(ref acc, p, (ya * w + xb) * 4, tx * (1 - ty));
        Add(ref acc, p, (yb * w + xa) * 4, (1 - tx) * ty);
        Add(ref acc, p, (yb * w + xb) * 4, tx * ty);
        if (acc.W <= 1e-6f)
            return Vector4.Zero;
        return new Vector4(acc.X / acc.W, acc.Y / acc.W, acc.Z / acc.W, acc.W);
    }

    private static int Wrap(long v, int n) => (int)((v % n + n) % n);

    private static void Add(ref Vector4 acc, byte[] p, int o, float k)
    {
        if (k <= 0)
            return;
        var a = p[o + 3] / 255f * k;
        acc += new Vector4(p[o] / 255f * a, p[o + 1] / 255f * a, p[o + 2] / 255f * a, a);
    }
}
