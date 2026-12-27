using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SkinStudio.Core;

/// <summary>
/// Which online families have the characters that a font doesn't. The table is made by <c>scripts/make_font_fallbacks.py</c>.
/// </summary>
public static class FontFallbacks
{
    private static readonly Lazy<List<(string Id, (int From, int To)[] Ranges)>> Table = new(Load);

    public static IReadOnlyList<string> Families => Table.Value.Select(t => t.Id).ToList();

    private static List<(string, (int, int)[])> Load()
    {
        using var file = typeof(FontFallbacks).Assembly.GetManifestResourceStream("SkinStudio.FontFallbacks.txt") ?? throw new FileNotFoundException("the table of fonts is not in the plugin");
        using var reader = new StreamReader(file);
        var made = new List<(string, (int, int)[])>();
        while (reader.ReadLine() is { } line)
            if (line.Split('\t') is [var id, var ranges])
                made.Add((id, Ranges(ranges)));
        return made;
    }

    /// <summary>Reads "0-2CC,2CE" and also "U+0000-00FF, U+0131".</summary>
    public static (int From, int To)[] Ranges(string text)
    {
        var made = new List<(int, int)>();
        foreach (var part in text.Split(','))
        {
            var p = part.AsSpan().Trim();
            if (p.StartsWith("U+", StringComparison.OrdinalIgnoreCase))
                p = p[2..];
            var dash = p.IndexOf('-');
            var first = dash < 0 ? p : p[..dash];
            var last = dash < 0 ? p : p[(dash + 1)..];
            if (int.TryParse(first, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a) && int.TryParse(last, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) && a <= b)
                made.Add((a, b));
        }
        return made.ToArray();
    }

    public static bool Within((int From, int To)[] ranges, int c)
    {
        foreach (var (from, to) in ranges)
            if (c >= from && c <= to)
                return true;
        return false;
    }

    private static bool Kana(int c) => c is >= 0x3040 and <= 0x30FF or >= 0x31F0 and <= 0x31FF or >= 0xFF66 and <= 0xFF9F or >= 0x1B000 and <= 0x1B16F;

    private static bool Hangul(int c) => c is >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F or >= 0xA960 and <= 0xA97F or >= 0xAC00 and <= 0xD7FF or >= 0xFFA0 and <= 0xFFDC;

    private static bool Bopomofo(int c) => c is >= 0x3100 and <= 0x312F or >= 0x31A0 and <= 0x31BF;

    private static bool Han(int c) => c is >= 0x2E80 and <= 0x303F or >= 0x3190 and <= 0x319F or >= 0x31C0 and <= 0x31EF or >= 0x3200 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFE10 and <= 0xFE1F or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFFEF or >= 0x1F200 and <= 0x1F2FF or >= 0x20000 and <= 0x3FFFF;

    /// <summary>The families to try for a character, the best one first.</summary>
    /// <param name="all">The rest of the text: Chinese characters in a Japanese text take their Japanese shapes.</param>
    public static IEnumerable<string> For(int c, IReadOnlyCollection<int> all, HanStyle han, bool serif)
    {
        if (Kana(c) || Hangul(c) || Bopomofo(c) || Han(c))
        {
            if (han == HanStyle.Auto)
                han = Kana(c) || !Hangul(c) && all.Any(Kana) ? HanStyle.Japanese : Hangul(c) || all.Any(Hangul) ? HanStyle.Korean : all.Any(Bopomofo) ? HanStyle.Traditional : HanStyle.Simplified;
            var first = Hangul(c) ? "kr" : Kana(c) ? "jp" : Bopomofo(c) ? "tc" : han switch { HanStyle.Japanese => "jp", HanStyle.Korean => "kr", HanStyle.Traditional => "tc", _ => "sc" };
            foreach (var one in new[] { first, "sc", "jp", "tc", "kr", "hk" }.Distinct())
            {
                if (serif)
                    yield return "noto-serif-" + one;
                yield return "noto-sans-" + one;
            }
        }
        foreach (var (id, ranges) in Table.Value)
            if (Within(ranges, c))
                yield return id;
    }

    /// <summary>Fonts of Windows with many scripts, for when nothing can be downloaded.</summary>
    public static readonly string[] Installed =
    {
        "Segoe UI", "Yu Gothic", "Yu Gothic UI", "Meiryo", "MS Gothic", "Microsoft YaHei", "SimSun", "Microsoft JhengHei", "Malgun Gothic", "Nirmala UI", "Nirmala Text", "Leelawadee UI", "Ebrima", "Gadugi",
        "Javanese Text", "Microsoft Himalaya", "Microsoft New Tai Lue", "Microsoft PhagsPa", "Microsoft Tai Le", "Microsoft Yi Baiti", "Mongolian Baiti", "Myanmar Text", "MV Boli", "Sylfaen",
        "Segoe UI Historic", "Segoe UI Symbol", "Cambria Math", "Arial", "Tahoma", "SimSun-ExtB", "Noto Sans", "DejaVu Sans",
    };
}
