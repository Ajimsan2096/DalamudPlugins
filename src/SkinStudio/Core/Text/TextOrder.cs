using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SkinStudio.Core;

/// <summary>
/// In which direction each part of a line is written: Unicode's rules (UAX 9) without the characters that force a direction,
/// which a line of a tattoo doesn't have.
/// </summary>
public static class TextOrder
{
    private enum Kind : byte { Left, Right, Arabic, Number, ArabicNumber, Sign, Separator, Mark, Other }

    /// <summary>1 for letters written to the right, -1 to the left, 0 for the rest.</summary>
    public static int Direction(Rune r) => KindOf(r) switch { Kind.Left => 1, Kind.Right or Kind.Arabic => -1, _ => 0 };

    /// <summary>Whether a line starts at the right: the first letter decides.</summary>
    public static bool StartsRight(string text) => text.EnumerateRunes().Select(Direction).FirstOrDefault(d => d != 0) < 0;

    /// <summary>How deep each character is nested: odd ones go to the left.</summary>
    public static int[] Levels(IReadOnlyList<string> characters, bool rightToLeft)
    {
        var n = characters.Count;
        var start = rightToLeft ? 1 : 0;
        var kinds = new Kind[n];
        for (var i = 0; i < n; i++)
            kinds[i] = KindOf(Rune.GetRuneAt(characters[i], 0));
        var edge = rightToLeft ? Kind.Right : Kind.Left;
        // A mark that got separated is as what it is on.
        for (var i = 0; i < n; i++)
            if (kinds[i] == Kind.Mark)
                kinds[i] = i > 0 ? kinds[i - 1] : Kind.Other;
        // Numbers after Arabic are Arabic ones.
        var strong = edge;
        for (var i = 0; i < n; i++)
        {
            if (kinds[i] is Kind.Left or Kind.Right or Kind.Arabic)
                strong = kinds[i];
            else if (kinds[i] == Kind.Number && strong == Kind.Arabic)
                kinds[i] = Kind.ArabicNumber;
        }
        for (var i = 0; i < n; i++)
            if (kinds[i] == Kind.Arabic)
                kinds[i] = Kind.Right;
        // 1,000 and 5% are one number.
        for (var i = 1; i < n - 1; i++)
            if (kinds[i] == Kind.Separator && kinds[i - 1] == kinds[i + 1] && kinds[i - 1] is Kind.Number or Kind.ArabicNumber && kinds[i] == Kind.Separator)
                kinds[i] = kinds[i - 1];
        for (var i = 0; i < n;)
        {
            var end = i;
            while (end < n && kinds[end] == Kind.Sign)
                end++;
            if (end > i && (i > 0 && kinds[i - 1] == Kind.Number || end < n && kinds[end] == Kind.Number))
                Array.Fill(kinds, Kind.Number, i, end - i);
            i = Math.Max(end, i + 1);
        }
        for (var i = 0; i < n; i++)
            if (kinds[i] is Kind.Sign or Kind.Separator)
                kinds[i] = Kind.Other;
        strong = edge;
        for (var i = 0; i < n; i++)
        {
            if (kinds[i] is Kind.Left or Kind.Right)
                strong = kinds[i];
            else if (kinds[i] == Kind.Number && strong == Kind.Left)
                kinds[i] = Kind.Left;
        }
        Brackets(characters, kinds, edge);
        // What is between two of the same goes with them, and the rest with the line.
        for (var i = 0; i < n;)
        {
            if (kinds[i] != Kind.Other)
            {
                i++;
                continue;
            }
            var end = i;
            while (end < n && kinds[end] == Kind.Other)
                end++;
            Kind before = i > 0 ? Side(kinds[i - 1]) : edge, after = end < n ? Side(kinds[end]) : edge;
            Array.Fill(kinds, before == after ? before : edge, i, end - i);
            i = end;
        }
        return kinds.Select(k => start == 0 ? k switch { Kind.Right => 1, Kind.Number or Kind.ArabicNumber => 2, _ => 0 } : k == Kind.Right ? 1 : 2).ToArray();
    }

