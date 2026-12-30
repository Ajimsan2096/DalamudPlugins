using System;
using System.IO;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Formats;

public static class TexWriter
{
    /// <summary>Written a piece at a time: a buffer as big as the picture (64 MB) would stay in memory, one for each thread that ever wrote.</summary>
    private const int Piece = 2 << 20;
    private const uint Type2D = 0x00800000;
    private const uint FormatB8G8R8A8 = 0x1450;

    /// <param name="dazzle">How bright the light in its alpha is (<see cref="LightFade.Dazzle"/>), for the smaller copies.</param>
    /// <param name="copies">Whether it has smaller copies, which only the game uses.</param>
    /// <param name="brief">It will be deleted soon: Windows then keeps it in memory while there is enough, instead of writing it to disk.</param>
    public static void Write(string file, RgbaImage image, float dazzle = 0f, bool copies = true, bool brief = false)
    {
        var tmp = file + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            if (brief)
                Brief(tmp);
            Write(fs, image, dazzle, copies);
        }
        File.Move(tmp, file, true);
        Perf.Wrote(new FileInfo(file).Length, brief);
    }

    private static void Brief(string file)
    {
        try
        {
            File.SetAttributes(file, FileAttributes.Temporary);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is only written as any other.
        }
    }

    public static byte[] ToBytes(RgbaImage image, float dazzle = 0f)
    {
        using var ms = new MemoryStream();
        Write(ms, image, dazzle);
        return ms.ToArray();
    }

    public static void Write(Stream s, RgbaImage image, float dazzle = 0f, bool copies = true)
    {
        int w = image.Width, h = image.Height;
        var levels = 1;
        while (copies && levels < 13 && (w >> levels > 0 || h >> levels > 0))
            levels++;
        var header = new byte[80];
        BitConverter.GetBytes(Type2D).CopyTo(header, 0);
        BitConverter.GetBytes(FormatB8G8R8A8).CopyTo(header, 4);
        BitConverter.GetBytes((ushort)w).CopyTo(header, 8);
        BitConverter.GetBytes((ushort)h).CopyTo(header, 10);
        BitConverter.GetBytes((ushort)1).CopyTo(header, 12);
        header[14] = (byte)levels;
        header[15] = 1;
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
        var bgra = new byte[(int)Math.Min(Math.Max(Piece, w * 4L), w * 4L * h)];
        for (var i = 0; i < levels; i++)
        {
            var from = level;
            var stride = lw * 4;
            var rows = bgra.Length / stride;
            for (var top = 0; top < lh; top += rows)
            {
                var start = top * stride;
                var count = Math.Min(rows, lh - top);
                Parallel.For(0, count, Work.Calm(), y =>
                {
                    for (int o = y * stride, end = o + stride, p = start + o; o < end; o += 4, p += 4)
                    {
                        bgra[o] = from[p + 2];
                        bgra[o + 1] = from[p + 1];
                        bgra[o + 2] = from[p];
                        bgra[o + 3] = from[p + 3];
                    }
                });
                s.Write(bgra, 0, count * stride);
            }
            if (i + 1 < levels)
                (level, lw, lh) = Downsample(level, lw, lh, dazzle);
        }
    }

    /// <summary>Half the size. Bright light is averaged as it is seen: else a thin line of it grows wider in each copy.</summary>
    public static (byte[] Pixels, int Width, int Height) Downsample(byte[] src, int w, int h, float dazzle = 0f)
    {
        var seen = dazzle > 0f ? LightFade.Table(dazzle) : null;
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var dst = new byte[nw * nh * 4];
        Parallel.For(0, nh, Work.Calm(), y =>
        {
            int y0 = Math.Min(h - 1, y * 2), y1 = Math.Min(h - 1, y * 2 + 1);
            for (var x = 0; x < nw; x++)
            {
                int x0 = Math.Min(w - 1, x * 2), x1 = Math.Min(w - 1, x * 2 + 1);
                int a = (y0 * w + x0) * 4, b = (y0 * w + x1) * 4, c = (y1 * w + x0) * 4, d = (y1 * w + x1) * 4, o = (y * nw + x) * 4;
                for (var k = 0; k < 4; k++)
                    dst[o + k] = (byte)((src[a + k] + src[b + k] + src[c + k] + src[d + k] + 2) / 4);
                if (seen != null)
                    dst[o + 3] = (byte)MathF.Round(255f * LightFade.Fade(MathF.Min(1f, (seen[src[a + 3]] + seen[src[b + 3]] + seen[src[c + 3]] + seen[src[d + 3]]) / 4f), dazzle));
            }
        });
        return (dst, nw, nh);
    }
}
