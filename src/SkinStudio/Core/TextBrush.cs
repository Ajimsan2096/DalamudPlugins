using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SkinStudio.Core;

/// <summary>How a text brush looks: inked like a tattoo, or as one of the kinds of scar.</summary>
public enum TextLook
{
    /// <summary>The letters as they are, solid (a tattoo, a lettering).</summary>
    Tattoo,
    /// <summary>The letters with a soft swollen rim around them: a raised scar.</summary>
    RaisedScar,
    /// <summary>Softer and uneven, as an old scar that has faded.</summary>
    HealedScar,
    /// <summary>Thicker with a strong rim: a recent scar.</summary>
    FreshScar,
    /// <summary>Only the edges of the letters, as a thin raised line (carved outlines; best with bold fonts).</summary>
    OutlineScar,
}

/// <summary>What to write and how: the text (several lines with line breaks) and its look.</summary>
/// <param name="Tracking">Space added between letters, as a share of the letter size (-0.2–1).</param>
/// <param name="LineSpacing">Distance between lines, times the font's own (0.6–2).</param>
/// <param name="Weight">Thinner (-1) or thicker (1) strokes than the font draws them.</param>
/// <param name="HandCut">Each letter a little turned, raised or shrunk, as if cut by hand.</param>
/// <param name="Arc">The text bent along an arc: 0 straight, 1 a half circle (negative: bent down).</param>
public sealed record TextBrushOptions(string Text, TextLook Look = TextLook.Tattoo, float Tracking = 0f, float LineSpacing = 1f,
                                      float Weight = 0f, bool HandCut = false, float Arc = 0f, int Seed = 1);

/// <summary>
/// A TrueType font read from its file (.ttf, .ttc, .otf with TrueType outlines), enough to draw text with it: the
/// character map, the glyph outlines (simple and composite), the advances and the line metrics. Fonts with
/// PostScript (CFF) outlines are not read (<see cref="Load"/> gives null).
/// </summary>
public sealed class TtfFont
{
    private readonly byte[] d;
    private readonly int glyf, loca, hmtx, cmapSub;
    private readonly int cmapFormat;
    private readonly bool longLoca, symbol;
    private readonly int numGlyphs, numHMetrics;

    public string Family { get; private set; } = string.Empty;
    public string Style { get; private set; } = string.Empty;
    public string FullName => Style.Length == 0 || Style.Equals("Regular", StringComparison.OrdinalIgnoreCase) ? Family : $"{Family} {Style}";
    public int UnitsPerEm { get; }
    public int Ascender { get; }
    public int Descender { get; }
    public int LineGap { get; }

    private TtfFont(byte[] data, int start)
    {
        d = data;
        var tables = new Dictionary<string, int>();
        int n = U16(start + 4);
        for (var i = 0; i < n; i++)
        {
            var rec = start + 12 + i * 16;
            tables[Encoding.ASCII.GetString(d, rec, 4)] = (int)U32(rec + 8);
        }
        if (!tables.TryGetValue("glyf", out glyf) || !tables.TryGetValue("loca", out loca) || !tables.TryGetValue("head", out var head) ||
            !tables.TryGetValue("hhea", out var hhea) || !tables.TryGetValue("hmtx", out hmtx) || !tables.TryGetValue("maxp", out var maxp) ||
            !tables.TryGetValue("cmap", out var cmap))
            throw new InvalidDataException("not a TrueType outline font");
        UnitsPerEm = Math.Max(16, (int)U16(head + 18));
        longLoca = I16(head + 50) != 0;
        numGlyphs = U16(maxp + 4);
        Ascender = I16(hhea + 4);
        Descender = I16(hhea + 6);
        LineGap = I16(hhea + 8);
        numHMetrics = Math.Max(1, (int)U16(hhea + 34));
        (cmapSub, cmapFormat, symbol) = PickCmap(cmap);
        if (tables.TryGetValue("name", out var name))
            ReadNames(name);
    }

