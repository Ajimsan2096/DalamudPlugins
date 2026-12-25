using System;
using System.Collections.Generic;
using System.Text;

namespace SkinStudio.Formats;

public static class BinaryPlist
{
    public readonly record struct Uid(long Value);

    /// <summary>
    /// Its objects can point to each other, so a small file can describe an endless one: each value and each byte read
    /// counts, and past this it is not a brush.
    /// </summary>
    private const long MaxWork = 16_000_000;

    private sealed class Work
    {
        private long left = MaxWork;

        public void Spend(long n)
        {
            if (n < 0 || (left -= n) < 0)
                throw new FormatException("the plist is too big");
        }
    }

    public static object? Read(byte[] data)
    {
        if (data.Length < 40 || Encoding.ASCII.GetString(data, 0, 8) != "bplist00")
            throw new FormatException("not a binary plist");
        var t = data.Length - 32;
        int offsetSize = data[t + 6], refSize = data[t + 7];
        var count = (long)BigEndian(data, t + 8, 8);
        var top = (long)BigEndian(data, t + 16, 8);
        var tableAt = (long)BigEndian(data, t + 24, 8);
        if (offsetSize is < 1 or > 8 || refSize is < 1 or > 8 || count is <= 0 or > 1_000_000 || tableAt < 8 || tableAt > t - count * offsetSize)
            throw new FormatException("bad plist trailer");
        var offsets = new long[count];
        for (var i = 0; i < count; i++)
        {
            offsets[i] = (long)BigEndian(data, (int)(tableAt + i * offsetSize), offsetSize);
            if (offsets[i] < 8 || offsets[i] >= t)
                throw new FormatException("bad plist offset");
        }
        var reader = new Reader(data, offsets, refSize);
        return reader.Object(top, 0);
    }

    public static Dictionary<string, object?>? KeyedRoot(byte[] data, int depth = 2)
    {
        if (Read(data) is not Dictionary<string, object?> archive || archive.GetValueOrDefault("$objects") is not List<object?> objects ||
            archive.GetValueOrDefault("$top") is not Dictionary<string, object?> top || top.GetValueOrDefault("root") is not Uid root)
            return null;
        return Resolve(objects, root, depth, new Work()) as Dictionary<string, object?>;
    }

    private static object? Resolve(List<object?> objects, object? value, int depth, Work work)
    {
        work.Spend(1);
        if (value is Uid uid)
            value = uid.Value >= 0 && uid.Value < objects.Count ? objects[(int)uid.Value] : null;
        if (value is string s && s == "$null")
            return null;
        if (depth <= 0)
            return value;
        switch (value)
        {
            case Dictionary<string, object?> dict:
            {
                work.Spend(dict.Count);
                var outDict = new Dictionary<string, object?>();
                foreach (var (k, v) in dict)
                    outDict[k] = v is Uid ? Resolve(objects, v, depth - 1, work) : v;
                return outDict;
            }
            case List<object?> list:
            {
                work.Spend(list.Count);
                var outList = new List<object?>();
                foreach (var v in list)
                    outList.Add(v is Uid ? Resolve(objects, v, depth - 1, work) : v);
                return outList;
            }
            default:
                return value;
        }
    }

    private static ulong BigEndian(byte[] d, int at, int size)
    {
        if (at < 0 || size > d.Length - at)
            throw new FormatException("the plist is cut short");
        ulong v = 0;
        for (var i = 0; i < size; i++)
            v = (v << 8) | d[at + i];
        return v;
    }

    private sealed class Reader(byte[] data, long[] offsets, int refSize)
    {
        private readonly Work work = new();

        public object? Object(long index, int depth)
        {
            work.Spend(1);
            if (index < 0 || index >= offsets.Length || depth > 64)
                return null;
            var at = (int)offsets[index];
            var marker = data[at];
            int kind = marker >> 4, info = marker & 0xF;
            switch (kind)
            {
                case 0x0:
                    return info switch { 8 => false, 9 => true, _ => null };
                case 0x1:
                {
                    var size = 1 << Math.Min(info, 5);
                    var v = BigEndian(data, at + 1, size);
                    return size == 8 ? (long)v : size == 4 ? (long)(int)(uint)v : (long)v;
                }
                case 0x2:
                    return info == 2 ? BitConverter.Int32BitsToSingle((int)(uint)BigEndian(data, at + 1, 4))
                                     : BitConverter.Int64BitsToDouble((long)BigEndian(data, at + 1, 8));
                case 0x3:
                    return BitConverter.Int64BitsToDouble((long)BigEndian(data, at + 1, 8));
                case 0x4:
                {
                    var (n, start) = Length(at, info, 1);
                    return data.AsSpan(start, n).ToArray();
                }
                case 0x5:
                {
                    var (n, start) = Length(at, info, 1);
                    return Encoding.ASCII.GetString(data, start, n);
                }
                case 0x6:
                {
                    var (n, start) = Length(at, info, 2);
                    return Encoding.BigEndianUnicode.GetString(data, start, n * 2);
                }
                case 0x8:
                    return new Uid((long)BigEndian(data, at + 1, info + 1));
                case 0xA:
                case 0xC:
                {
                    var (n, start) = Length(at, info, refSize);
                    var list = new List<object?>(n);
                    for (var i = 0; i < n; i++)
                        list.Add(Ref(start + i * refSize, depth));
                    return list;
                }
                case 0xD:
                {
                    var (n, start) = Length(at, info, 2 * refSize);
                    var dict = new Dictionary<string, object?>(n);
                    for (var i = 0; i < n; i++)
                    {
                        var key = Ref(start + i * refSize, depth)?.ToString() ?? string.Empty;
                        dict[key] = Ref(start + (n + i) * refSize, depth);
                    }
                    return dict;
                }
                default:
                    return null;
            }
        }

        private object? Ref(int at, int depth)
        {
            var index = (long)BigEndian(data, at, refSize);
            return Object(index, depth + 1);
        }

        /// <summary>How many items of <paramref name="unit"/> bytes there are and where they start, once it is sure that they fit in the file.</summary>
        private (int Count, int Start) Length(int at, int info, int unit)
        {
            long count = info;
            var start = at + 1;
            if (info == 0xF)
            {
                var size = 1 << Math.Min((int)BigEndian(data, at + 1, 1) & 0xF, 5);
                count = (long)BigEndian(data, at + 2, size);
                start = at + 2 + size;
            }
            if (count < 0 || count > (data.Length - start) / unit)
                throw new FormatException("the plist is cut short");
            work.Spend(count * unit);
            return ((int)count, start);
        }
    }
}
