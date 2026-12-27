using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;

namespace SkinStudio.Core;

/// <summary>A text as outlines. The unit is the size of the letters; y goes down.</summary>
public sealed class TextShape
{
    public List<Vector2[]> Outlines { get; } = new();
    /// <summary>From over the first line to under the last one, and as wide as the widest. It doesn't depend on which letters there are.</summary>
    public Vector2 Min { get; set; }
    public Vector2 Max { get; set; }
    /// <summary>The middle of each line, across them.</summary>
    public List<float> Lines { get; } = new();
    public float LineStep { get; set; }
    /// <summary>The rectangle of what is drawn.</summary>
    public Vector2 InkMin { get; set; }
    public Vector2 InkMax { get; set; }
    public bool Empty => Outlines.Count == 0;
}

/// <summary>Lays a text out: fonts, directions of writing, lines, spaces, columns and warps.</summary>
public static class TextLayout
{
    /// <summary>What a line takes over and under its baseline, for the size of the picture.</summary>
    private const float Over = 0.80f, Under = 0.25f;
    private const float SmallCap = 0.78f;

    private sealed class Glyph
    {
        public TextFace Face = null!;
        public uint Id;
        public int Cluster;
        public bool Space, Joined;
        /// <summary>From its own place, where the pen is, to the line.</summary>
        public Matrix3x2 Place;
        public float At, Advance;
    }

    private sealed class Line
    {
        public List<Glyph> Glyphs = new();
        public float Length;
        public int Spaces;
        public bool Last;
        public bool RightToLeft;
    }

    public static TextShape Build(TextStyle style, TextFonts fonts, CancellationToken ct = default)
    {
        var shape = new TextShape();
        var vertical = style.Flow != TextFlow.Horizontal;
        var lines = new List<Line>();
        var anchors = new List<Vector2?>();
        foreach (var paragraph in WithCase(style.Text.Normalize(NormalizationForm.FormC), style.Case).Split('\n'))
        {
            var pieces = style.WrapAt > 0 ? Wrap(paragraph, style, fonts) : new List<string> { paragraph };
            for (var i = 0; i < pieces.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var line = Set(pieces[i], style, fonts);
                line.Last = i == pieces.Count - 1;
                lines.Add(line);
            }
        }

        var across = vertical ? 1f : style.WidthScale;
        var longest = lines.Max(l => l.Length);
        var frame = MathF.Max(longest, vertical || style.WrapAt <= 0 ? 0 : style.WrapAt);
        var step = style.Leading > 0 ? style.Leading : vertical ? 1.2f : fonts.Main.LineHeight;
        shape.LineStep = step;
        for (var n = 0; n < lines.Count; n++)
        {
            var line = lines[n];
            var align = style.Align;
            var stretch = 0f;
            if (align == TextAlign.Justify)
            {
                if (!line.Last && line.Spaces > 0)
                    stretch = (frame - line.Length) / line.Spaces;
                align = line.RightToLeft ? TextAlign.Right : TextAlign.Left;
            }
            var start = align switch
            {
                TextAlign.Left => -frame / 2,
                TextAlign.Right => frame / 2 - line.Length,
                _ => -line.Length / 2,
            };
            if (stretch != 0)
                start = -frame / 2;
            // Columns go from the right to the left, as in Japanese and Chinese.
            var cross = vertical ? -(n - (lines.Count - 1) / 2f) * step : n * step;
            shape.Lines.Add(vertical ? cross : cross - 0.3f);
            Place(shape, anchors, line, style, start, cross, stretch, vertical, across);
        }

        (shape.Min, shape.Max) = vertical
            ? (new Vector2(-(lines.Count - 1) / 2f * step - 0.5f, -frame / 2), new Vector2((lines.Count - 1) / 2f * step + 0.5f, frame / 2))
            : (new Vector2(-frame / 2 * across, -Over), new Vector2(frame / 2 * across, (lines.Count - 1) * step + Under));
        Warp(shape, anchors, style);
        Measure(shape);
        return shape;
    }

    private static List<(string, bool)> Features(TextStyle style)
    {
        var made = new List<(string, bool)> { ("kern", style.Kerning) };
        // Letters pulled apart don't stay joined in twos.
        if (!style.Ligatures || style.Tracking > 3)
            made.AddRange(new[] { ("liga", false), ("clig", false) });
        if (style.FancyLigatures)
            made.AddRange(new[] { ("dlig", true), ("hlig", true) });
        if (style.Swashes)
            made.AddRange(new[] { ("swsh", true), ("cswh", true), ("titl", true) });
        if (style.Alternates)
            made.Add(("salt", true));
        if (style.OldNumerals)
            made.Add(("onum", true));
        if (style.StyleSet > 0)
            made.Add(($"ss{style.StyleSet:00}", true));
        return made;
    }

