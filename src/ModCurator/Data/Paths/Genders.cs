using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModCurator.Data;

/// <summary>
/// Whether a mod is for male or female characters. Read first from its game files: every model and texture of a
/// character or of equipment carries a race code (c0101 = Hyur ♂, c0201 = Hyur ♀ … odd codes male, even codes female),
/// so TBSE bodies (c0101 body files) are male and Bibo+ refits (c0201 equipment) female. When the files don't say,
/// from the body names in the mod's name (TBSE, HRBody → male; Bibo, Gen3, YAB, Rue… → female) or the words male /
/// female. Folders are read the same way from their names ("Gear - Female", "Bodies/TBSE", "Viera M").
/// </summary>
public static partial class Genders
{
    [GeneratedRegex(@"(?:^chara/human/c(\d{2})\d{2}/obj/(?:body|face|hair|tail|zear)/)|(?:^chara/(?:equipment|accessory)/.*c(\d{2})\d{2}[ea]\d{4})", RegexOptions.CultureInvariant)]
    private static partial Regex CodeInPath();

    [GeneratedRegex(@"^chara/(?:(?:equipment|accessory)/([ea]\d{4})/|weapon/(w\d{4}/obj/body/b\d{4})/)", RegexOptions.CultureInvariant)]
    private static partial Regex ItemOfPath();

    [GeneratedRegex(@"\b(tbse|tbse[-+]?x|tbse\+|the ?body ?se|hr ?body|hr3|hrbody3|masc|male|males|men|man|boys?|♂|\(m\))\b|♂", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MaleWords();

    [GeneratedRegex(@"\b(bibo\+?|bibo ?plus|gen ?3|yab|rue|lavabod|tight ?(?:&|and) ?firm|t&f|uncbbody|female|females|fem|femme|women|woman|girls?|ladies|♀|\(f\))\b|♀|bibo", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FemaleWords();

    /// <summary>
    /// Gender of a mod from its game paths, or null when they don't say or the mod is for both (unisex).
    /// Equipment counts only its models (.mdl): textures are shared by every race and usually carry the c0201 code
    /// whoever wears them. A mod with models of both genders (e.g. shoes with male and female sizes) is unisex.
    /// Character parts (body, face, hair…) count every file: the 85 % gender wins.
    /// </summary>
    public static char? FromPaths(IEnumerable<string> paths)
    {
        int maleModels = 0, femaleModels = 0, male = 0, female = 0;
        foreach (var path in paths)
        {
            var p = GamePaths.Normalize(path);
            var m = CodeInPath().Match(p);
            if (!m.Success)
                continue;
            var human = m.Groups[1].Success;
            if (!human && !p.EndsWith(".mdl", StringComparison.Ordinal))
                continue;
            if (!int.TryParse(human ? m.Groups[1].Value : m.Groups[2].Value, out var n) || n is < 1 or > 18)
                continue;
            var isMale = n % 2 == 1;
            if (human)
            {
                if (isMale) male++;
                else female++;
            }
            else if (isMale)
            {
                maleModels++;
            }
            else
            {
                femaleModels++;
            }
        }
        if (maleModels + femaleModels > 0)
        {
            if (maleModels > 0 && femaleModels > 0)
                return null;
            return maleModels > 0 ? 'M' : 'F';
        }
        var total = male + female;
        if (total == 0)
            return null;
        if (male * 100 >= total * 85)
            return 'M';
        if (female * 100 >= total * 85)
            return 'F';
        return null;
    }

    /// <summary>Gender a text names (a mod or folder name), or null when it names none or both.</summary>
    public static char? FromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var text = name.Replace('_', ' ');
        var female = FemaleWords().IsMatch(text);
        var male = MaleWords().IsMatch(text);
        return female == male ? null : female ? 'F' : 'M';
    }

    /// <summary>Gender of a folder from its name or the name of a parent (the deepest that says one), or null.</summary>
    public static char? OfFolder(string folder)
    {
        if (folder.Length == 0)
            return null;
        var parts = folder.Split('/');
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            if (RaceFamilies.Parse(parts[i]) is { Gender: { } g })
                return g;
            if (FromName(parts[i]) is { } named)
                return named;
        }
        return null;
    }

    /// <summary>Distinct equipment, accessory and weapon models a mod changes (e0123, a0045, w0101/b0001…).</summary>
    public static int Items(IEnumerable<string> paths) =>
        paths.Select(p => ItemOfPath().Match(GamePaths.Normalize(p))).Where(m => m.Success)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Distinct().Count();

    /// <summary>
    /// The same folder path for the other gender ("Gear/Gear - Female/Body" → "Gear/Gear - Male/Body"), or null when
    /// no part of it names a gender.
    /// </summary>
    public static string? Swap(string folder, char to)
    {
        var parts = folder.Split('/');
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            var swapped = SwapWord(parts[i], to);
            if (swapped != null)
            {
                parts[i] = swapped;
                return string.Join('/', parts);
            }
        }
        return null;
    }

    private static readonly (string Female, string Male)[] Pairs =
    {
        ("Female", "Male"), ("female", "male"), ("FEMALE", "MALE"), ("Females", "Males"), ("Women", "Men"), ("Woman", "Man"),
        ("Fem", "Masc"), ("Girls", "Boys"), ("Girl", "Boy"), ("♀", "♂"),
    };

    private static string? SwapWord(string part, char to)
    {
        foreach (var (f, m) in Pairs)
        {
            var (from, into) = to == 'M' ? (f, m) : (m, f);
            var re = new Regex($@"(?<![A-Za-z]){Regex.Escape(from)}(?![A-Za-z])", RegexOptions.CultureInvariant);
            if (re.IsMatch(part))
                return re.Replace(part, into, 1);
        }
        // Race folders written with a gender letter: "Viera F" ↔ "Viera M".
        if (RaceFamilies.Parse(part) is { Gender: { } g } && g != to && part.Length > 2 && part[^2] == ' ' && char.ToUpperInvariant(part[^1]) == g)
            return part[..^1] + to;
        return null;
    }
}
