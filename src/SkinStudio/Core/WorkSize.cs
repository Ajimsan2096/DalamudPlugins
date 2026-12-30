using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>How big the textures are painted, next to the size the skin has them.</summary>
public enum TextureSize
{
    /// <summary>As the skin has them.</summary>
    Original,
    /// <summary>Twice as big at most.</summary>
    Balanced,
    /// <summary>Doubled until they reach <see cref="WorkSize.Max"/>.</summary>
    Sharp,
}

public static class WorkSize
{
    public const int Max = 4096;

    private static readonly ConditionalWeakTable<RgbaImage, RgbaImage> Enlarged = new();

    public static (int W, int H) For(int w, int h, TextureSize size)
    {
        if (size == TextureSize.Original || w <= 0 || h <= 0)
            return (w, h);
        var k = 1;
        while (Math.Max(w, h) * k * 2 <= Max && (size == TextureSize.Sharp || k < 2))
            k *= 2;
        return (w * k, h * k);
    }

    public static RgbaImage Base(RgbaImage texture, TextureSize size)
    {
        var (w, h) = For(texture.Width, texture.Height, size);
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

    /// <summary>Lets go of the enlarged textures. They are made again when they are needed.</summary>
    public static void Forget()
    {
        lock (Enlarged)
            Enlarged.Clear();
    }

    public static RgbaImage Resize(RgbaImage src, int w, int h)
    {
        var dst = new byte[w * h * 4];
        var sp = src.Pixels;
        int sw = src.Width, sh = src.Height;
        Parallel.For(0, h, Work.Quick(), y =>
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

    /// <summary>Averages the big picture into the small one, only on the given squares of the small one.</summary>
    public static void Reduce(RgbaImage big, RgbaImage small, TileSet tiles)
    {
        int k = big.Width / small.Width;
        if (k < 1 || big.Width != small.Width * k || big.Height != small.Height * k)
            return;
        Parallel.ForEach(tiles.Rects(), Work.Calm(), r =>
        {
            for (var y = r.Y0; y <= r.Y1; y++)
                for (var x = r.X0; x <= r.X1; x++)
                {
                    int a = 0, b = 0, c = 0, d = 0;
                    for (var j = 0; j < k; j++)
                        for (var i = 0; i < k; i++)
                        {
                            var p = ((y * k + j) * big.Width + x * k + i) * 4;
                            a += big.Pixels[p];
                            b += big.Pixels[p + 1];
                            c += big.Pixels[p + 2];
                            d += big.Pixels[p + 3];
                        }
                    int o = (y * small.Width + x) * 4, n = k * k;
                    small.Pixels[o] = (byte)((a + n / 2) / n);
                    small.Pixels[o + 1] = (byte)((b + n / 2) / n);
                    small.Pixels[o + 2] = (byte)((c + n / 2) / n);
                    small.Pixels[o + 3] = (byte)((d + n / 2) / n);
                }
        });
        var log = TileLog.Of(small.Pixels, small.Width, small.Height);
        log.Touch(tiles);
        log.Commit();
    }
}
