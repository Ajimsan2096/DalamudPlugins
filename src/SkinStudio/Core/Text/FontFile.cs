using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SkinStudio.Core;

/// <param name="Index">Which font of a file that holds several (.ttc).</param>
/// <param name="Variable">It has all the weights in one.</param>
public sealed record FontFace(string Family, int Weight, bool Italic, int Index, bool Variable);

/// <summary>Reads what a font file says of itself without reading its letters: a computer has hundreds.</summary>
public static class FontFile
{
    private const uint Collection = 0x74746366, Woff = 0x774F4646;

    public static bool IsFont(ReadOnlySpan<byte> data) =>
        data.Length > 12 && BinaryPrimitives.ReadUInt32BigEndian(data) is 0x00010000 or 0x4F54544F or 0x74727565 or Collection or Woff or Woff2.Signature;

    /// <summary>The fonts in a file. Empty for one that can't be read.</summary>
    public static IReadOnlyList<FontFace> Faces(Stream file)
    {
        var made = new List<FontFace>();
        try
        {
            var head = Read(file, 0, 12);
            if (U32(head, 0) != Collection)
                return Face(file, 0, 0) is { } one ? new[] { one } : made;
            var count = Math.Min(U32(head, 8), 64);
            var offsets = Read(file, 12, (int)count * 4);
            for (var i = 0; i < count; i++)
                if (Face(file, U32(offsets, i * 4), i) is { } face)
                    made.Add(face);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or OverflowException)
        {
            // Damaged, or not a font: not in the list.
        }
        return made;
    }

    private static FontFace? Face(Stream file, long at, int index)
    {
        var tables = Tables(file, at);
        if (!tables.TryGetValue("name", out var name) || !tables.ContainsKey("cmap") || !tables.ContainsKey("glyf") && !tables.ContainsKey("CFF "))
            return null;
        int weight = 400;
        var italic = false;
        if (tables.TryGetValue("OS/2", out var os2) && os2.Length >= 64)
        {
            var d = Read(file, os2.Offset, 64);
            weight = Math.Clamp((int)U16(d, 4), 1, 1000);
            italic = (U16(d, 62) & 0x201) != 0;
        }
        var family = Family(Read(file, name.Offset, (int)Math.Min(name.Length, 1 << 20)));
        return family.Length == 0 ? null : new FontFace(family, weight, italic, index, HasWeights(file, tables));
    }

    private static bool HasWeights(Stream file, Dictionary<string, (long Offset, long Length)> tables)
    {
        if (!tables.TryGetValue("fvar", out var t) || t.Length < 16)
            return false;
        var d = Read(file, t.Offset, (int)Math.Min(t.Length, 4096));
        int at = U16(d, 4), size = U16(d, 10);
        return Enumerable.Range(0, U16(d, 8)).Any(i => at + i * size + 4 <= d.Length && U32(d, at + i * size) == 0x77676874);
    }

    private static string Family(byte[] d)
    {
        var count = U16(d, 2);
        var strings = U16(d, 4);
        var best = string.Empty;
        var bestScore = 0;
        for (var i = 0; i < count && 6 + i * 12 + 12 <= d.Length; i++)
        {
            var r = 6 + i * 12;
            int platform = U16(d, r), language = U16(d, r + 4), id = U16(d, r + 6), length = U16(d, r + 8), offset = strings + U16(d, r + 10);
            // 16 is the family with all its weights; 1 splits those that aren't regular or bold.
            if (id is not (1 or 16) || offset + length > d.Length)
                continue;
            var score = (id == 16 ? 10 : 0) + (platform == 3 && language == 0x409 ? 5 : platform is 0 or 3 ? 3 : 1);
            if (score <= bestScore)
                continue;
            var text = (platform is 0 or 3 ? Encoding.BigEndianUnicode : Encoding.Latin1).GetString(d, offset, length).Trim('\0', ' ');
            if (text.Length is 0 or > 200)
                continue;
            (best, bestScore) = (text, score);
        }
        return best;
    }

    /// <summary>A .woff is a font with each of its tables compressed, and a .woff2 with all of them together: this undoes both.</summary>
    public static byte[] Unpacked(byte[] d)
    {
        if (d.Length > 48 && U32(d, 0) == Woff2.Signature)
            return Woff2.Unpacked(d);
        if (d.Length < 44 || U32(d, 0) != Woff)
            return d;
        var tables = new List<(byte[] Tag, byte[] Data)>();
        var total = 0L;
        for (int i = 0, n = U16(d, 12); i < n; i++)
        {
            var r = 44 + i * 20;
            int at = checked((int)U32(d, r + 4)), packed = checked((int)U32(d, r + 8)), full = checked((int)U32(d, r + 12));
            if ((total += full) > 80 * 1024 * 1024)
                throw new InvalidDataException("the font is too big");
            var table = new byte[full];
            if (packed >= full)
                Array.Copy(d, at, table, 0, full);
            else
            {
                using var from = new ZLibStream(new MemoryStream(d, at, packed), CompressionMode.Decompress);
                from.ReadExactly(table);
            }
            tables.Add((d.AsSpan(r, 4).ToArray(), table));
        }
        var made = new byte[12 + tables.Count * 16 + tables.Sum(t => (t.Data.Length + 3) & ~3)];
        d.AsSpan(4, 4).CopyTo(made);
        BinaryPrimitives.WriteUInt16BigEndian(made.AsSpan(4), (ushort)tables.Count);
        var pen = 12 + tables.Count * 16;
        for (var i = 0; i < tables.Count; i++)
        {
            var r = 12 + i * 16;
            tables[i].Tag.CopyTo(made, r);
            BinaryPrimitives.WriteUInt32BigEndian(made.AsSpan(r + 8), (uint)pen);
            BinaryPrimitives.WriteUInt32BigEndian(made.AsSpan(r + 12), (uint)tables[i].Data.Length);
            tables[i].Data.CopyTo(made, pen);
            pen += (tables[i].Data.Length + 3) & ~3;
        }
        return made;
    }

    private static Dictionary<string, (long Offset, long Length)> Tables(Stream file, long at)
    {
        var made = new Dictionary<string, (long, long)>();
        var head = Read(file, at, 12);
        if (U32(head, 0) is not (0x00010000 or 0x4F54544F or 0x74727565))
            return made;
        var count = Math.Min(U16(head, 4), (ushort)128);
        var d = Read(file, at + 12, count * 16);
        for (var i = 0; i < count; i++)
        {
            long offset = U32(d, i * 16 + 8), length = U32(d, i * 16 + 12);
            if (offset + length <= file.Length)
                made.TryAdd(Encoding.ASCII.GetString(d, i * 16, 4), (offset, length));
        }
        return made;
    }

    private static byte[] Read(Stream file, long at, int length)
    {
        file.Position = at;
        var made = new byte[length];
        file.ReadExactly(made);
        return made;
    }

    private static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at));

    private static ushort U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at));
}