    /// <summary>The font in a file's bytes (the <paramref name="index"/>-th of a collection); null when unreadable.</summary>
    public static TtfFont? Load(byte[] data, int index = 0)
    {
        try
        {
            if (data.Length < 12)
                return null;
            var start = 0;
            if (Encoding.ASCII.GetString(data, 0, 4) == "ttcf")
            {
                var count = (int)BE32(data, 8);
                if (index < 0 || index >= count)
                    return null;
                start = (int)BE32(data, 12 + index * 4);
            }
            var tag = BE32(data, start);
            if (tag != 0x00010000 && tag != 0x74727565) // 1.0 or 'true'; 'OTTO' is CFF
                return null;
            return new TtfFont(data, start);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>How many fonts a file holds (a .ttc holds several).</summary>
    public static int CountIn(byte[] data) =>
        data.Length >= 12 && Encoding.ASCII.GetString(data, 0, 4) == "ttcf" ? (int)Math.Min(64, BE32(data, 8)) : 1;

    private static uint BE32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    private uint U32(int o) => BE32(d, o);
    private ushort U16(int o) => (ushort)(d[o] << 8 | d[o + 1]);
    private short I16(int o) => (short)(d[o] << 8 | d[o + 1]);

    private (int, int, bool) PickCmap(int cmap)
    {
        int n = U16(cmap + 2);
        int best = -1, bestFormat = 0, bestRank = int.MaxValue;
        var sym = false;
        for (var i = 0; i < n; i++)
        {
            int pid = U16(cmap + 4 + i * 8), eid = U16(cmap + 6 + i * 8);
            var off = cmap + (int)U32(cmap + 8 + i * 8);
            int format = U16(off);
            var rank = (pid, eid, format) switch
            {
                (3, 10, 12) => 0,
                (0, _, 12) => 1,
                (3, 1, 4) => 2,
                (0, _, 4) => 3,
                (3, 0, 4) => 4,
                _ => int.MaxValue,
            };
            if (rank < bestRank)
            {
                bestRank = rank;
                best = off;
                bestFormat = format;
                sym = pid == 3 && eid == 0;
            }
        }
        if (best < 0)
            throw new InvalidDataException("no usable character map");
        return (best, bestFormat, sym);
    }

    private void ReadNames(int name)
    {
        int count = U16(name + 2), strings = name + U16(name + 4);
        string? Get(int id)
        {
            string? found = null;
            var rank = int.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var r = name + 6 + i * 12;
                int pid = U16(r), lang = U16(r + 4), nid = U16(r + 6), len = U16(r + 8), off = U16(r + 10);
                if (nid != id)
                    continue;
                var k = pid == 3 ? (lang == 0x409 ? 0 : 1) : pid == 1 ? 2 : pid == 0 ? 1 : 9;
                if (k >= rank)
                    continue;
                var at = strings + off;
                if (at + len > d.Length)
                    continue;
                found = pid is 3 or 0 ? Encoding.BigEndianUnicode.GetString(d, at, len) : Encoding.Latin1.GetString(d, at, len);
                rank = k;
            }
            return found?.Trim('\0', ' ');
        }
        Family = Get(16) ?? Get(1) ?? string.Empty;
        Style = Get(17) ?? Get(2) ?? string.Empty;
    }

    /// <summary>The glyph drawing a character (0, the missing-glyph box, when the font has none).</summary>
    public int GlyphOf(int c)
    {
        var g = Lookup(c);
        if (g == 0 && symbol && c < 0x100)
            g = Lookup(0xF000 + c);
        return g;
    }

    private int Lookup(int c)
    {
        var t = cmapSub;
        if (cmapFormat == 12)
        {
            var groups = (int)U32(t + 12);
            int lo = 0, hi = groups - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                var g = t + 16 + mid * 12;
                uint s = U32(g), e = U32(g + 4);
                if (c < s)
                    hi = mid - 1;
                else if (c > e)
                    lo = mid + 1;
                else
                    return (int)(U32(g + 8) + (c - s));
            }
            return 0;
        }
        if (c > 0xFFFF)
            return 0;
        var segX2 = U16(t + 6);
        var ends = t + 14;
        var starts = ends + segX2 + 2;
        var deltas = starts + segX2;
        var ranges = deltas + segX2;
        for (var i = 0; i < segX2 / 2; i++)
        {
            if (c > U16(ends + i * 2))
                continue;
            int start = U16(starts + i * 2);
            if (c < start)
                return 0;
            int delta = I16(deltas + i * 2), ro = U16(ranges + i * 2);
            if (ro == 0)
                return (c + delta) & 0xFFFF;
            var at = ranges + i * 2 + ro + 2 * (c - start);
            int g = U16(at);
            return g == 0 ? 0 : (g + delta) & 0xFFFF;
        }
        return 0;
    }

