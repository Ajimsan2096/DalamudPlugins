using System;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public static class ColourOverlay
{
    public const float Gain = 4f;

    public static RgbaImage Changes(RgbaImage before, RgbaImage after)
    {
        int w = after.Width, h = after.Height;
        var px = new byte[w * h * 4];
        Changes(before, after, px, 0, 0, w, h);
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    /// <summary>Only the given part of the picture, written from the start of <paramref name="px"/>.</summary>
    public static void Changes(RgbaImage before, RgbaImage after, Span<byte> px, int x0, int y0, int width, int height)
    {
        int w = after.Width, h = after.Height;
        int bw = before.Width, bh = before.Height;
        var a = after.Pixels;
        var b = before.Pixels;
        px[..(width * height * 4)].Clear();
        var same = bw == w && bh == h;
        for (var y = y0; y < y0 + height; y++)
        {
            var by = same ? y : Math.Min(bh - 1, (int)((y + 0.5f) * bh / h));
            for (var x = x0; x < x0 + width; x++)
            {
                var bx = same ? x : Math.Min(bw - 1, (int)((x + 0.5f) * bw / w));
                var o = (y * w + x) * 4;
                var ob = (by * bw + bx) * 4;
                var d = Math.Max(Math.Abs(a[o] - b[ob]), Math.Max(Math.Abs(a[o + 1] - b[ob + 1]), Math.Abs(a[o + 2] - b[ob + 2])));
                if (d <= 2)
                    continue;
                var to = ((y - y0) * width + x - x0) * 4;
                px[to] = a[o];
                px[to + 1] = a[o + 1];
                px[to + 2] = a[o + 2];
                px[to + 3] = (byte)Math.Min(255f, d * Gain);
            }
        }
    }
}
