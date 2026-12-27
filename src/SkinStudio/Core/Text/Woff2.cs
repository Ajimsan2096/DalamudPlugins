using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SkinStudio.Core;

/// <summary>
/// Undoes a .woff2 (https://www.w3.org/TR/WOFF2/): a font compressed whole, with its outlines written in another way. What comes
/// out has no hints for small screens, that nothing here uses.
/// </summary>
internal static class Woff2
{
    public const uint Signature = 0x774F4632;
    private const int Most = 80 * 1024 * 1024;

    private static readonly string[] Known = ("cmap head hhea hmtx maxp name OS/2 post cvt  fpgm glyf loca prep CFF  VORG EBDT EBLC gasp hdmx kern LTSH PCLT VDMX vhea vmtx BASE GDEF GPOS GSUB EBSC " +
        "JSTF MATH CBDT CBLC COLR CPAL SVG  sbix acnt avar bdat bloc bsln cvar fdsc feat fmtx fvar gvar hsty just lcar mort morx opbd prop trak Zapf Silf Glat Gloc Feat Sill ").Chunk(5).Select(c => new string(c, 0, 4)).ToArray();

    public static byte[] Unpacked(byte[] file)
    {
        var r = new Reader(file);
        if (r.U32() != Signature)
            throw new InvalidDataException("not a .woff2");
        var flavour = r.U32();
        if (flavour == 0x74746366)
            throw new InvalidDataException("a collection of fonts in .woff2 can't be read");
        r.Skip(4);
        int count = r.U16();
        r.Skip(6);
        var packed = checked((int)r.U32());
        r.Skip(24);
        var listed = new List<(string Tag, int Length, bool Changed)>();
        var total = 0L;
        for (var i = 0; i < count; i++)
        {
            var flags = r.U8();
            var tag = (flags & 63) == 63 ? Encoding.Latin1.GetString(r.Take(4)) : Known[flags & 63];
            var version = flags >> 6;
            var length = r.Base128();
            var changed = tag is "glyf" or "loca" ? version != 3 : version != 0;
            if (changed)
                length = r.Base128();
            if ((total += length) > Most)
                throw new InvalidDataException("the font is too big");
            listed.Add((tag, length, changed));
        }
        var all = new byte[total];
        using (var zip = new BrotliStream(new MemoryStream(r.Take(packed).ToArray()), CompressionMode.Decompress))
            zip.ReadExactly(all);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var at = 0;
        byte[]? outlines = null, widths = null;
        foreach (var (tag, length, changed) in listed)
        {
            var data = all.AsSpan(at, length).ToArray();
            at += length;
            if (!changed)
                tables[tag] = data;
            else if (tag == "glyf")
                outlines = data;
            else if (tag == "hmtx")
                widths = data;
            else if (tag != "loca")
                throw new InvalidDataException("the font has a table written in an unknown way");
        }
        short[]? left = null;
        if (outlines != null)
        {
            (tables["glyf"], tables["loca"], left) = Outlines(outlines);
            BinaryPrimitives.WriteInt16BigEndian(tables["head"].AsSpan(50), 1);
        }
        if (widths != null)
            tables["hmtx"] = Widths(widths, BinaryPrimitives.ReadUInt16BigEndian(tables["hhea"].AsSpan(34)), left ?? throw new InvalidDataException("the font has no outlines"));
        return File(flavour, tables);
    }

    private static byte[] File(uint flavour, SortedDictionary<string, byte[]> tables)
    {
        var w = new Writer();
        w.U32(flavour);
        w.U16(tables.Count);
        w.U16(0);
        w.U32(0);
        var at = 12 + tables.Count * 16;
        foreach (var (tag, data) in tables)
        {
            w.Bytes(Encoding.Latin1.GetBytes(tag));
            w.U32(0);
            w.U32((uint)at);
            w.U32((uint)data.Length);
            at += (data.Length + 3) & ~3;
        }
        foreach (var data in tables.Values)
        {
            w.Bytes(data);
            w.Align();
        }
        return w.Made;
    }