    /// <summary>How far the pen moves after a glyph, in font units.</summary>
    public int Advance(int glyph) => U16(hmtx + Math.Min(glyph, numHMetrics - 1) * 4);

    private (int Start, int End) GlyphRange(int g)
    {
        if (g < 0 || g >= numGlyphs)
            return (0, 0);
        return longLoca ? ((int)U32(loca + g * 4), (int)U32(loca + g * 4 + 4)) : (U16(loca + g * 2) * 2, U16(loca + g * 2 + 2) * 2);
    }

    /// <summary>
    /// A glyph's outline as closed polygons in font units (y up), curves flattened. Composite glyphs (letters with
    /// accents) are put together from their parts.
    /// </summary>
    public List<List<(float X, float Y)>> Outline(int glyph)
    {
        var result = new List<List<(float, float)>>();
        AddOutline(glyph, 1, 0, 0, 1, 0, 0, result, 0);
        return result;
    }

    private void AddOutline(int g, float a, float b, float c, float dd, float dx, float dy, List<List<(float, float)>> into, int depth)
    {
        var (s, e) = GlyphRange(g);
        if (e <= s || depth > 8)
            return;
        var o = glyf + s;
        var contours = I16(o);
        if (contours >= 0)
        {
            foreach (var poly in Simple(o, contours))
                into.Add(poly.Select(p => (a * p.Item1 + c * p.Item2 + dx, b * p.Item1 + dd * p.Item2 + dy)).ToList());
            return;
        }
        var p0 = o + 10;
        while (true)
        {
            int flags = U16(p0), sub = U16(p0 + 2);
            p0 += 4;
            float ox, oy;
            if ((flags & 1) != 0)
            {
                ox = I16(p0);
                oy = I16(p0 + 2);
                p0 += 4;
            }
            else
            {
                ox = (sbyte)d[p0];
                oy = (sbyte)d[p0 + 1];
                p0 += 2;
            }
            if ((flags & 2) == 0)
                ox = oy = 0; // point matching: not supported, place without offset
            float m00 = 1, m01 = 0, m10 = 0, m11 = 1;
            if ((flags & 8) != 0)
            {
                m00 = m11 = I16(p0) / 16384f;
                p0 += 2;
            }
            else if ((flags & 0x40) != 0)
            {
                m00 = I16(p0) / 16384f;
                m11 = I16(p0 + 2) / 16384f;
                p0 += 4;
            }
            else if ((flags & 0x80) != 0)
            {
                m00 = I16(p0) / 16384f;
                m01 = I16(p0 + 2) / 16384f;
                m10 = I16(p0 + 4) / 16384f;
                m11 = I16(p0 + 6) / 16384f;
                p0 += 8;
            }
            // Child (x,y) → (m00 x + m10 y + ox, m01 x + m11 y + oy), then the parent's transform.
            float na = a * m00 + c * m01, nb = b * m00 + dd * m01;
            float nc = a * m10 + c * m11, nd = b * m10 + dd * m11;
            float ndx = a * ox + c * oy + dx, ndy = b * ox + dd * oy + dy;
            AddOutline(sub, na, nb, nc, nd, ndx, ndy, into, depth + 1);
            if ((flags & 0x20) == 0)
                break;
        }
    }

