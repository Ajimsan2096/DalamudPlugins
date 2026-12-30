using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public static class Sampler
{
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

    /// <summary>The four channels each on its own: for the textures of a skin, whose alpha is not how opaque they are.</summary>
    public static Vector4 Channels(RgbaImage img, Vector2 st)
    {
        int w = img.Width, h = img.Height;
        float fx = st.X * w - 0.5f, fy = st.Y * h - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        int xa = Math.Clamp(x0, 0, w - 1), xb = Math.Clamp(x0 + 1, 0, w - 1);
        int ya = Math.Clamp(y0, 0, h - 1), yb = Math.Clamp(y0 + 1, 0, h - 1);
        var p = img.Pixels;
        Vector4 At(int x, int y) => new Vector4(p[(y * w + x) * 4], p[(y * w + x) * 4 + 1], p[(y * w + x) * 4 + 2], p[(y * w + x) * 4 + 3]) / 255f;
        return Vector4.Lerp(Vector4.Lerp(At(xa, ya), At(xb, ya), tx), Vector4.Lerp(At(xa, yb), At(xb, yb), tx), ty);
    }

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
