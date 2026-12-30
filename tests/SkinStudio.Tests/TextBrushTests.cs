using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Text brushes: reading a TrueType font and drawing text with it as a tattoo or a scar.</summary>
internal static class TextBrushTests
{
    public static void Run()
    {
        var data = TinyFont();
        var font = TtfFont.Load(data);
        Check(font != null, "a TrueType font is read");
        Check("Tiny Test" == font!.FullName, "its name comes from the name table");
        Check(1000 == font.UnitsPerEm, "units per em");
        Check(1 == font.GlyphOf('O'), "the character map finds O");
        Check(2 == font.GlyphOf('I'), "and I");
        Check(3 == font.GlyphOf('Ó'), "and the accented letter");
        Check(0 == font.GlyphOf('Z'), "a missing letter is the empty glyph");
        Check(600 == font.Advance(1), "advance widths");
        Check(2 == font.Outline(1).Count, "O has two contours (outside and hole)");
        Check(3 == font.Outline(3).Count, "the composite glyph is put together from its parts");
        Check(font.Outline(3).SelectMany(c => c).Max(p => p.Y) > 800, "the composite's second part is moved up");

        var r = TextBrush.Render(font, new TextBrushOptions("O", TextLook.Tattoo))!.Value;
        Check(r.W > 0 && r.H > 0 && Math.Max(r.W, r.H) <= BrushStamp.MaxSide, "a picture is drawn");
        Check(0 == (int)r.Alpha[r.H / 2 * r.W + r.W / 2], "the hole of the O stays empty (non-zero winding)");
        var ring = r.Alpha[r.H / 2 * r.W + r.W / 8];
        Check(ring > 200, $"the O's ring is solid ({ring})");

        var scar = TextBrush.Render(font, new TextBrushOptions("O", TextLook.RaisedScar))!.Value;
        Check(scar.Alpha.Count(a => a > 8) > r.Alpha.Count(a => a > 8) * 1.2, "a raised scar has a soft rim around the letters");
        var outline = TextBrush.Render(font, new TextBrushOptions("O", TextLook.OutlineScar))!.Value;
        Check(outline.Alpha.Count(a => a > 128) < r.Alpha.Count(a => a > 128), "the outline scar keeps only the edges");

        var two = TextBrush.Render(font, new TextBrushOptions("OI\nIO", TextLook.HealedScar, HandCut: true, Arc: 0.4f))!.Value;
        Check(two.W > 0 && two.H > 0, "several lines, hand cut, bent along an arc");

        var tip = TextBrush.Make(font, new TextBrushOptions("IOI", TextLook.FreshScar));
        Check(tip != null && tip.Hash.Length > 0 && tip.Name == "IOI", "the brush is named after the text");
        Check(Near(3f, tip!.Spacing, 1e-6f), "one stamp per click");
        Check(TextBrush.Make(font, new TextBrushOptions("  \n ")) == null, "blank text makes no brush");
        Check(TextBrush.Make(font, new TextBrushOptions("ZZ")) == null, "letters the font lacks make no brush");
        Check(TtfFont.Load(new byte[] { 1, 2, 3 }) == null && TtfFont.Load(Encoding.ASCII.GetBytes("OTTO........")) == null,
             "a broken file or a CFF font is refused");
    }

    // ---- a tiny TrueType font: glyph 0 empty, 1 'O' (square ring), 2 'I' (bar), 3 'Ó' (composite O + I moved up)