    private List<List<(float, float)>> Simple(int o, int contours)
    {
        var ends = new int[contours];
        for (var i = 0; i < contours; i++)
            ends[i] = U16(o + 10 + i * 2);
        var p = o + 10 + contours * 2;
        p += 2 + U16(p);
        var count = contours == 0 ? 0 : ends[^1] + 1;
        var flags = new byte[count];
        for (var i = 0; i < count;)
        {
            var f = d[p++];
            flags[i++] = f;
            if ((f & 8) != 0)
            {
                int rep = d[p++];
                for (var r = 0; r < rep && i < count; r++)
                    flags[i++] = f;
            }
        }
        var xs = new int[count];
        var ys = new int[count];
        var v = 0;
        for (var i = 0; i < count; i++)
        {
            var f = flags[i];
            if ((f & 2) != 0)
                v += (f & 16) != 0 ? d[p++] : -d[p++];
            else if ((f & 16) == 0)
            {
                v += I16(p);
                p += 2;
            }
            xs[i] = v;
        }
        v = 0;
        for (var i = 0; i < count; i++)
        {
            var f = flags[i];
            if ((f & 4) != 0)
                v += (f & 32) != 0 ? d[p++] : -d[p++];
            else if ((f & 32) == 0)
            {
                v += I16(p);
                p += 2;
            }
            ys[i] = v;
        }
        var result = new List<List<(float, float)>>();
        var first = 0;
        foreach (var end in ends)
        {
            var n = end - first + 1;
            if (n >= 2)
                result.Add(Flatten(xs, ys, flags, first, n));
            first = end + 1;
        }
        return result;
    }

    private static List<(float, float)> Flatten(int[] xs, int[] ys, byte[] flags, int first, int n)
    {
        (float X, float Y) P(int k) => (xs[first + (k % n + n) % n], ys[first + (k % n + n) % n]);
        bool On(int k) => (flags[first + (k % n + n) % n] & 1) != 0;
        var outPts = new List<(float, float)>();
        // Start on a point that lies on the curve (or between two control points).
        int s = -1;
        for (var k = 0; k < n; k++)
            if (On(k))
            {
                s = k;
                break;
            }
        (float X, float Y) start;
        if (s < 0)
        {
            var a = P(0);
            var b = P(1);
            start = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            s = 0;
        }
        else
            start = P(s);
        outPts.Add(start);
        var cur = start;
        for (var k = 1; k <= n; k++)
        {
            var idx = s + k;
            var pt = P(idx);
            if (On(idx))
            {
                outPts.Add(pt);
                cur = pt;
                continue;
            }
            var next = P(idx + 1);
            (float X, float Y) end = On(idx + 1) ? next : ((pt.X + next.X) / 2, (pt.Y + next.Y) / 2);
            const int Steps = 8;
            for (var t = 1; t <= Steps; t++)
            {
                var u = t / (float)Steps;
                var w0 = (1 - u) * (1 - u);
                var w1 = 2 * u * (1 - u);
                var w2 = u * u;
                outPts.Add((w0 * cur.X + w1 * pt.X + w2 * end.X, w0 * cur.Y + w1 * pt.Y + w2 * end.Y));
            }
            cur = end;
            if (On(idx + 1))
                k++; // that point was the curve's end
        }
        return outPts;
    }
}

/// <summary>A font found on the computer (or picked by the user): its name and where it is.</summary>
public sealed record FontEntry(string Name, string Path, int Index);

/// <summary>Finds the TrueType fonts in folders (the system's and the user's font folders).</summary>
public static class FontCatalog
{
    public static readonly string[] Extensions = { ".ttf", ".ttc", ".otf" };

