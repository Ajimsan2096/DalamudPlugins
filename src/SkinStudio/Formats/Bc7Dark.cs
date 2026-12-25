using System;
using System.IO;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Formats;

/// <summary>
/// Takes away the light that BC7 adds where there was none. In two of its block modes the lowest bit of the alpha is also the
/// one of the colours, so where the relief is rough a 0 comes back as up to 4 of 255. Nobody sees that in a normal alpha,
/// but on skin with light it is multiplied by its brightness: bright specks in the creases, others in each smaller copy.
/// </summary>
public static class Bc7Dark
{
    private const uint Format = 0x6432;
    private const int Header = 80, Block = 16;

    /// <summary>Makes the blocks of a .tex dark again where its picture had no alpha at all. Returns how many had some.</summary>
    public static int Clean(byte[] tex, RgbaImage from)
    {
        if (tex.Length < Header || BitConverter.ToUInt32(tex, 4) != Format)
            return 0;
        int w = BitConverter.ToUInt16(tex, 8), h = BitConverter.ToUInt16(tex, 10), levels = Math.Max(1, tex[14] & 0x7F);
        if (w != from.Width || h != from.Height)
            throw new InvalidDataException("the texture is not that picture");
        var lit = new bool[w * h];
        for (var i = 0; i < lit.Length; i++)
            lit[i] = from.Pixels[i * 4 + 3] != 0;
        var at = (int)BitConverter.ToUInt32(tex, 28);
        if (at < Header)
            at = Header;
        var changed = 0;
        for (var level = 0; level < levels; level++)
        {
            int columns = (w + 3) / 4, rows = (h + 3) / 4, start = at, lw = w, lh = h;
            if (start + (long)columns * rows * Block > tex.Length)
                break;
            // The smaller copies are blurred from the bigger one: a texel more around them.
            var around = level == 0 ? 0 : 1;
            var map = lit;
            Parallel.For(0, rows, Work.Calm(), () => 0, (y, _, sum) =>
            {
                for (var x = 0; x < columns; x++)
                    if (!Any(map, lw, lh, x * 4 - around, y * 4 - around, x * 4 + 4 + around, y * 4 + 4 + around) && Darken(tex.AsSpan(start + (y * columns + x) * Block, Block)))
                        sum++;
                return sum;
            }, sum => System.Threading.Interlocked.Add(ref changed, sum));
            at += columns * rows * Block;
            (lit, w, h) = Half(lit, w, h);
        }
        return changed;
    }

    private static bool Any(bool[] lit, int w, int h, int x0, int y0, int x1, int y1)
    {
        for (var y = Math.Max(0, y0); y < Math.Min(h, y1); y++)
            if (lit.AsSpan(y * w, w)[Math.Max(0, x0)..Math.Min(w, x1)].Contains(true))
                return true;
        return false;
    }

    private static (bool[] Lit, int W, int H) Half(bool[] lit, int w, int h)
    {
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var half = new bool[nw * nh];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (lit[y * w + x])
                    half[Math.Min(nh - 1, y / 2) * nw + Math.Min(nw - 1, x / 2)] = true;
        return (half, nw, nh);
    }

    /// <summary>Puts the ends that the alpha is mixed from at 0. The colours stay, or go down by the one bit they shared with it.</summary>
    private static bool Darken(Span<byte> block)
    {
        var mode = 0;
        while (mode < 8 && (block[0] >> mode & 1) == 0)
            mode++;
        // Modes 4 and 5 can keep the alpha in the place of a colour.
        switch (mode)
        {
            case 4:
                var turned = block[0] >> 5 & 3;
                return turned == 0 ? Clear(block, 38, 12) : Clear(block, 8 + (turned - 1) * 10, 10);
            case 5:
                turned = block[0] >> 6 & 3;
                return turned == 0 ? Clear(block, 50, 16) : Clear(block, 8 + (turned - 1) * 14, 14);
            case 6:
                return Clear(block, 49, 16);
            case 7:
                return Clear(block, 74, 24);
            // The others have no alpha: no encoder chooses them for a block without any.
            default:
                return false;
        }
    }

    private static bool Clear(Span<byte> block, int from, int count)
    {
        var any = false;
        for (var bit = from; bit < from + count; bit++)
        {
            any |= (block[bit >> 3] >> (bit & 7) & 1) != 0;
            block[bit >> 3] &= (byte)~(1 << (bit & 7));
        }
        return any;
    }
}
