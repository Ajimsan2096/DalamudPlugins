using System;
using System.Numerics;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public static class LayerExport
{
    public const float ReliefThreshold = 0.012f;

    /// <summary>
    /// The layer's picture as it is painted: with its adjustments, tint and erased parts. Its opacity and blending are
    /// left out, as they belong to where the picture is put.
    /// </summary>
    public static RgbaImage? Picture(Layer l)
    {
        if (l.Image is not { } src || !l.NeedsPicture || src.Pixels.Length < src.Width * src.Height * 4)
            return null;
        RgbaImage img;
        if (l.Kind == LayerKind.Normal && l.FromHeight)
            img = ReliefOnly(NormalMath.FromHeight(src), opaqueBackground: l.Painted || Opaque(src));
        else
            img = new RgbaImage { Width = src.Width, Height = src.Height, Pixels = (byte[])src.Pixels.Clone() };
        Adjusted(img, l);
        if (l.Kind == LayerKind.Color)
            Tint(img, l.Tint, l.TintMode);
        if (l.Mask is { } mask && !l.Tiled && mask.Alpha.Length == mask.Width * mask.Height && !mask.IsFull)
            ApplyMask(img, mask);
        return img;
    }

    /// <summary>The same steps as painting it (<see cref="Baker"/>), pixel by pixel.</summary>
    private static void Adjusted(RgbaImage img, Layer l)
    {
        var adjust = new Adjust(l);
        var solidity = l.Kind == LayerKind.Color ? l.Solidity : 1f;
        var invert = l.Kind == LayerKind.Mask && l.InvertMask;
        if (adjust.None && solidity <= 1.001f && !invert)
            return;
        // A pattern repeated over the body has no edges to fade.
        var placed = !(l.Tiled && l.Mode == PlacementMode.Uv);
        int w = img.Width, h = img.Height;
        var from = new RgbaImage { Width = w, Height = h, Pixels = (byte[])img.Pixels.Clone() };
        var p = img.Pixels;
        Parallel.For(0, h, Work.Calm(), y =>
        {
            for (var x = 0; x < w; x++)
            {
                var st = new Vector2((x + 0.5f) / w, (y + 0.5f) / h);
                var o = (y * w + x) * 4;
                var raw = placed ? adjust.Sample(from, st) : new Vector4(p[o], p[o + 1], p[o + 2], p[o + 3]) / 255f;
                var alpha = Layer.Solidify(raw.W, solidity);
                if (placed)
                    alpha *= adjust.Alpha(st, raw);
                p[o + 3] = ToByte(alpha);
                if (raw.W <= 0f)
                    continue;
                var c = adjust.Colour(new Vector3(raw.X, raw.Y, raw.Z));
                if (invert)
                    c = new Vector3(1f - (0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z));
                p[o] = ToByte(c.X);
                p[o + 1] = ToByte(c.Y);
                p[o + 2] = ToByte(c.Z);
            }
        });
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
