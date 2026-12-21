using DalamudPlugins.Shared.Textures;
using System;

namespace SkinStudio.Core;

/// <summary>
/// What the colour layers changed on a skin's colour texture, as a picture to draw over its relief or shine texture:
/// the painted colour where it differs from the skin as it was, transparent where nothing changed. So a tattoo, a
/// photo of a wound or a scar's colour can be seen (and traced) while painting the relief.
/// </summary>
public static class ColourOverlay
{
    /// <summary>How strongly a change shows: a difference of a quarter of the full range is fully opaque.</summary>
    public const float Gain = 4f;

    /// <param name="before">The skin's colour texture as it was (any size: read at the same place).</param>
    /// <param name="after">The same texture with the layers painted on it.</param>
    public static RgbaImage Changes(RgbaImage before, RgbaImage after)
    {
        int w = after.Width, h = after.Height;
        int bw = before.Width, bh = before.Height;
        var a = after.Pixels;
        var b = before.Pixels;
        var px = new byte[w * h * 4];
        var same = bw == w && bh == h;
        for (var y = 0; y < h; y++)
        {
            var by = same ? y : Math.Min(bh - 1, (int)((y + 0.5f) * bh / h));
            for (var x = 0; x < w; x++)
            {
                var bx = same ? x : Math.Min(bw - 1, (int)((x + 0.5f) * bw / w));
                var o = (y * w + x) * 4;
                var ob = (by * bw + bx) * 4;
                var d = Math.Max(Math.Abs(a[o] - b[ob]), Math.Max(Math.Abs(a[o + 1] - b[ob + 1]), Math.Abs(a[o + 2] - b[ob + 2])));
                if (d <= 2)
                    continue; // compression noise, rounding
                px[o] = a[o];
                px[o + 1] = a[o + 1];
                px[o + 2] = a[o + 2];
                px[o + 3] = (byte)Math.Min(255f, d * Gain);
            }
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }
}
