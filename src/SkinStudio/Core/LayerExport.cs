using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public static class LayerExport
{
    public const float ReliefThreshold = 0.012f;

    public static RgbaImage? Picture(Layer l)
    {
        if (l.Image is not { } src || !l.NeedsPicture || src.Pixels.Length < src.Width * src.Height * 4)
            return null;
        RgbaImage img;
        if (l.Kind == LayerKind.Normal && l.FromHeight)
            img = ReliefOnly(NormalMath.FromHeight(src), opaqueBackground: l.Painted || Opaque(src));
        else
            img = new RgbaImage { Width = src.Width, Height = src.Height, Pixels = (byte[])src.Pixels.Clone() };
        if (l.Kind == LayerKind.Color)
            Tint(img, l.Tint, l.TintMode);
        if (l.Mask is { } mask && !l.Tiled && mask.Alpha.Length == mask.Width * mask.Height && !mask.IsFull)
            ApplyMask(img, mask);
        return img;
    }

    public static RgbaImage ReliefOnly(RgbaImage normal, bool opaqueBackground)
    {
        int w = normal.Width, h = normal.Height;
        var src = normal.Pixels;
        var cover = new float[w * h];
        for (var i = 0; i < cover.Length; i++)
        {
            var x = (src[i * 4] - 128) / 127.5f;
            var y = (src[i * 4 + 1] - 128) / 127.5f;
            var tilt = MathF.Sqrt(x * x + y * y);
            cover[i] = Math.Clamp((tilt - ReliefThreshold) / (ReliefThreshold * 4), 0f, 1f);
        }
        var grown = new float[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var m = 0f;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int sx = x + dx, sy = y + dy;
                        if (sx >= 0 && sy >= 0 && sx < w && sy < h)
                            m = MathF.Max(m, cover[sy * w + sx]);
                    }
                grown[y * w + x] = m;
            }
        var px = new byte[w * h * 4];
        for (var i = 0; i < grown.Length; i++)
        {
            var o = i * 4;
            var a = grown[i] * (opaqueBackground ? 1f : src[o + 3] / 255f);
            if (a <= 0f)
            {
                px[o] = 128;
                px[o + 1] = 128;
                px[o + 2] = 255;
                px[o + 3] = 0;
                continue;
            }
            px[o] = src[o];
            px[o + 1] = src[o + 1];
            px[o + 2] = src[o + 2];
            px[o + 3] = (byte)MathF.Round(a * 255f);
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static bool Opaque(RgbaImage img)
    {
        var p = img.Pixels;
        var step = Math.Max(4, p.Length / 4 / 4096 * 4);
        for (var o = 3; o < p.Length; o += step)
            if (p[o] < 250)
                return false;
        return true;
    }

    private static void Tint(RgbaImage img, Vector4 tint, TintMode mode)
    {
        if (tint == Vector4.One && mode == TintMode.Multiply)
            return;
        var p = img.Pixels;
        for (var o = 0; o < p.Length; o += 4)
        {
            for (var c = 0; c < 3; c++)
            {
                var t = tint[c];
                p[o + c] = mode == TintMode.Replace ? ToByte(t) : (byte)MathF.Round(p[o + c] * Math.Clamp(t, 0f, 1f));
            }
            p[o + 3] = (byte)MathF.Round(p[o + 3] * Math.Clamp(tint.W, 0f, 1f));
        }
    }

    private static void ApplyMask(RgbaImage img, LayerMask mask)
    {
        int w = img.Width, h = img.Height;
        var p = img.Pixels;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4 + 3;
                if (p[o] == 0)
                    continue;
                var keep = mask.Sample(new Vector2((x + 0.5f) / w, (y + 0.5f) / h));
                p[o] = (byte)MathF.Round(p[o] * Math.Clamp(keep, 0f, 1f));
            }
    }

    private static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
