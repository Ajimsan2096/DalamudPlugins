using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModCurator.Data;

/// <summary>
/// Which collection a design belongs to, from the gear it wears: each piece is a model ("e6062_top", "a0123_ear"),
/// and a collection explains a piece when one of its enabled mods changes that model. The collection that explains
/// more of the design's pieces than any other is the one it was made with. Pieces that the design's own mod
/// associations already change don't count (Glamourer sets those mods itself).
/// </summary>
public static class DesignPieces
{
    /// <summary>Glamourer's equipment keys with the file suffix of their slot, and whether it is an accessory.</summary>
    public static readonly (string Key, string Suffix, bool Accessory)[] Slots =
    {
        ("Head", "met", false), ("Body", "top", false), ("Hands", "glv", false), ("Legs", "dwn", false), ("Feet", "sho", false),
        ("Ears", "ear", true), ("Neck", "nek", true), ("Wrists", "wrs", true), ("RFinger", "rir", true), ("LFinger", "ril", true),
    };

    private static readonly Regex GearPath = new(@"^chara/(?:equipment|accessory)/([ea]\d{4})/.*?\1_(met|top|glv|dwn|sho|ear|nek|wrs|rir|ril)[_.]",
                                                 RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The model key of a game item in a slot, from its ModelMain (the set id is its lowest 16 bits); null for none.</summary>
    public static string? ItemKey(string slotKey, ulong modelMain)
    {
        var slot = Array.Find(Slots, s => s.Key == slotKey);
        var set = (ushort)(modelMain & 0xFFFF);
        if (slot.Key == null || set == 0)
            return null;
        return $"{(slot.Accessory ? 'a' : 'e')}{set:D4}_{slot.Suffix}";
    }

    /// <summary>Model keys of the gear a mod changes, from its game paths.</summary>
    public static HashSet<string> ModKeys(IEnumerable<string> gamePaths)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in gamePaths)
            if (GearPath.Match(path) is { Success: true } m)
                keys.Add($"{m.Groups[1].Value.ToLowerInvariant()}_{m.Groups[2].Value.ToLowerInvariant()}");
        return keys;
    }

    /// <summary>
    /// The collection that explains more of the design's pieces than any other (null when none explains any, or two tie).
    /// <paramref name="modKeys"/>: model keys of each mod (by directory); <paramref name="collections"/>: the mods enabled
    /// in each collection; <paramref name="associated"/>: mods the design enables itself.
    /// </summary>
    public static (Guid Collection, int Pieces, int Of)? Suggest(IReadOnlyCollection<string> designKeys,
        IReadOnlyDictionary<string, HashSet<string>> modKeys, IEnumerable<(Guid Id, IReadOnlyCollection<string> Enabled)> collections,
        ICollection<string> associated)
    {
        var pieces = new HashSet<string>(designKeys, StringComparer.OrdinalIgnoreCase);
        foreach (var dir in associated)
            if (modKeys.TryGetValue(dir, out var own))
                pieces.ExceptWith(own);
        if (pieces.Count == 0)
            return null;
        (Guid Id, int Score) best = (Guid.Empty, 0);
        var tie = false;
        foreach (var (id, enabled) in collections)
        {
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in enabled)
                if (modKeys.TryGetValue(dir, out var keys))
                    foreach (var k in keys)
                        if (pieces.Contains(k))
                            covered.Add(k);
            if (covered.Count > best.Score)
            {
                best = (id, covered.Count);
                tie = false;
            }
            else if (covered.Count == best.Score && covered.Count > 0)
            {
                tie = true;
            }
        }
        return best.Score == 0 || tie ? null : (best.Id, best.Score, pieces.Count);
    }
}
