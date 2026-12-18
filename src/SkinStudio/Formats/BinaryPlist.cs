using System;
using System.Collections.Generic;
using System.Text;

namespace SkinStudio.Formats;

/// <summary>
/// Reads Apple binary property lists ("bplist00"), as Procreate saves its brushes' settings (an NSKeyedArchiver
/// archive). Values come back as null, bool, long, double, string, byte[], <see cref="Uid"/>, List&lt;object?&gt; or
/// Dictionary&lt;string, object?&gt;.
/// </summary>
public static class BinaryPlist
{
    /// <summary>A reference to another object of a keyed archive.</summary>
    public readonly record struct Uid(long Value);

    public static object? Read(byte[] data)
    {
        if (data.Length < 40 || Encoding.ASCII.GetString(data, 0, 8) != "bplist00")
            throw new FormatException("not a binary plist");
        var t = data.Length - 32;
        int offsetSize = data[t + 6], refSize = data[t + 7];
        var count = (long)BigEndian(data, t + 8, 8);
        var top = (long)BigEndian(data, t + 16, 8);
        var tableAt = (long)BigEndian(data, t + 24, 8);
        if (count <= 0 || count > 1_000_000 || tableAt + count * offsetSize > t)
            throw new FormatException("bad plist trailer");
        var offsets = new long[count];
        for (var i = 0; i < count; i++)
            offsets[i] = (long)BigEndian(data, (int)(tableAt + i * offsetSize), offsetSize);
        var reader = new Reader(data, offsets, refSize);
        return reader.Object(top, 0);
    }

    /// <summary>
    /// The root object of an NSKeyedArchiver archive with its references followed (to <paramref name="depth"/>
    /// levels), so its settings read as a plain dictionary.
    /// </summary>
    public static Dictionary<string, object?>? KeyedRoot(byte[] data, int depth = 2)
    {
        if (Read(data) is not Dictionary<string, object?> archive || archive.GetValueOrDefault("$objects") is not List<object?> objects ||
            archive.GetValueOrDefault("$top") is not Dictionary<string, object?> top || top.GetValueOrDefault("root") is not Uid root)
            return null;
        return Resolve(objects, root, depth) as Dictionary<string, object?>;
    }

    private static object? Resolve(List<object?> objects, object? value, int depth)
    {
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
                var outDict = new Dictionary<string, object?>();
                foreach (var (k, v) in dict)
                    outDict[k] = v is Uid ? Resolve(objects, v, depth - 1) : v;
                return outDict;
            }
            case List<object?> list:
            {
                var outList = new List<object?>();
                foreach (var v in list)
                    outList.Add(v is Uid ? Resolve(objects, v, depth - 1) : v);
                return outList;
            }
            default:
                return value;
        }
    }

    private static ulong BigEndian(byte[] d, int at, int size)
    {
        ulong v = 0;
        for (var i = 0; i < size; i++)
            v = (v << 8) | d[at + i];
        return v;
    }

    private sealed class Reader(byte[] data, long[] offsets, int refSize)
    {
        public object? Object(long index, int depth)
        {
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
                    var size = 1 << info;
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
                    var (n, start) = Length(at, info);
                    return data.AsSpan(start, n).ToArray();
                }
                case 0x5:
                {
                    var (n, start) = Length(at, info);
                    return Encoding.ASCII.GetString(data, start, n);
                }
                case 0x6:
                {
                    var (n, start) = Length(at, info);
                    return Encoding.BigEndianUnicode.GetString(data, start, n * 2);
                }
                case 0x8:
                    return new Uid((long)BigEndian(data, at + 1, info + 1));
                case 0xA:
                case 0xC:
                {
                    var (n, start) = Length(at, info);
                    var list = new List<object?>(n);
                    for (var i = 0; i < n; i++)
                        list.Add(Ref(start + i * refSize, depth));
                    return list;
                }
                case 0xD:
                {
                    var (n, start) = Length(at, info);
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
            // A reference to another keyed-archive object stays a Uid; plain references are read in place.
            return Object(index, depth + 1);
        }

        private (int Count, int Start) Length(int at, int info)
        {
            if (info != 0xF)
                return (info, at + 1);
            var intMarker = data[at + 1];
            var size = 1 << (intMarker & 0xF);
            return ((int)BigEndian(data, at + 2, size), at + 2 + size);
        }
    }
}
