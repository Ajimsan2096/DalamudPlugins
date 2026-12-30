using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SkinStudio.Tests;

/// <summary>A real TrueType font made here: every character is a box of 500×700 units of 1000, that takes 600.</summary>
internal static class TestFont
{
    public static byte[] Make(string family, string characters, int weight = 400, bool italic = false)
    {
        var codes = characters.EnumerateRunes().Select(r => r.Value).Append(' ').Distinct().Order().ToList();
        var count = codes.Count + 1;
        byte[] Write(Action<BinaryWriter> write)
        {
            var m = new MemoryStream();
            using (var w = new BinaryWriter(m))
                write(w);
            return m.ToArray();
        }
        static void U16(BinaryWriter w, params int[] v)
        {
            foreach (var x in v)
            {
                w.Write((byte)(x >> 8));
                w.Write((byte)x);
            }
        }
        static void U32(BinaryWriter w, params long[] v)
        {
            foreach (var x in v)
                U16(w, (int)(x >> 16) & 0xFFFF, (int)x & 0xFFFF);
        }
        var box = Write(w =>
        {
            U16(w, 1, 50, 0, 550, 700, 3, 0);
            w.Write(new byte[] { 1, 1, 1, 1 });
            U16(w, 50, 0, 500, 0, 0, 700, 0, -700);
            w.Write((byte)0);
            w.Write((byte)0);
        });
        var space = codes.IndexOf(' ') + 1;
        var glyf = Write(w =>
        {
            for (var i = 0; i < count; i++)
                if (i != space)
                    w.Write(box);
        });
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = Write(w =>
            {
                U32(w, 0x10000, 0x10000, 0, 0x5F0F3CF5);
                U16(w, 3, 1000);
                U32(w, 0, 0, 0, 0);
                U16(w, 50, 0, 550, 700, (weight >= 700 ? 1 : 0) | (italic ? 2 : 0), 8, 2, 1, 0);
            }),
            ["hhea"] = Write(w =>
            {
                U32(w, 0x10000);
                U16(w, 800, -200, 0, 600, 50, 50, 550, 1, 0, 0, 0, 0, 0, 0, 0, count);
            }),
            ["maxp"] = Write(w =>
            {
                U32(w, 0x10000);
                U16(w, count, 4, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0);
            }),
            ["hmtx"] = Write(w =>
            {
                for (var i = 0; i < count; i++)
                    U16(w, 600, 50);
            }),
            ["loca"] = Write(w =>
            {
                var at = 0;
                for (var i = 0; i <= count; i++)
                {
                    U32(w, at);
                    if (i < count && i != space)
                        at += box.Length;
                }
            }),
            ["glyf"] = glyf,
            ["cmap"] = Write(w =>
            {
                U16(w, 0, 1, 3, 10);
                U32(w, 12);
                U16(w, 12, 0);
                U32(w, 16 + 12 * codes.Count, 0, codes.Count);
                for (var i = 0; i < codes.Count; i++)
                    U32(w, codes[i], codes[i], i + 1);
            }),
            ["name"] = Write(w =>
            {
                var text = Encoding.BigEndianUnicode.GetBytes(family);
                U16(w, 0, 1, 18, 3, 1, 0x409, 1, text.Length, 0);
                w.Write(text);
            }),
            ["OS/2"] = Write(w =>
            {
                U16(w, 4, 600, weight, 5, 0);
                U16(w, new int[11]);
                w.Write(new byte[10 + 16 + 4]);
                U16(w, italic ? 1 : 0x40, 32, 0xFFFF, 800, -200, 0, 800, 200);
                U32(w, 1, 0);
                U16(w, 500, 700, 0, 32, 1);
            }),
        };
        return Write(w =>
        {
            U32(w, 0x10000);
            U16(w, tables.Count, 128, 3, tables.Count * 16 - 128);
            var at = 12 + tables.Count * 16;
            foreach (var (tag, data) in tables)
            {
                w.Write(Encoding.ASCII.GetBytes(tag));
                U32(w, 0, at, data.Length);
                at += (data.Length + 3) & ~3;
            }
            foreach (var data in tables.Values)
            {
                w.Write(data);
                w.Write(new byte[((data.Length + 3) & ~3) - data.Length]);
            }
        });
    }
}