    /// <summary>The characters from left to right.</summary>
    public static int[] Visual(int[] levels)
    {
        var order = Enumerable.Range(0, levels.Length).ToArray();
        for (var level = levels.DefaultIfEmpty(0).Max(); level > 0; level--)
            for (var i = 0; i < order.Length;)
            {
                var end = i;
                while (end < order.Length && levels[order[end]] >= level)
                    end++;
                Array.Reverse(order, i, end - i);
                i = Math.Max(end, i + 1);
            }
        return order;
    }

    private static Kind Side(Kind k) => k == Kind.Left ? Kind.Left : Kind.Right;

    private static void Brackets(IReadOnlyList<string> characters, Kind[] kinds, Kind edge)
    {
        const string open = "([{«‹「『【〔〈《", close = ")]}»›」』】〕〉》";
        var opened = new List<(int At, int Which)>();
        var pairs = new List<(int From, int To)>();
        for (var i = 0; i < kinds.Length; i++)
        {
            if (kinds[i] != Kind.Other)
                continue;
            var o = open.IndexOf(characters[i][0]);
            var c = close.IndexOf(characters[i][0]);
            if (o >= 0)
                opened.Add((i, o));
            else if (c >= 0 && opened.FindLastIndex(p => p.Which == c) is >= 0 and var k)
            {
                pairs.Add((opened[k].At, i));
                opened.RemoveRange(k, opened.Count - k);
            }
        }
        foreach (var (from, to) in pairs.OrderBy(p => p.From))
        {
            bool same = false, opposite = false;
            for (var i = from + 1; i < to; i++)
                if (kinds[i] != Kind.Other)
                {
                    same |= Side(kinds[i]) == edge;
                    opposite |= Side(kinds[i]) != edge;
                }
            if (!same && !opposite)
                continue;
            var side = edge;
            if (!same)
            {
                var before = edge;
                for (var i = from - 1; i >= 0; i--)
                    if (kinds[i] != Kind.Other)
                    {
                        before = Side(kinds[i]);
                        break;
                    }
                side = before;
            }
            kinds[from] = kinds[to] = side;
        }
    }

    private static Kind KindOf(Rune r)
    {
        var c = r.Value;
        if (c is >= 0x660 and <= 0x669 or 0x66B or 0x66C or >= 0x6DD and <= 0x6DD)
            return Kind.ArabicNumber;
        var category = Rune.GetUnicodeCategory(r);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark || category == UnicodeCategory.Format && c is not (0x200E or 0x200F or 0x61C))
            return Kind.Mark;
        if (c is >= '0' and <= '9' or >= 0x6F0 and <= 0x6F9)
            return Kind.Number;
        if (c is 0x200F or >= 0x590 and <= 0x5FF or >= 0x7C0 and <= 0x85F or >= 0xFB1D and <= 0xFB4F or >= 0x10800 and <= 0x10CFF or >= 0x10D40 and <= 0x10EBF or >= 0x10F00 and <= 0x10FFF or >= 0x1E800 and <= 0x1EC6F or >= 0x1ED50 and <= 0x1EDFF or >= 0x1EF00 and <= 0x1EFFF)
            return Kind.Right;
        if (c is 0x61C or >= 0x600 and <= 0x7BF or >= 0x860 and <= 0x8FF or >= 0xFB50 and <= 0xFDCF or >= 0xFDF0 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFE or >= 0x10D00 and <= 0x10D3F or >= 0x10EC0 and <= 0x10EFF or >= 0x1EC70 and <= 0x1ED4F or >= 0x1EE00 and <= 0x1EEFF)
            return Kind.Arabic;
        if (c is ',' or '.' or ':' or '/' or 0xA0)
            return Kind.Separator;
        if (c is '+' or '-' or '#' or '%' or 0xB0 or >= 0x2030 and <= 0x2034 || category == UnicodeCategory.CurrencySymbol)
            return Kind.Sign;
        return Rune.IsLetter(r) || c == 0x200E || category is UnicodeCategory.SpacingCombiningMark or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber ? Kind.Left : Kind.Other;
    }
}