    /// <summary>The usable fonts in the given files and folders, by name (each name once).</summary>
    public static List<FontEntry> Scan(IEnumerable<string> places)
    {
        var found = new Dictionary<string, FontEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in places)
        {
            IEnumerable<string> files;
            try
            {
                files = File.Exists(place) ? new[] { place } :
                        Directory.Exists(place) ? Directory.EnumerateFiles(place, "*", SearchOption.TopDirectoryOnly) : Array.Empty<string>();
            }
            catch
            {
                continue;
            }
            foreach (var f in files)
            {
                if (!Extensions.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
                    continue;
                foreach (var e in Read(f))
                    found.TryAdd(e.Name, e);
            }
        }
        return found.Values.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The fonts in one file (several in a collection); none when it cannot be read.</summary>
    public static List<FontEntry> Read(string file)
    {
        var list = new List<FontEntry>();
        try
        {
            var data = File.ReadAllBytes(file);
            for (var i = 0; i < TtfFont.CountIn(data); i++)
            {
                var font = TtfFont.Load(data, i);
                if (font != null && font.Family.Length > 0)
                    list.Add(new FontEntry(font.FullName, file, i));
            }
        }
        catch
        {
            // An unreadable font is left out.
        }
        return list;
    }
}

/// <summary>
/// Text made into a picture brush: the letters drawn with a font, as a tattoo or as a scar (a soft raised rim, a
/// faded old scar, a fresh one, or only the letters' edges). One click of the brush stamps the whole text.
/// </summary>
public static class TextBrush
{
    /// <summary>The longer side of the picture, before it is kept as a brush (at most <see cref="BrushStamp.MaxSide"/>).</summary>
    private const int Side = 1000;
    private const int Super = 4;

    /// <summary>The text as a brush tip, named after it; null when nothing would be drawn.</summary>
    public static BrushStamp? Make(TtfFont font, TextBrushOptions o)
    {
        var pic = Render(font, o);
        if (pic == null)
            return null;
        var (alpha, w, h) = pic.Value;
        var name = o.Text.Replace("\r", string.Empty).Replace('\n', ' ').Trim();
        if (name.Length > 40)
            name = name[..40] + "…";
        var tip = BrushImport.Finish(alpha, w, h, name);
        if (tip == null)
            return null;
        tip.Spacing = 3f; // one stamp per click: the text is put down where you click, not smeared along
        return tip;
    }

