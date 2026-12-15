using DalamudPlugins.Shared.Textures;
using System;
using System.IO;

namespace SkinStudio.Formats;

/// <summary>
/// Writes an uncompressed game texture (.tex, B8G8R8A8) with its full mip chain. Fast enough for the live preview;
/// the saved mod uses Penumbra's BC7 conversion instead, which is much smaller.
/// </summary>
public static class TexWriter
{
    private const uint Type2D = 0x00800000;
    private const uint FormatB8G8R8A8 = 0x1450;

    public static void Write(string file, RgbaImage image)
    {
        var tmp = file + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            Write(fs, image);
        File.Move(tmp, file, true);
    }

    public static byte[] ToBytes(RgbaImage image)
    {
        using var ms = new MemoryStream();
        Write(ms, image);
        return ms.ToArray();
    }

    public static void Write(Stream s, RgbaImage image)
    {
        int w = image.Width, h = image.Height;
        var levels = 1;
        while (levels < 13 && (w >> levels > 0 || h >> levels > 0))
            levels++;
        var header = new byte[80];
        BitConverter.GetBytes(Type2D).CopyTo(header, 0);
        BitConverter.GetBytes(FormatB8G8R8A8).CopyTo(header, 4);
        BitConverter.GetBytes((ushort)w).CopyTo(header, 8);
        BitConverter.GetBytes((ushort)h).CopyTo(header, 10);
        BitConverter.GetBytes((ushort)1).CopyTo(header, 12);
        header[14] = (byte)levels;
        header[15] = 1; // array size
        for (var i = 0; i < 3; i++)
            BitConverter.GetBytes((uint)Math.Min(i, levels - 1)).CopyTo(header, 16 + i * 4);
        uint offset = 80;
        for (var i = 0; i < levels; i++)
        {
            BitConverter.GetBytes(offset).CopyTo(header, 28 + i * 4);
            offset += (uint)(Math.Max(1, w >> i) * Math.Max(1, h >> i) * 4);
        }
        s.Write(header);

        var level = image.Pixels;
        int lw = w, lh = h;
        for (var i = 0; i < levels; i++)
        {
            var bgra = new byte[lw * lh * 4];
            for (var p = 0; p < bgra.Length; p += 4)
            {
                bgra[p] = level[p + 2];
                bgra[p + 1] = level[p + 1];
                bgra[p + 2] = level[p];
                bgra[p + 3] = level[p + 3];
            }
            s.Write(bgra);
            if (i + 1 < levels)
                (level, lw, lh) = Downsample(level, lw, lh);
        }
    }

    /// <summary>Half size with a 2×2 box filter (a side of 1 stays 1).</summary>
    public static (byte[] Pixels, int Width, int Height) Downsample(byte[] src, int w, int h)
    {
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var dst = new byte[nw * nh * 4];
        for (var y = 0; y < nh; y++)
            for (var x = 0; x < nw; x++)
            {
                int x0 = Math.Min(w - 1, x * 2), x1 = Math.Min(w - 1, x * 2 + 1), y0 = Math.Min(h - 1, y * 2), y1 = Math.Min(h - 1, y * 2 + 1);
                for (var c = 0; c < 4; c++)
                    dst[(y * nw + x) * 4 + c] = (byte)((src[(y0 * w + x0) * 4 + c] + src[(y0 * w + x1) * 4 + c] +
                                                        src[(y1 * w + x0) * 4 + c] + src[(y1 * w + x1) * 4 + c] + 2) / 4);
            }
        return (dst, nw, nh);
    }
}
