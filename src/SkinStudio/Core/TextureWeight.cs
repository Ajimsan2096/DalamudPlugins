using System;

namespace SkinStudio.Core;

/// <summary>What a texture takes: on disk, in the download of whoever sees the character, and in graphics memory.</summary>
public static class TextureWeight
{
    private const int Header = 80;

    /// <summary>Over this, one mod is a big part of what sync plugins allow for a whole character (375 MiB by default). As in Mod Curator.</summary>
    public const long Heavy = 75L << 20;

    /// <summary>A BC7 texture with all its smaller copies: a byte per texel, in blocks of 4×4.</summary>
    public static long Bc7(int width, int height)
    {
        long total = Header;
        for (int w = width, h = height; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
        {
            total += (w + 3L) / 4 * ((h + 3L) / 4) * 16;
            if (w <= 1 && h <= 1)
                return total;
        }
    }

    public static string Text(long bytes) => bytes switch
    {
        < 1L << 20 => $"{Math.Max(1, (bytes + 512) >> 10)} KiB",
        < 10L << 20 => $"{bytes / (double)(1 << 20):0.0} MiB",
        _ => $"{(bytes + (1 << 19)) >> 20} MiB",
    };
}