    /// <summary>The text's picture (0–255 per pixel, row by row) with its look applied; null when it is empty.</summary>
    public static (byte[] Alpha, int W, int H)? Render(TtfFont font, TextBrushOptions o)
    {
        var lines = o.Text.Replace("\r", string.Empty).Split('\n');
        if (lines.All(l => l.Trim().Length == 0))
            return null;
        var em = (float)font.UnitsPerEm;
        var rng = new Random(o.Seed);
        var tracking = Math.Clamp(o.Tracking, -0.2f, 1f) * em;
        var lineHeight = (font.Ascender - font.Descender + Math.Max(0, font.LineGap)) * Math.Clamp(o.LineSpacing, 0.6f, 2f);

        // Lay the glyphs out in font units, y down from the top of the first line.
        var placed = new List<(List<List<(float X, float Y)>> Poly, float X, float Base, float Turn, float Scale, float Rise, float Mid)>();
        var widths = new List<float>();
        foreach (var line in lines)
        {
            var x = 0f;
            var glyphs = new List<(int G, float X)>();
            var chars = line.EnumerateRunes().Select(r => r.Value).ToList();
            for (var i = 0; i < chars.Count; i++)
            {
                var g = font.GlyphOf(chars[i]);
                glyphs.Add((g, x));
                x += font.Advance(g) + (i < chars.Count - 1 ? tracking : 0);
            }
            widths.Add(Math.Max(0, x));
            foreach (var (g, gx) in glyphs)
            {
                var poly = font.Outline(g);
                if (poly.Count == 0)
                    continue;
                var turn = o.HandCut ? (float)(rng.NextDouble() * 2 - 1) * 0.09f : 0f;
                var scale = o.HandCut ? 1f + (float)(rng.NextDouble() * 2 - 1) * 0.05f : 1f;
                var rise = o.HandCut ? (float)(rng.NextDouble() * 2 - 1) * 0.04f * em : 0f;
                placed.Add((poly, gx, widths.Count - 1, turn, scale, rise, font.Advance(g) / 2f));
            }
        }
        if (placed.Count == 0)
            return null;
        var maxWidth = widths.Max();

        // Each glyph point in layout units (x right, y down), with the hand-cut wobble and the arc.
        var arc = Math.Clamp(o.Arc, -1f, 1f);
        var polys = new List<List<(float X, float Y)>>();
        foreach (var (poly, gx, lineIndex, turn, scale, rise, mid) in placed)
        {
            var li = (int)lineIndex;
            var lineX = (maxWidth - widths[li]) / 2; // centred
            var baseY = font.Ascender + li * lineHeight;
            float cos = MathF.Cos(turn), sin = MathF.Sin(turn);
            var cy = em * 0.35f;
            foreach (var c in poly)
            {
                var outPts = new List<(float, float)>(c.Count);
                foreach (var (px, py) in c)
                {
                    // Turn and size about the glyph's middle (font units, y up).
                    float lx = (px - mid) * scale, ly = (py - cy) * scale;
                    float rx = lx * cos - ly * sin + mid, ry = lx * sin + ly * cos + cy;
                    var X = lineX + gx + rx;
                    var Y = baseY - ry - rise;
                    outPts.Add(Bend(X, Y, maxWidth, arc, font.Ascender));
                }
                polys.Add(outPts);
            }
        }

        // Thinner or thicker strokes, and the scar's rim, need room around the letters.
        var minX = polys.SelectMany(p => p).Min(p => p.X);
        var maxX = polys.SelectMany(p => p).Max(p => p.X);
        var minY = polys.SelectMany(p => p).Min(p => p.Y);
        var maxY = polys.SelectMany(p => p).Max(p => p.Y);
        var pad = em * (o.Look == TextLook.Tattoo ? 0.06f : 0.22f) + Math.Max(0, o.Weight) * em * 0.05f;
        minX -= pad;
        minY -= pad;
        maxX += pad;
        maxY += pad;
        var px2 = Side / Math.Max(maxX - minX, maxY - minY); // pixels per font unit
        var w = Math.Max(4, (int)MathF.Ceiling((maxX - minX) * px2));
        var h = Math.Max(4, (int)MathF.Ceiling((maxY - minY) * px2));
        var cover = Rasterise(polys, minX, minY, px2, w, h);
        var emPx = em * px2;
        if (Math.Abs(o.Weight) > 0.01f)
        {
            var r = Math.Max(1, (int)MathF.Round(Math.Abs(o.Weight) * emPx * 0.035f));
            cover = o.Weight > 0 ? Morph(cover, w, h, r, true) : Morph(cover, w, h, r, false);
            Blur(cover, w, h, 1);
        }
        var final = Look(cover, w, h, emPx, o.Look, o.Seed);
        var bytes = new byte[w * h];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(Math.Clamp(final[i], 0f, 1f) * 255f + 0.5f);
        return (bytes, w, h);
    }

    /// <summary>
    /// A layout point bent around a circle: arc 1 bends the text up into a half circle (a rainbow), -1 down (a smile);
    /// near 0 it stays straight. Letters keep their size along the curve.
    /// </summary>
    private static (float, float) Bend(float x, float y, float width, float arc, float ascender)
    {
        if (Math.Abs(arc) < 0.01f || width <= 0)
            return (x, y);
        var radius = width / (Math.Abs(arc) * MathF.PI);
        var middle = ascender * 0.5f;
        var theta = (x - width / 2) / radius;
        if (arc > 0)
        {
            var r = radius + (middle - y);
            return (width / 2 + MathF.Sin(theta) * r, middle + radius - MathF.Cos(theta) * r);
        }
        var r2 = radius + (y - middle);
        return (width / 2 + MathF.Sin(theta) * r2, middle - radius + MathF.Cos(theta) * r2);
    }

