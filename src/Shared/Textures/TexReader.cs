using System;
using System.IO;

namespace DalamudPlugins.Shared.Textures;

/// <summary>
/// Reads the first mip level of a game texture (.tex) into RGBA bytes, without any other plugin: uncompressed
/// formats, BC1–BC5 and BC7 (BC7 ported from bimg's decoder, the one Texture2DDecoder uses).
/// </summary>
public static class TexReader
{
    public static RgbaImage Read(string file) => Read(File.ReadAllBytes(file));

    public static RgbaImage Read(byte[] b)
    {
        if (b.Length < 80)
            throw new InvalidDataException("not a .tex file");
        var format = BitConverter.ToUInt32(b, 4);
        int w = BitConverter.ToUInt16(b, 8), h = BitConverter.ToUInt16(b, 10);
        var start = (int)BitConverter.ToUInt32(b, 28);
        if (start < 80 || start >= b.Length)
            start = 80;
        if (w == 0 || h == 0 || w > 16384 || h > 16384)
            throw new InvalidDataException($"bad size {w}x{h}");
        // The size written in the file has to be backed by its data before any memory is set aside for it.
        var blocks = (long)((w + 3) / 4) * ((h + 3) / 4);
        var needed = format switch
        {
            0x1450 or 0x1451 => (long)w * h * 4,
            0x1440 or 0x1441 => (long)w * h * 2,
            0x1130 or 0x1131 => (long)w * h,
            0x3420 or 0x6120 => blocks * 8,
            0x3430 or 0x3431 or 0x6230 or 0x6432 => blocks * 16,
            _ => throw new NotSupportedException($"texture format 0x{format:X4} is not supported"),
        };
        if (b.Length - start < needed)
            throw new InvalidDataException("truncated texture");
        var px = new byte[w * h * 4];
        var src = b.AsSpan(start);
        switch (format)
        {
            case 0x1450: Uncompressed(src, px, w * h, 4, (s, d) => { d[0] = s[2]; d[1] = s[1]; d[2] = s[0]; d[3] = s[3]; }); break;
            case 0x1451: Uncompressed(src, px, w * h, 4, (s, d) => { d[0] = s[2]; d[1] = s[1]; d[2] = s[0]; d[3] = 255; }); break;
            case 0x1440: Uncompressed(src, px, w * h, 2, (s, d) =>
            {
                var v = s[0] | s[1] << 8;
                d[2] = (byte)((v & 0xF) * 17); d[1] = (byte)((v >> 4 & 0xF) * 17); d[0] = (byte)((v >> 8 & 0xF) * 17); d[3] = (byte)((v >> 12 & 0xF) * 17);
            }); break;
            case 0x1441: Uncompressed(src, px, w * h, 2, (s, d) =>
            {
                var v = s[0] | s[1] << 8;
                d[2] = (byte)((v & 0x1F) * 255 / 31); d[1] = (byte)((v >> 5 & 0x1F) * 255 / 31); d[0] = (byte)((v >> 10 & 0x1F) * 255 / 31); d[3] = (byte)((v >> 15) * 255);
            }); break;
            case 0x1130: Uncompressed(src, px, w * h, 1, (s, d) => { d[0] = d[1] = d[2] = s[0]; d[3] = 255; }); break;
            case 0x1131: Uncompressed(src, px, w * h, 1, (s, d) => { d[0] = d[1] = d[2] = 0; d[3] = s[0]; }); break;
            case 0x3420: Blocks(src, px, w, h, 8, Bc1); break;
            case 0x3430: Blocks(src, px, w, h, 16, Bc2); break;
            case 0x3431: Blocks(src, px, w, h, 16, Bc3); break;
            case 0x6120: Blocks(src, px, w, h, 8, Bc4); break;
            case 0x6230: Blocks(src, px, w, h, 16, Bc5); break;
            case 0x6432: Blocks(src, px, w, h, 16, Bc7); break;
            default: throw new NotSupportedException($"texture format 0x{format:X4} is not supported");
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private delegate void PixelFn(ReadOnlySpan<byte> src, Span<byte> dst);
    private delegate void BlockFn(ReadOnlySpan<byte> block, Span<byte> rgba64);

    private static void Uncompressed(ReadOnlySpan<byte> src, byte[] px, int count, int bpp, PixelFn fn)
    {
        if (src.Length < count * bpp)
            throw new InvalidDataException("truncated texture");
        for (var i = 0; i < count; i++)
            fn(src.Slice(i * bpp, bpp), px.AsSpan(i * 4, 4));
    }

    private static void Blocks(ReadOnlySpan<byte> src, byte[] px, int w, int h, int blockSize, BlockFn fn)
    {
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        if (src.Length < bw * bh * blockSize)
            throw new InvalidDataException("truncated texture");
        Span<byte> tmp = stackalloc byte[64];
        for (var by = 0; by < bh; by++)
            for (var bx = 0; bx < bw; bx++)
            {
                tmp.Clear();
                fn(src.Slice((by * bw + bx) * blockSize, blockSize), tmp);
                for (var y = 0; y < 4; y++)
                {
                    var py = by * 4 + y;
                    if (py >= h)
                        break;
                    for (var x = 0; x < 4; x++)
                    {
                        var pxX = bx * 4 + x;
                        if (pxX >= w)
                            break;
                        tmp.Slice((y * 4 + x) * 4, 4).CopyTo(px.AsSpan((py * w + pxX) * 4, 4));
                    }
                }
            }
    }

    // ------------------------------------------------------------------ BC1–BC5

    private static void Color565(int c, Span<int> rgb)
    {
        rgb[0] = (c >> 11 & 31) * 255 / 31;
        rgb[1] = (c >> 5 & 63) * 255 / 63;
        rgb[2] = (c & 31) * 255 / 31;
    }

    private static void ColorBlock(ReadOnlySpan<byte> b, Span<byte> o, bool allowAlpha)
    {
        int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8;
        Span<int> p = stackalloc int[16];
        Color565(c0, p[..3]);
        Color565(c1, p.Slice(4, 3));
        p[3] = p[7] = 255;
        if (c0 > c1 || !allowAlpha)
        {
            for (var k = 0; k < 3; k++)
            {
                p[8 + k] = (2 * p[k] + p[4 + k]) / 3;
                p[12 + k] = (p[k] + 2 * p[4 + k]) / 3;
            }
            p[11] = p[15] = 255;
        }
        else
        {
            for (var k = 0; k < 3; k++)
            {
                p[8 + k] = (p[k] + p[4 + k]) / 2;
                p[12 + k] = 0;
            }
            p[11] = 255;
            p[15] = 0;
        }
        var idx = (uint)(b[4] | b[5] << 8 | b[6] << 16 | b[7] << 24);
        for (var i = 0; i < 16; i++)
        {
            var s = (int)(idx >> (2 * i) & 3) * 4;
            o[i * 4] = (byte)p[s];
            o[i * 4 + 1] = (byte)p[s + 1];
            o[i * 4 + 2] = (byte)p[s + 2];
            o[i * 4 + 3] = (byte)p[s + 3];
        }
    }

    /// <summary>BC3/BC4 alpha-style block: two 8-bit endpoints and 3-bit indices; writes one channel.</summary>
    private static void AlphaBlock(ReadOnlySpan<byte> b, Span<byte> o, int channel)
    {
        int a0 = b[0], a1 = b[1];
        Span<int> a = stackalloc int[8];
        a[0] = a0;
        a[1] = a1;
        if (a0 > a1)
            for (var i = 1; i < 7; i++)
                a[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        else
        {
            for (var i = 1; i < 5; i++)
                a[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            a[6] = 0;
            a[7] = 255;
        }
        ulong bits = 0;
        for (var i = 0; i < 6; i++)
            bits |= (ulong)b[2 + i] << (8 * i);
        for (var i = 0; i < 16; i++)
            o[i * 4 + channel] = (byte)a[(int)(bits >> (3 * i) & 7)];
    }

    private static void Bc1(ReadOnlySpan<byte> b, Span<byte> o) => ColorBlock(b, o, true);

    private static void Bc2(ReadOnlySpan<byte> b, Span<byte> o)
    {
        ColorBlock(b[8..], o, false);
        for (var i = 0; i < 16; i++)
            o[i * 4 + 3] = (byte)((b[i / 2] >> (4 * (i & 1)) & 0xF) * 17);
    }

    private static void Bc3(ReadOnlySpan<byte> b, Span<byte> o)
    {
        ColorBlock(b[8..], o, false);
        AlphaBlock(b, o, 3);
    }

    private static void Bc4(ReadOnlySpan<byte> b, Span<byte> o)
    {
        AlphaBlock(b, o, 0);
        for (var i = 0; i < 16; i++)
        {
            o[i * 4 + 1] = o[i * 4 + 2] = o[i * 4];
            o[i * 4 + 3] = 255;
        }
    }

    private static void Bc5(ReadOnlySpan<byte> b, Span<byte> o)
    {
        AlphaBlock(b, o, 0);
        AlphaBlock(b[8..], o, 1);
        for (var i = 0; i < 16; i++)
            o[i * 4 + 3] = 255;
    }

    // ------------------------------------------------------------------ BC7

    private static readonly (int Subsets, int PartitionBits, int RotationBits, int IndexSelectionBits, int ColorBits, int AlphaBits,
        int EndpointPBits, int SharedPBits, int Index0, int Index1)[] Modes =
    {
        (3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
        (2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
        (3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
        (2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        (1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
        (1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
        (1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
        (2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
    };

    private static readonly byte[][] Factors =
    {
        new byte[] { 0, 21, 43, 64 },
        new byte[] { 0, 9, 18, 27, 37, 46, 55, 64 },
        new byte[] { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 },
    };

    private static readonly ushort[] P2 = new ushort[] { 0xcccc, 0x8888, 0xeeee, 0xecc8, 0xc880, 0xfeec, 0xfec8, 0xec80, 0xc800, 0xffec, 0xfe80, 0xe800, 0xffe8, 0xff00, 0xfff0, 0xf000, 0xf710, 0x008e, 0x7100, 0x08ce, 0x008c, 0x7310, 0x3100, 0x8cce, 0x088c, 0x3110, 0x6666, 0x366c, 0x17e8, 0x0ff0, 0x718e, 0x399c, 0xaaaa, 0xf0f0, 0x5a5a, 0x33cc, 0x3c3c, 0x55aa, 0x9696, 0xa55a, 0x73ce, 0x13c8, 0x324c, 0x3bdc, 0x6996, 0xc33c, 0x9966, 0x0660, 0x0272, 0x04e4, 0x4e40, 0x2720, 0xc936, 0x936c, 0x39c6, 0x639c, 0x9336, 0x9cc6, 0x817e, 0xe718, 0xccf0, 0x0fcc, 0x7744, 0xee22, };
    private static readonly byte[] A2 = new byte[] { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,  2,  8,  2,  2,  8,  8, 15, 2,  8,  2,  2,  8,  8,  2,  2, 15, 15,  6,  8,  2,  8, 15, 15, 2,  8,  2,  2,  2, 15, 15,  6, 6,  2,  6,  8, 15, 15,  2,  2, 15, 15, 15, 15, 15,  2,  2, 15, };
    private static readonly uint[] P3 = new uint[] { 0xaa685050, 0x6a5a5040, 0x5a5a4200, 0x5450a0a8, 0xa5a50000, 0xa0a05050, 0x5555a0a0, 0x5a5a5050, 0xaa550000, 0xaa555500, 0xaaaa5500, 0x90909090, 0x94949494, 0xa4a4a4a4, 0xa9a59450, 0x2a0a4250, 0xa5945040, 0x0a425054, 0xa5a5a500, 0x55a0a0a0, 0xa8a85454, 0x6a6a4040, 0xa4a45000, 0x1a1a0500, 0x0050a4a4, 0xaaa59090, 0x14696914, 0x69691400, 0xa08585a0, 0xaa821414, 0x50a4a450, 0x6a5a0200, 0xa9a58000, 0x5090a0a8, 0xa8a09050, 0x24242424, 0x00aa5500, 0x24924924, 0x24499224, 0x50a50a50, 0x500aa550, 0xaaaa4444, 0x66660000, 0xa5a0a5a0, 0x50a050a0, 0x69286928, 0x44aaaa44, 0x66666600, 0xaa444444, 0x54a854a8, 0x95809580, 0x96969600, 0xa85454a8, 0x80959580, 0xaa141414, 0x96960000, 0xaaaa1414, 0xa05050a0, 0xa0a5a5a0, 0x96000000, 0x40804080, 0xa9a8a9a8, 0xaaaaaa44, 0x2a4a5254, };
    private static readonly byte[][] A3 = { new byte[] {3,  3, 15, 15,  8,  3, 15, 15, 8,  8,  6,  6,  6,  5,  3,  3, 3,  3,  8, 15,  3,  3,  6, 10, 5,  8,  8,  6,  8,  5, 15, 15, 8, 15,  3,  5,  6, 10,  8, 15, 15,  3, 15,  5, 15, 15, 15, 15, 3, 15,  5,  5,  5,  8,  5, 10, 5, 10,  8, 13, 15, 12,  3,  3}, new byte[] {15,  8,  8,  3, 15, 15,  3,  8, 15, 15, 15, 15, 15, 15, 15,  8, 15,  8, 15,  3, 15,  8, 15,  8, 3, 15,  6, 10, 15, 15, 10,  8, 15,  3, 15, 10, 10,  8,  9, 10, 6, 15,  8, 15,  3,  6,  6,  8, 15,  3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,  3, 15, 15,  8} };

    private ref struct Bits
    {
        private readonly ReadOnlySpan<byte> data;
        public int Pos;

        public Bits(ReadOnlySpan<byte> data)
        {
            this.data = data;
            Pos = 0;
        }

        public int Peek(int offset, int count)
        {
            var v = 0;
            for (var i = 0; i < count; i++)
            {
                var p = Pos + offset + i;
                if (p < 128 && (data[p >> 3] >> (p & 7) & 1) != 0)
                    v |= 1 << i;
            }
            return v;
        }

        public int Read(int count)
        {
            var v = Peek(0, count);
            Pos += count;
            return v;
        }
    }

    private static int Expand(int v, int bits)
    {
        v = v << (8 - bits) & 0xFF;
        return v | v >> bits;
    }

    /// <summary>One block of 16 bytes into its 4×4 texels, as RGBA.</summary>
    public static void Bc7(ReadOnlySpan<byte> src, Span<byte> o)
    {
        var bit = new Bits(src);
        var mode = 0;
        while (mode < 8 && bit.Read(1) == 0)
            mode++;
        if (mode == 8)
        {
            o.Clear();
            return;
        }
        var mi = Modes[mode];
        var pBits = mi.EndpointPBits != 0 ? mi.EndpointPBits : mi.SharedPBits;
        var partition = bit.Read(mi.PartitionBits);
        var rotation = bit.Read(mi.RotationBits);
        var indexSelection = bit.Read(mi.IndexSelectionBits);

        Span<int> r = stackalloc int[6], g = stackalloc int[6], bl = stackalloc int[6], a = stackalloc int[6];
        for (var i = 0; i < mi.Subsets * 2; i++) r[i] = bit.Read(mi.ColorBits) << pBits;
        for (var i = 0; i < mi.Subsets * 2; i++) g[i] = bit.Read(mi.ColorBits) << pBits;
        for (var i = 0; i < mi.Subsets * 2; i++) bl[i] = bit.Read(mi.ColorBits) << pBits;
        if (mi.AlphaBits != 0)
            for (var i = 0; i < mi.Subsets * 2; i++) a[i] = bit.Read(mi.AlphaBits) << pBits;
        else
            a.Fill(255);
        if (pBits != 0)
            for (var s = 0; s < mi.Subsets; s++)
            {
                var pa = bit.Read(pBits);
                var pb = mi.SharedPBits == 0 ? bit.Read(pBits) : pa;
                r[s * 2] |= pa; r[s * 2 + 1] |= pb;
                g[s * 2] |= pa; g[s * 2 + 1] |= pb;
                bl[s * 2] |= pa; bl[s * 2 + 1] |= pb;
                a[s * 2] = (a[s * 2] | pa) & 0xFF; a[s * 2 + 1] = (a[s * 2 + 1] | pb) & 0xFF;
            }
        var colorBits = mi.ColorBits + pBits;
        for (var i = 0; i < mi.Subsets * 2; i++)
        {
            r[i] = Expand(r[i], colorBits);
            g[i] = Expand(g[i], colorBits);
            bl[i] = Expand(bl[i], colorBits);
        }
        if (mi.AlphaBits != 0)
            for (var i = 0; i < mi.Subsets * 2; i++)
                a[i] = Expand(a[i], mi.AlphaBits + pBits);

        var has1 = mi.Index1 != 0;
        var f0 = Factors[mi.Index0 - 2];
        var f1 = has1 ? Factors[mi.Index1 - 2] : f0;
        int off0 = 0, off1 = mi.Subsets * (16 * mi.Index0 - 1);
        for (var idx = 0; idx < 16; idx++)
        {
            int subset = 0, anchor = 0;
            if (mi.Subsets == 2)
            {
                subset = P2[partition] >> idx & 1;
                anchor = subset != 0 ? A2[partition] : 0;
            }
            else if (mi.Subsets == 3)
            {
                subset = (int)(P3[partition] >> (2 * idx) & 3);
                anchor = subset != 0 ? A3[subset - 1][partition] : 0;
            }
            var isAnchor = idx == anchor ? 1 : 0;
            int n0 = mi.Index0 - isAnchor, n1 = has1 ? mi.Index1 - isAnchor : 0;
            var i0 = bit.Peek(off0, n0);
            var i1 = has1 ? bit.Peek(off1, n1) : i0;
            off0 += n0;
            off1 += n1;
            int fc = indexSelection == 0 ? f0[i0] : f1[i1];
            int fa = indexSelection == 0 ? f1[i1] : f0[i0];
            var e = subset * 2;
            int rr = (r[e] * (64 - fc) + r[e + 1] * fc + 32) >> 6;
            int gg = (g[e] * (64 - fc) + g[e + 1] * fc + 32) >> 6;
            int bb = (bl[e] * (64 - fc) + bl[e + 1] * fc + 32) >> 6;
            int aa = (a[e] * (64 - fa) + a[e + 1] * fa + 32) >> 6;
            switch (rotation)
            {
                case 1: (aa, rr) = (rr, aa); break;
                case 2: (aa, gg) = (gg, aa); break;
                case 3: (aa, bb) = (bb, aa); break;
            }
            o[idx * 4] = (byte)rr;
            o[idx * 4 + 1] = (byte)gg;
            o[idx * 4 + 2] = (byte)bb;
            o[idx * 4 + 3] = (byte)aa;
        }
    }
}
