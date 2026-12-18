using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>
/// The size a skin texture is painted at. Many skin textures are small for what is painted on them (a face's colour is
/// often 1024×2048, its normal map 512×1024, its mask 256×512; many body normal maps are 2048²), so a tattoo painted at
/// that size looks soft in game however sharp its picture is. With sharp textures each texture is painted at double
/// size until its longest side reaches <see cref="Max"/> (never smaller than it is): the skin under the layers is the
/// same, enlarged, and the layers are painted at the new size. The game takes textures of any size.
/// </summary>
public static class WorkSize
{
    /// <summary>Longest side a texture is enlarged to (as big as body textures are made).</summary>
    public const int Max = 4096;

    /// <summary>The size a texture of <paramref name="w"/>×<paramref name="h"/> is painted at.</summary>
    public static (int W, int H) For(int w, int h, bool sharp)
    {
        if (!sharp || w <= 0 || h <= 0)
            return (w, h);
        var k = 1;
        while (Math.Max(w, h) * k * 2 <= Max)
            k *= 2;
        return (w * k, h * k);
    }

    private static readonly ConditionalWeakTable<RgbaImage, RgbaImage> Enlarged = new();

    /// <summary>The texture to paint on: itself, or enlarged (once per texture, kept while the texture is).</summary>
    public static RgbaImage Base(RgbaImage texture, bool sharp)
    {
        var (w, h) = For(texture.Width, texture.Height, sharp);
        if (w == texture.Width && h == texture.Height)
            return texture;
        lock (Enlarged)
        {
            if (Enlarged.TryGetValue(texture, out var known) && known.Width == w && known.Height == h)
                return known;
        }
        var big = Resize(texture, w, h);
        lock (Enlarged)
            Enlarged.AddOrUpdate(texture, big);
        return big;
    }

    /// <summary>A copy at another size, bilinear (edges clamped), every channel alike (alpha is data on skin textures).</summary>
    public static RgbaImage Resize(RgbaImage src, int w, int h)
    {
        var dst = new byte[w * h * 4];
        var sp = src.Pixels;
        int sw = src.Width, sh = src.Height;
        Parallel.For(0, h, y =>
        {
            var fy = (y + 0.5f) * sh / h - 0.5f;
            var y0 = (int)MathF.Floor(fy);
            var ty = fy - y0;
            int ya = Math.Clamp(y0, 0, sh - 1), yb = Math.Clamp(y0 + 1, 0, sh - 1);
            for (var x = 0; x < w; x++)
            {
                var fx = (x + 0.5f) * sw / w - 0.5f;
                var x0 = (int)MathF.Floor(fx);
                var tx = fx - x0;
                int xa = Math.Clamp(x0, 0, sw - 1), xb = Math.Clamp(x0 + 1, 0, sw - 1);
                int a = (ya * sw + xa) * 4, b = (ya * sw + xb) * 4, c = (yb * sw + xa) * 4, d = (yb * sw + xb) * 4;
                var o = (y * w + x) * 4;
                for (var k = 0; k < 4; k++)
                {
                    var top = sp[a + k] + (sp[b + k] - sp[a + k]) * tx;
                    var bottom = sp[c + k] + (sp[d + k] - sp[c + k]) * tx;
                    dst[o + k] = (byte)Math.Clamp((int)MathF.Round(top + (bottom - top) * ty), 0, 255);
                }
            }
        });
        return new RgbaImage { Width = w, Height = h, Pixels = dst };
    }
}