    /// <summary>Fills the polygons (non-zero winding), 4×4 samples per pixel: coverage 0–1.</summary>
    private static float[] Rasterise(List<List<(float X, float Y)>> polys, float minX, float minY, float scale, int w, int h)
    {
        var sw = w * Super;
        var sh = h * Super;
        var s = scale * Super;
        var edges = new List<(float X0, float Y0, float X1, float Y1, int Dir)>();
        foreach (var p in polys)
            for (var i = 0; i < p.Count; i++)
            {
                var a = p[i];
                var b = p[(i + 1) % p.Count];
                float x0 = (a.X - minX) * s, y0 = (a.Y - minY) * s, x1 = (b.X - minX) * s, y1 = (b.Y - minY) * s;
                if (Math.Abs(y1 - y0) < 1e-6f)
                    continue;
                edges.Add(y0 < y1 ? (x0, y0, x1, y1, 1) : (x1, y1, x0, y0, -1));
            }
        edges.Sort((a, b) => a.Y0.CompareTo(b.Y0));
        var cover = new float[w * h];
        var crossings = new List<(float X, int Dir)>();
        var active = new List<int>();
        var next = 0;
        const float Share = 1f / (Super * Super);
        for (var row = 0; row < sh; row++)
        {
            var y = row + 0.5f;
            while (next < edges.Count && edges[next].Y0 <= y)
                active.Add(next++);
            active.RemoveAll(i => edges[i].Y1 <= y);
            crossings.Clear();
            foreach (var i in active)
            {
                var e = edges[i];
                if (y < e.Y0)
                    continue;
                crossings.Add((e.X0 + (y - e.Y0) / (e.Y1 - e.Y0) * (e.X1 - e.X0), e.Dir));
            }
            if (crossings.Count < 2)
                continue;
            crossings.Sort((a, b) => a.X.CompareTo(b.X));
            var wind = 0;
            var py = row / Super;
            for (var k = 0; k < crossings.Count - 1; k++)
            {
                wind += crossings[k].Dir;
                if (wind == 0)
                    continue;
                var from = Math.Max(0, (int)MathF.Ceiling(crossings[k].X - 0.5f));
                var to = Math.Min(sw - 1, (int)MathF.Floor(crossings[k + 1].X - 0.5f));
                for (var sx = from; sx <= to; sx++)
                    cover[py * w + sx / Super] += Share;
            }
        }
        return cover;
    }

    private static float[] Look(float[] a, int w, int h, float emPx, TextLook look, int seed)
    {
        switch (look)
        {
            case TextLook.RaisedScar:
            {
                var halo = Blurred(a, w, h, emPx * 0.045f);
                var o = new float[a.Length];
                for (var i = 0; i < a.Length; i++)
                    o[i] = Math.Max(a[i] * 0.95f, Math.Min(1f, halo[i] * 1.6f) * 0.45f);
                return o;
            }
            case TextLook.HealedScar:
            {
                var soft = Blurred(a, w, h, emPx * 0.014f);
                var o = new float[a.Length];
                for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    o[y * w + x] = soft[y * w + x] * (0.6f + 0.28f * Noise(x / (emPx * 0.05f), y / (emPx * 0.05f), seed));
                return o;
            }
            case TextLook.FreshScar:
            {
                var r = Math.Max(1, (int)MathF.Round(emPx * 0.018f));
                var thick = Blurred(Morph(a, w, h, r, true), w, h, emPx * 0.008f);
                var halo = Blurred(a, w, h, emPx * 0.065f);
                var o = new float[a.Length];
                for (var i = 0; i < a.Length; i++)
                    o[i] = Math.Max(Math.Max(thick[i] * 0.7f, a[i]), Math.Min(1f, halo[i] * 1.8f) * 0.5f);
                return o;
            }
            case TextLook.OutlineScar:
            {
                var r = Math.Max(1, (int)MathF.Round(emPx * 0.02f));
                var inner = Morph(a, w, h, r, false);
                var edge = new float[a.Length];
                for (var i = 0; i < a.Length; i++)
                    edge[i] = Math.Clamp(a[i] - inner[i], 0f, 1f);
                Blur(edge, w, h, 1);
                var halo = Blurred(edge, w, h, emPx * 0.035f);
                var o = new float[a.Length];
                for (var i = 0; i < a.Length; i++)
                    o[i] = Math.Max(edge[i] * 0.95f, Math.Min(1f, halo[i] * 1.6f) * 0.42f);
                return o;
            }
            default:
                return a;
        }
    }