    private static byte[] TinyFont()
    {
        var glyphs = new List<byte[]>
        {
            Array.Empty<byte>(),
            Simple(new[] { new[] { (50, 0), (550, 0), (550, 700), (50, 700) }, new[] { (150, 100), (150, 600), (450, 600), (450, 100) } }),
            Simple(new[] { new[] { (100, 0), (200, 0), (200, 700), (100, 700) } }),
            Composite(),
        };
        var glyf = new MemoryStream();
        var loca = new List<int>();
        foreach (var g in glyphs)
        {
            loca.Add((int)glyf.Length);
            glyf.Write(g);
            while (glyf.Length % 4 != 0)
                glyf.WriteByte(0);
        }
        loca.Add((int)glyf.Length);
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = Head(),
            ["hhea"] = Be(w => { w.U32(0x00010000); w.I16(800); w.I16(-200); w.I16(0); w.U16(600); for (var i = 0; i < 11; i++) w.I16(0); w.U16(4); }),
            ["maxp"] = Be(w => { w.U32(0x00005000); w.U16(4); }),
            ["hmtx"] = Be(w => { foreach (var a in new[] { 500, 600, 300, 600 }) { w.U16(a); w.I16(0); } }),
            ["loca"] = Be(w => { foreach (var o in loca) w.U32((uint)o); }),
            ["glyf"] = glyf.ToArray(),
            ["cmap"] = Cmap(),
            ["name"] = Name(),
        };
        var file = new BeWriter();
        file.U32(0x00010000);
        file.U16(tables.Count);
        file.U16(0);
        file.U16(0);
        file.U16(0);
        var offset = 12 + tables.Count * 16;
        var body = new MemoryStream();
        foreach (var (tag, t) in tables)
        {
            file.Bytes(Encoding.ASCII.GetBytes(tag));
            file.U32(0);
            file.U32((uint)(offset + body.Length));
            file.U32((uint)t.Length);
            body.Write(t);
            while (body.Length % 4 != 0)
                body.WriteByte(0);
        }
        file.Bytes(body.ToArray());
        return file.ToArray();
    }

    private static byte[] Head() => Be(w =>
    {
        w.U32(0x00010000);
        w.U32(0);
        w.U32(0);
        w.U32(0x5F0F3CF5);
        w.U16(0);
        w.U16(1000);
        for (var i = 0; i < 16; i++)
            w.U8(0);
        for (var i = 0; i < 4; i++)
            w.I16(0);
        w.U16(0);
        w.U16(8);
        w.I16(2);
        w.I16(1); // long loca
        w.I16(0);
    });

    private static byte[] Simple((int X, int Y)[][] contours) => Be(w =>
    {
        var pts = contours.SelectMany(c => c).ToArray();
        w.I16((short)contours.Length);
        w.I16((short)pts.Min(p => p.X));
        w.I16((short)pts.Min(p => p.Y));
        w.I16((short)pts.Max(p => p.X));
        w.I16((short)pts.Max(p => p.Y));
        var end = -1;
        foreach (var c in contours)
            w.U16(end += c.Length);
        w.U16(0);
        foreach (var _ in pts)
            w.U8(1); // on curve, 16-bit x and y
        var x = 0;
        foreach (var p in pts)
        {
            w.I16((short)(p.X - x));
            x = p.X;
        }
        var y = 0;
        foreach (var p in pts)
        {
            w.I16((short)(p.Y - y));
            y = p.Y;
        }
    });

    private static byte[] Composite() => Be(w =>
    {
        w.I16(-1);
        w.I16(0);
        w.I16(0);
        w.I16(600);
        w.I16(1000);
        w.U16(0x0001 | 0x0002 | 0x0020); // words, xy values, more components
        w.U16(1);
        w.I16(0);
        w.I16(0);
        w.U16(0x0001 | 0x0002);
        w.U16(2);
        w.I16(150);
        w.I16(800);
    });

    private static byte[] Cmap() => Be(w =>
    {
        // Format 4: 'I' (0x49), 'O' (0x4F), 'Ó' (0xD3), and the closing 0xFFFF segment.
        var segs = new (int Start, int End, int Glyph)[] { (0x49, 0x49, 2), (0x4F, 0x4F, 1), (0xD3, 0xD3, 3), (0xFFFF, 0xFFFF, 0) };
        w.U16(0);
        w.U16(1);
        w.U16(3);
        w.U16(1);
        w.U32(12);
        w.U16(4);
        w.U16(16 + segs.Length * 8);
        w.U16(0);
        w.U16(segs.Length * 2);
        w.U16(4);
        w.U16(1);
        w.U16(segs.Length * 2 - 4);
        foreach (var s in segs)
            w.U16(s.End);
        w.U16(0);
        foreach (var s in segs)
            w.U16(s.Start);
        foreach (var s in segs)
            w.U16(s.Start == 0xFFFF ? 1 : (s.Glyph - s.Start) & 0xFFFF);
        foreach (var _ in segs)
            w.U16(0);
    });

    private static byte[] Name() => Be(w =>
    {
        var family = Encoding.BigEndianUnicode.GetBytes("Tiny Test");
        var style = Encoding.BigEndianUnicode.GetBytes("Regular");
        w.U16(0);
        w.U16(2);
        w.U16(6 + 2 * 12);
        foreach (var (id, len, off) in new[] { (1, family.Length, 0), (2, style.Length, family.Length) })
        {
            w.U16(3);
            w.U16(1);
            w.U16(0x409);
            w.U16(id);
            w.U16(len);
            w.U16(off);
        }
        w.Bytes(family);
        w.Bytes(style);
    });

    private static byte[] Be(Action<BeWriter> write)
    {
        var w = new BeWriter();
        write(w);
        return w.ToArray();
    }

    private sealed class BeWriter
    {
        private readonly MemoryStream s = new();
        public void U8(int v) => s.WriteByte((byte)v);
        public void U16(int v)
        {
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)v);
        }
        public void I16(int v) => U16(v & 0xFFFF);
        public void U32(uint v)
        {
            U16((int)(v >> 16));
            U16((int)(v & 0xFFFF));
        }
        public void Bytes(byte[] b) => s.Write(b);
        public byte[] ToArray() => s.ToArray();
    }
}