    /// <summary>Every character that fonts are asked for to write a text.</summary>
    public static HashSet<int> Characters(TextStyle style)
    {
        var text = WithCase(style.Text.Normalize(NormalizationForm.FormC), style.Case);
        if (style.Case == TextCase.SmallCaps)
            text = text.ToUpperInvariant();
        return text.EnumerateRunes().Select(r => r.Value).Where(c => !TextFace.Shapeless(c)).ToHashSet();
    }

    public static string WithCase(string text, TextCase style) => style switch
    {
        TextCase.Upper => text.ToUpperInvariant(),
        TextCase.Lower => text.ToLowerInvariant(),
        TextCase.Title => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()),
        _ => text,
    };

    // ---------------------------------------------------------------- one line

    private readonly record struct Element(int Start, int Length, TextFace Face, uint Script, bool Small, bool Upright, int Level);

    private static Line Set(string text, TextStyle style, TextFonts fonts)
    {
        var vertical = style.Flow != TextFlow.Horizontal;
        text = text.TrimEnd().Replace('\t', ' ');
        var line = new Line { RightToLeft = !vertical && (style.Way == TextWay.RightToLeft || style.Way == TextWay.Auto && TextOrder.StartsRight(text)) };
        if (text.Length == 0)
            return line;
        var (said, elements) = Elements(text, style, fonts, line.RightToLeft, vertical);
        var features = Features(style);
        var language = style.Han switch { HanStyle.Japanese => "ja", HanStyle.Simplified => "zh-hans", HanStyle.Traditional => "zh-hant", HanStyle.Korean => "ko", _ => "und" };
        var order = TextOrder.Visual(elements.Select(e => e.Level).ToArray());
        var pen = 0f;
        for (var i = 0; i < order.Length;)
        {
            // Each stretch of one font, script and direction is shaped by itself.
            var first = elements[order[i]];
            var left = first.Level % 2 == 1;
            var n = i + 1;
            while (n < order.Length && order[n] == order[n - 1] + (left ? -1 : 1) && elements[order[n]] is var next && next.Level == first.Level && next.Face == first.Face && next.Script == first.Script &&
                   next.Small == first.Small && next.Upright == first.Upright)
                n++;
            Element from = elements[Math.Min(order[i], order[n - 1])], to = elements[Math.Max(order[i], order[n - 1])];
            var way = vertical && first.Upright ? GlyphWay.Down : left ? GlyphWay.Left : GlyphWay.Right;
            var scale = first.Small ? SmallCap : 1f;
            var turned = vertical && !first.Upright;
            foreach (var g in first.Face.Shape(said, from.Start, to.Start + to.Length - from.Start, first.Script, way, features, language))
            {
                var place = Matrix3x2.CreateTranslation(g.Offset) * Matrix3x2.CreateScale(scale);
                if (turned)
                    // On its side, with the middle of its letters in the middle of the column.
                    place *= new Matrix3x2(0, 1, -1, 0, -0.35f * scale, 0);
                line.Glyphs.Add(new Glyph
                {
                    Face = first.Face, Id = g.Id, Cluster = g.Cluster, Place = place, At = pen, Advance = g.Advance * scale,
                    Space = said[g.Cluster] is ' ' or '\u00A0' or '\u3000', Joined = Joins(first.Script),
                });
                pen += g.Advance * scale;
            }
            i = n;
        }

        // Spread with the tracking, cluster by cluster: marks go with their letter.
        var gap = 0f;
        for (var i = 0; i < line.Glyphs.Count; i++)
        {
            var g = line.Glyphs[i];
            if (i > 0 && line.Glyphs[i - 1] is var before && before.Cluster != g.Cluster)
            {
                if (before.Space)
                    line.Spaces++;
                // Joined letters pulled apart would show their cuts.
                gap += (before.Joined && g.Joined && !before.Space && !g.Space ? 0 : style.Tracking / 100) + (before.Space ? style.WordSpace / 100 : 0);
            }
            g.At += gap;
        }
        line.Length = pen + gap;
        return line;
    }

    private static readonly HashSet<uint> Cursive = new[] { "Arab", "Syrc", "Mong", "Nkoo", "Adlm", "Mand", "Phag", "Mani", "Rohg", "Sogd", "Deva", "Beng", "Guru" }.Select(HarfBuzz.Tag).ToHashSet();

    private static bool Joins(uint script) => Cursive.Contains(script);

    /// <summary>What a reader sees as characters, each with the font it is written with.</summary>
    private static (string Said, List<Element> Elements) Elements(string text, TextStyle style, TextFonts fonts, bool rightToLeft, bool vertical)
    {
        var said = new StringBuilder();
        var made = new List<Element>();
        var parts = new List<string>();
        var each = StringInfo.GetTextElementEnumerator(text);
        while (each.MoveNext())
        {
            var e = each.GetTextElement();
            var small = false;
            if (style.Case == TextCase.SmallCaps && e.ToUpperInvariant() is var up && up != e)
                (e, small) = (up, true);
            var letter = Rune.GetRuneAt(e, 0);
            var script = TextFace.Script(letter.Value);
            // Spaces and signs go with what is before them, so words aren't cut apart.
            var last = made.Count > 0 ? made[^1] : default;
            var blank = made.Count > 0 && e.EnumerateRunes().All(r => TextFace.Shapeless(r.Value) || Rune.IsWhiteSpace(r) && last.Face.Has(r.Value));
            var face = blank ? last.Face : fonts.For(e) ?? fonts.Main;
            made.Add(new Element(said.Length, e.Length, face, script != 0 || made.Count == 0 ? script : last.Script, blank ? last.Small : small,
                                 vertical && (style.Flow == TextFlow.VerticalUpright || (blank ? last.Upright : Upright(letter.Value))), 0));
            parts.Add(e);
            said.Append(e);
        }
        // Those at the start go with what is after them.
        var after = 0u;
        for (var i = made.Count - 1; i >= 0; i--)
            if (made[i].Script != 0)
                after = made[i].Script;
            else
                made[i] = made[i] with { Script = after };
        if (!vertical)
        {
            var levels = TextOrder.Levels(parts, rightToLeft);
            for (var i = 0; i < made.Count; i++)
                made[i] = made[i] with { Level = levels[i] };
        }
        return (said.ToString(), made);
    }

    /// <summary>Whether a character stands in a column, and isn't on its side.</summary>
    private static bool Upright(int c) => c is >= 0x1100 and <= 0x11FF or >= 0x2600 and <= 0x27BF or >= 0x2E80 and <= 0xA4CF or >= 0xA960 and <= 0xA97F or >= 0xAC00 and <= 0xD7FF or >= 0xF900 and <= 0xFAFF or
                                          >= 0xFE10 and <= 0xFE1F or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFFEF or >= 0x1B000 and <= 0x1B2FF or >= 0x1F000 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFF;

    // ---------------------------------------------------------------- several lines

    private static List<string> Wrap(string text, TextStyle style, TextFonts fonts)
    {
        var limit = style.WrapAt / (style.Flow == TextFlow.Horizontal ? style.WidthScale : 1f);
        var made = new List<string>();
        var line = new StringBuilder();
        var used = 0f;
        var gap = style.Tracking / 100;
        var space = Set("n n", style, fonts).Length - Set("nn", style, fonts).Length;
        foreach (var piece in Pieces(text))
        {
            var length = Set(piece, style, fonts).Length;
            if (line.Length > 0 && used + length > limit)
            {
                made.Add(line.ToString());
                line.Clear();
                used = 0;
            }
            if (length > limit)
            {
                // A word longer than the line, or a script without spaces.
                var elements = StringInfo.GetTextElementEnumerator(piece);
                while (elements.MoveNext())
                {
                    var e = elements.GetTextElement();
                    var one = Set(e, style, fonts).Length + gap;
                    if (line.Length > 0 && used + one > limit)
                    {
                        made.Add(line.ToString());
                        line.Clear();
                        used = 0;
                    }
                    line.Append(e);
                    used += one;
                }
                continue;
            }
            line.Append(piece);
            used += length + gap + (piece.Length - piece.TrimEnd().Length) * space;
        }
        made.Add(line.ToString());
        return made;
    }

    /// <summary>The parts a line can be broken into: words with the space after them, and each character of Chinese and Japanese.</summary>
    public static IEnumerable<string> Pieces(string text)
    {
        const string never = "、。，．・：；？！）」』】〕〉》〗ーぁぃぅぇぉっゃゅょァィゥェォッャュョ々,.!?:;)]}%…”’";
        const string stays = "（「『【〔〈《〖([{“‘";
        var start = 0;
        for (var i = 1; i < text.Length; i++)
        {
            char a = text[i - 1], b = text[i];
            if (char.IsLowSurrogate(b))
                continue;
            var breaks = char.IsWhiteSpace(a) && a != '\u00A0' && !char.IsWhiteSpace(b) || a is '-' or '\u200B' or '\u2014' ||
                         (Ideographic(a) || Ideographic(b)) && !char.IsWhiteSpace(b) && never.IndexOf(b) < 0 && stays.IndexOf(a) < 0;
            if (!breaks)
                continue;
            yield return text[start..i];
            start = i;
        }
        if (start < text.Length)
            yield return text[start..];
    }

    private static bool Ideographic(char c) => c is >= '\u2E80' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF01' and <= '\uFF60' or >= '\uD840' and <= '\uD87F';

    private static void Place(TextShape shape, List<Vector2?> anchors, Line line, TextStyle style, float start, float cross, float stretch, bool vertical, float across)
    {
        if (line.Glyphs.Count == 0)
            return;
        var lean = new Matrix3x2(1, 0, -MathF.Tan(style.Slant * MathF.PI / 180), 1, 0, 0);
        var size = vertical ? Matrix3x2.CreateScale(style.WidthScale, 1) : Matrix3x2.CreateScale(across, 1);
        Vector2 At(float along, float side) => vertical ? new Vector2(cross + side * style.WidthScale, along) : new Vector2(along * across, cross + side);
        // The middle of what goes together, to turn it as one.
        var middles = line.Glyphs.GroupBy(g => g.Cluster).ToDictionary(c => c.Key, c => (c.Min(g => g.At) + c.Max(g => g.At + g.Advance)) / 2);
        var opened = start;
        for (var i = 0; i < line.Glyphs.Count; i++)
        {
            var g = line.Glyphs[i];
            if (i > 0 && line.Glyphs[i - 1] is var before && before.Cluster != g.Cluster && before.Space)
                opened += stretch;
            var place = g.Place * lean * size * Matrix3x2.CreateTranslation(At(g.At + opened, 0));
            foreach (var o in g.Face.Outline(g.Id))
            {
                shape.Outlines.Add(Array.ConvertAll(o, p => Vector2.Transform(p, place)));
                anchors.Add(At(middles[g.Cluster] + opened, 0));
            }
        }
        float min = start, max = opened + line.Length;
        void Rule(float side)
        {
            const float half = 0.025f;
            shape.Outlines.Add(new[] { At(min, side - half), At(max, side - half), At(max, side + half), At(min, side + half) });
            anchors.Add(null);
        }
        if (style.Underline)
            Rule(vertical ? 0.58f : 0.14f);
        if (style.Strike)
            Rule(vertical ? 0f : -0.27f);
    }

    /// <summary>Without an anchor (an underline), an outline bends even when letters only turn.</summary>
    private static void Warp(TextShape shape, List<Vector2?> anchors, TextStyle style)
    {
        var warper = new TextWarper(style, shape.Min, shape.Max);
        if (!warper.Active)
            return;
        for (var i = 0; i < shape.Outlines.Count; i++)
        {
            var o = shape.Outlines[i];
            if (style.RigidLetters && anchors[i] is { } anchor)
            {
                var turn = warper.Rigid(anchor, 0.2f);
                shape.Outlines[i] = Array.ConvertAll(o, p => Vector2.Transform(p, turn));
                continue;
            }
            var fine = new List<Vector2>();
            for (var k = 0; k < o.Length; k++)
            {
                Vector2 a = o[k], b = o[(k + 1) % o.Length];
                var n = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(a, b) / 0.02f), 1, 2000);
                for (var s = 0; s < n; s++)
                    fine.Add(warper.Bend(Vector2.Lerp(a, b, s / (float)n)));
            }
            shape.Outlines[i] = fine.ToArray();
        }
    }

    private static void Measure(TextShape shape)
    {
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var o in shape.Outlines)
            foreach (var p in o)
                if (float.IsFinite(p.X + p.Y))
                    (min, max) = (Vector2.Min(min, p), Vector2.Max(max, p));
        (shape.InkMin, shape.InkMax) = min.X <= max.X ? (min, max) : (shape.Min, shape.Max);
    }
}