    /// <summary>Smooth value noise on a grid (0–1), the same for a seed.</summary>
    private static float Noise(float x, float y, int seed)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float tx = x - x0, ty = y - y0;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        float H(int i, int j)
        {
            var v = (uint)(i * 73856093) ^ (uint)(j * 19349663) ^ (uint)(seed * 83492791);
            v ^= v >> 13;
            v *= 0x5bd1e995;
            v ^= v >> 15;
            return (v & 0xFFFF) / 65535f;
        }
        var top = H(x0, y0) + (H(x0 + 1, y0) - H(x0, y0)) * tx;
        var bottom = H(x0, y0 + 1) + (H(x0 + 1, y0 + 1) - H(x0, y0 + 1)) * tx;
        return top + (bottom - top) * ty;
    }

    private static float[] Blurred(float[] a, int w, int h, float radius)
    {
        var copy = (float[])a.Clone();
        Blur(copy, w, h, Math.Max(1, (int)MathF.Round(radius)));
        return copy;
    }

    /// <summary>Three box blurs across and down (close to a gaussian of about <paramref name="r"/> pixels).</summary>
    private static void Blur(float[] a, int w, int h, int r)
    {
        var tmp = new float[Math.Max(w, h)];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var y = 0; y < h; y++)
                BoxLine(a, y * w, 1, w, r, tmp);
            for (var x = 0; x < w; x++)
                BoxLine(a, x, w, h, r, tmp);
        }
    }

    private static void BoxLine(float[] a, int start, int step, int n, int r, float[] tmp)
    {
        var sum = 0f;
        var inv = 1f / (2 * r + 1);
        for (var i = -r; i <= r; i++)
            sum += i >= 0 && i < n ? a[start + i * step] : 0f;
        for (var i = 0; i < n; i++)
        {
            tmp[i] = sum * inv;
            var add = i + r + 1;
            var sub = i - r;
            if (add < n)
                sum += a[start + add * step];
            if (sub >= 0)
                sum -= a[start + sub * step];
        }
        for (var i = 0; i < n; i++)
            a[start + i * step] = tmp[i];
    }

    /// <summary>Grows (dilate) or shrinks (erode) the shapes by <paramref name="r"/> pixels (a square).</summary>
    private static float[] Morph(float[] a, int w, int h, int r, bool grow)
    {
        var mid = new float[a.Length];
        var o = new float[a.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var v = grow ? 0f : 1f;
            for (var k = Math.Max(0, x - r); k <= Math.Min(w - 1, x + r); k++)
                v = grow ? Math.Max(v, a[y * w + k]) : Math.Min(v, a[y * w + k]);
            if (!grow && (x - r < 0 || x + r >= w))
                v = 0f;
            mid[y * w + x] = v;
        }
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var v = grow ? 0f : 1f;
            for (var k = Math.Max(0, y - r); k <= Math.Min(h - 1, y + r); k++)
                v = grow ? Math.Max(v, mid[k * w + x]) : Math.Min(v, mid[k * w + x]);
            if (!grow && (y - r < 0 || y + r >= h))
                v = 0f;
            o[y * w + x] = v;
        }
        return o;
    }
}
