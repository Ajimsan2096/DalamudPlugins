using System;
using System.Collections.Generic;
using System.Linq;

namespace ModCurator.Data;

/// <summary>
/// Races without the gender (Miqo'te, Viera, Au Ra…), as most people name their race folders, and reading those
/// folder names back however they are written ("Aura", "Au Ra", "Miqote", "Viera F", "OmniRace", "All races").
/// </summary>
public static class RaceFamilies
{
    /// <summary>Folder name for mods made for several races.</summary>
    public const string Multi = "All races";

    private static readonly (string Name, string[] Aliases)[] List =
    {
        ("Hyur", new[] { "hyur", "midlander", "midlanders", "highlander", "highlanders", "hyurs" }),
        ("Elezen", new[] { "elezen", "ele", "elezens" }),
        ("Lalafell", new[] { "lalafell", "lala", "lalas", "lalafells", "lalafel" }),
        ("Miqo'te", new[] { "miqote", "miqo", "miqotes", "miqos" }),
        ("Roegadyn", new[] { "roegadyn", "roe", "roes", "roegadyns" }),
        ("Au Ra", new[] { "aura", "auras", "aurae", "aurela", "xaela", "raen" }),
        ("Hrothgar", new[] { "hrothgar", "hroth", "hroths", "hrothgars" }),
        ("Viera", new[] { "viera", "vieras", "bun", "buns", "bunny", "bunnies" }),
    };

    private static readonly HashSet<string> MultiAliases = new(StringComparer.Ordinal)
    {
        "omnirace", "omniraces", "omni", "allraces", "allrace", "multirace", "multiraces", "multi", "universal", "anyrace",
    };

    /// <summary>Race family of a race code (c0101 … c1801), or null for NPCs and unknown codes.</summary>
    public static string? Of(string code)
    {
        if (code.Length != 5 || !int.TryParse(code.AsSpan(1, 2), out var n) || n < 1 || n > 18)
            return null;
        return List[n switch { <= 4 => 0, <= 6 => 1, <= 8 => 3, <= 10 => 4, <= 12 => 2, <= 14 => 5, <= 16 => 6, _ => 7 }].Name;
    }

    /// <summary>Gender of a race code: 'M' (odd codes), 'F' (even), or null.</summary>
    public static char? Gender(string code) =>
        code.Length == 5 && int.TryParse(code.AsSpan(1, 2), out var n) && n is >= 1 and <= 18 ? n % 2 == 1 ? 'M' : 'F' : null;

    /// <summary>
    /// What a folder name means as a race folder: (family, gender) with family <see cref="Multi"/> for multi-race
    /// folders and gender null when the name has none; null when it is not a race folder.
    /// </summary>
    public static (string Family, char? Gender)? Parse(string folderName)
    {
        var letters = new string(folderName.ToLowerInvariant().Where(char.IsAsciiLetterLower).ToArray());
        if (letters.Length == 0)
            return null;
        char? gender = null;
        if (folderName.Contains('♂'))
            gender = 'M';
        else if (folderName.Contains('♀'))
            gender = 'F';
        // "Female Au'Ra", "Male Viera": the gender written first.
        foreach (var (prefix, g) in new[] { ("female", 'F'), ("male", 'M'), ("fem", 'F') })
            if (letters.Length > prefix.Length && letters.StartsWith(prefix, StringComparison.Ordinal) && Match(letters[prefix.Length..]) is { } first)
                return (first, gender ?? g);
        foreach (var (suffix, g) in new[] { ("female", 'F'), ("male", 'M'), ("fem", 'F'), ("f", 'F'), ("m", 'M') })
        {
            if (Match(letters) is { } plain)
                return (plain, gender);
            if (letters.Length > suffix.Length && letters.EndsWith(suffix, StringComparison.Ordinal)
                && Match(letters[..^suffix.Length]) is { } family)
                return (family, g);
        }
        return null;
    }

    private static string? Match(string letters)
    {
        if (MultiAliases.Contains(letters))
            return Multi;
        foreach (var (name, aliases) in List)
            if (aliases.Contains(letters))
                return name;
        return null;
    }

    /// <summary>
    /// Where a race-specific mod goes among the race folders <paramref name="children"/> (full paths) of a folder:
    /// one family → that family's folder (the one with its gender if there is one), several → the multi-race folder.
    /// Null when the mod's races are unknown or no folder fits.
    /// </summary>
    public static string? Pick(ModFiles f, IEnumerable<string> children)
    {
        var families = f.Races.Select(Of).Where(x => x != null).Select(x => x!).Distinct().ToList();
        if (families.Count == 0)
            return null;
        var genders = f.Races.Select(Gender).Where(g => g != null).Distinct().ToList();
        var parsed = children.Select(c => (Path: c, Race: Parse(c[(c.LastIndexOf('/') + 1)..]))).Where(x => x.Race != null).ToList();
        if (families.Count > 1)
            return parsed.FirstOrDefault(x => x.Race!.Value.Family == Multi).Path;
        var family = families[0];
        var same = parsed.Where(x => x.Race!.Value.Family == family).ToList();
        if (genders.Count == 1 && same.FirstOrDefault(x => x.Race!.Value.Gender == genders[0]).Path is { } exact)
            return exact;
        return same.FirstOrDefault(x => x.Race!.Value.Gender == null).Path;
    }

    /// <summary>Folder name for a mod's races when splitting a folder by race: the family, or <see cref="Multi"/>.</summary>
    public static string? FolderFor(ModFiles f)
    {
        var families = f.Races.Select(Of).Where(x => x != null).Distinct().ToList();
        return families.Count switch
        {
            0 => null,
            1 => families[0],
            _ => Multi,
        };
    }
}