    /// <summary>The outlines and where each one is, as in any font, and the leftmost point of each glyph.</summary>
    private static (byte[] Glyf, byte[] Loca, short[] Left) Outlines(byte[] data)
    {
        var r = new Reader(data);
        r.Skip(2);
        var overlaps = (r.U16() & 1) != 0;
        int glyphs = r.U16();
        r.Skip(2);
        var sizes = new int[7];
        for (var i = 0; i < 7; i++)
            sizes[i] = checked((int)r.U32());
        var streams = sizes.Select(s => new Reader(r.Take(s).ToArray())).ToArray();
        var (contours, points, flags, places, composite, boxes) = (streams[0], streams[1], streams[2], streams[3], streams[4], streams[5]);
        var boxed = boxes.Take((glyphs + 31) / 32 * 4).ToArray();
        var overlapped = overlaps ? r.Take((glyphs + 7) / 8).ToArray() : null;

        var glyf = new Writer();
        var loca = new Writer();
        var left = new short[glyphs];
        var ends = new List<int>();
        var made = new List<(int X, int Y, bool On)>();
        Span<int> box = stackalloc int[4];
        for (var g = 0; g < glyphs; g++)
        {
            loca.U32((uint)glyf.Length);
            var own = (boxed[g >> 3] & 0x80 >> (g & 7)) != 0;
            int parts = contours.I16();
            if (parts == 0)
            {
                if (own)
                    throw new InvalidDataException("an empty glyph has a size");
                continue;
            }
            box.Clear();
            if (own)
                for (var i = 0; i < 4; i++)
                    box[i] = boxes.I16();
            if (parts < 0)
            {
                if (!own)
                    throw new InvalidDataException("a glyph made of others has no size");
                glyf.U16(-1);
                foreach (var b in box)
                    glyf.U16(b);
                bool more, hints = false;
                do
                {
                    int f = composite.U16();
                    more = (f & 0x20) != 0;
                    hints |= (f & 0x100) != 0;
                    glyf.U16(f & ~0x100);
                    glyf.Bytes(composite.Take(2 + ((f & 1) != 0 ? 4 : 2) + ((f & 8) != 0 ? 2 : (f & 0x40) != 0 ? 4 : (f & 0x80) != 0 ? 8 : 0)));
                }
                while (more);
                if (hints)
                    places.U255();
            }
            else
            {
                ends.Clear();
                made.Clear();
                var count = 0;
                for (var c = 0; c < parts; c++)
                {
                    count += points.U255();
                    ends.Add(count - 1);
                }
                if (count > ushort.MaxValue)
                    throw new InvalidDataException("a glyph has too many points");
                int x = 0, y = 0;
                for (var i = 0; i < count; i++)
                {
                    var flag = flags.U8();
                    var (dx, dy) = Step(flag & 127, places);
                    made.Add((x += dx, y += dy, flag < 128));
                }
                places.U255();
                if (!own && count > 0)
                    (box[0], box[1], box[2], box[3]) = (made.Min(p => p.X), made.Min(p => p.Y), made.Max(p => p.X), made.Max(p => p.Y));
                glyf.U16(parts);
                foreach (var b in box)
                    glyf.U16(b);
                foreach (var e in ends)
                    glyf.U16(e);
                glyf.U16(0);
                for (var i = 0; i < count; i++)
                    glyf.U8((made[i].On ? 1 : 0) | (i == 0 && overlapped != null && (overlapped[g >> 3] & 0x80 >> (g & 7)) != 0 ? 0x40 : 0));
                for (int i = 0, last = 0; i < count; last = made[i++].X)
                    glyf.U16(made[i].X - last);
                for (int i = 0, last = 0; i < count; last = made[i++].Y)
                    glyf.U16(made[i].Y - last);
            }
            left[g] = (short)box[0];
            glyf.Align();
        }
        loca.U32((uint)glyf.Length);
        return (glyf.Made, loca.Made, left);
    }

    /// <summary>How far a point is from the one before: from one to four bytes, as its flag says.</summary>
    private static (int X, int Y) Step(int flag, Reader r)
    {
        static int Signed(int flag, int v) => (flag & 1) != 0 ? v : -v;
        int a = r.U8();
        if (flag < 10)
            return (0, Signed(flag, ((flag & 14) << 7) + a));
        if (flag < 20)
            return (Signed(flag, ((flag - 10 & 14) << 7) + a), 0);
        if (flag < 84)
            return (Signed(flag, 1 + (flag - 20 & 0x30) + (a >> 4)), Signed(flag >> 1, 1 + ((flag - 20 & 0x0C) << 2) + (a & 15)));
        int b = r.U8();
        if (flag < 120)
            return (Signed(flag, 1 + ((flag - 84) / 12 << 8) + a), Signed(flag >> 1, 1 + ((flag - 84) % 12 >> 2 << 8) + b));
        int c = r.U8();
        return flag < 124 ? (Signed(flag, (a << 4) + (b >> 4)), Signed(flag >> 1, ((b & 15) << 8) + c)) : (Signed(flag, (a << 8) + b), Signed(flag >> 1, (c << 8) + r.U8()));
    }

    private static byte[] Widths(byte[] data, int full, short[] left)
    {
        var r = new Reader(data);
        var flags = r.U8();
        if (full > left.Length)
            throw new InvalidDataException("the font has more widths than glyphs");
        var advance = new int[full];
        for (var i = 0; i < full; i++)
            advance[i] = r.U16();
        var w = new Writer();
        for (var i = 0; i < left.Length; i++)
        {
            if (i < full)
                w.U16(advance[i]);
            w.U16((flags & (i < full ? 1 : 2)) != 0 ? left[i] : r.I16());
        }
        return w.Made;
    }

    private sealed class Reader(byte[] data)
    {
        private int at;

        public ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || n > data.Length - at)
                throw new InvalidDataException("the font is cut short");
            at += n;
            return data.AsSpan(at - n, n);
        }

        public void Skip(int n) => Take(n);
        public int U8() => Take(1)[0];
        public int U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        public short I16() => BinaryPrimitives.ReadInt16BigEndian(Take(2));
        public uint U32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

        public int Base128()
        {
            var v = 0L;
            for (var i = 0; i < 5; i++)
            {
                var b = U8();
                v = v << 7 | (uint)(b & 127);
                if (b < 128)
                    return v <= Most ? (int)v : throw new InvalidDataException("the font is too big");
            }
            throw new InvalidDataException("the font has an impossible size");
        }

        public int U255() => U8() switch
        {
            253 => U16(),
            254 => U8() + 506,
            255 => U8() + 253,
            var n => n,
        };
    }

    private sealed class Writer
    {
        private readonly MemoryStream to = new();

        public int Length => (int)to.Length;
        public byte[] Made => to.ToArray();

        public void U8(int v) => to.WriteByte((byte)v);

        public void U16(int v)
        {
            U8(v >> 8);
            U8(v);
        }

        public void U32(uint v)
        {
            U16((int)(v >> 16));
            U16((int)v);
        }

        public void Bytes(ReadOnlySpan<byte> v) => to.Write(v);

        public void Align()
        {
            while (to.Length % 4 != 0)
                to.WriteByte(0);
        }
    }
}
