using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>A design Mod Curator proposes to move to another folder of Glamourer's design list.</summary>
public sealed class PlannedDesignMove
{
    public required DesignEntry Design;
    /// <summary>Target folder ("" for the root).</summary>
    public required string To;
    public required string Reason;
    public bool NewFolder;
    /// <summary>Another design already has this name in the target folder.</summary>
    public bool Clash;
    public string ToPath => To.Length == 0 ? Design.Leaf : $"{To}/{Design.Leaf}";
}

/// <summary>Where every design should go, and what the user's design folders are used for.</summary>
public sealed class DesignPlan
{
    public readonly List<PlannedDesignMove> Moves = new();
    /// <summary>Designs whose type is unclear (they apply nothing Mod Curator can read).</summary>
    public int Unclear;
    public int Kept;
    /// <summary>Designs of each type (key from <see cref="DesignOrganizer.Key"/>).</summary>
    public readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);
    /// <summary>Folder each type goes to, and whether it was learnt from the user's folders (else a default).</summary>
    public readonly Dictionary<string, (string Folder, bool Learnt)> Homes = new(StringComparer.Ordinal);
    /// <summary>Race family → folder learnt for that race's (or character's) appearance designs.</summary>
    public readonly SortedDictionary<string, string> RaceHomes = new(StringComparer.Ordinal);
}

/// <summary>
/// Organizes Glamourer designs the way <see cref="Organizer"/> does for mods: it learns what each of the user's
/// folders holds (outfits, appearance, full looks, hair, or the designs of one race / character) and puts designs in
/// the root, or appearance designs in another race's folder, where they fit. Only when the user has no folder for a
/// type it proposes a default one.
/// </summary>
public static class DesignOrganizer
{
    public static readonly (string Key, string Default)[] Folders =
    {
        ("Outfit", "Outfits"),
        ("Appearance", "Appearance"),
        ("Look", "Full looks"),
        ("Hair", "Hair"),
        ("Mods", "Mod sets"),
    };

    /// <summary>
    /// Type of a design from what it applies: Outfit (only equipment), Hair (only hair), Appearance (only appearance),
    /// Look (both), Mods (only mod associations), or null when it applies nothing readable.
    /// </summary>
    public static string? Key(DesignEntry d)
    {
        if (!d.DataRead)
            return null;
        if (d.GearSlots > 0 && d.CustomizeValues > 0)
            return "Look";
        if (d.GearSlots > 0)
            return "Outfit";
        if (d.CustomizeValues > 0)
            return d.HairOnly ? "Hair" : "Appearance";
        return d.Mods.Count > 0 ? "Mods" : null;
    }

    public static string KeyName(string key) => key switch
    {
        "Outfit" => T("Outfit (equipment only)", "Ropa (solo equipo)"),
        "Appearance" => T("Appearance only", "Solo apariencia"),
        "Look" => T("Full look (appearance + equipment)", "Look completo (apariencia + equipo)"),
        "Hair" => T("Hair only", "Solo pelo"),
        "Mods" => T("Mod associations only", "Solo mods asociados"),
        _ => key,
    };

    /// <summary>Whose design it is, as race and gender ("Au Ra F"), for designs that change the appearance; else null.</summary>
    public static string? Character(DesignEntry d) =>
        d.RaceCode is { } code && Key(d) is "Appearance" or "Look" or "Hair" && RaceFamilies.Of(code) is { } family
            ? $"{family} {RaceFamilies.Gender(code)}"
            : null;

    private static string? Family(DesignEntry d) => Character(d);

    /// <summary>The character a folder's name stands for ("Female Au'Ra" → "Au Ra F"), when it names one race and gender.</summary>
    private static string? NamedCharacter(string folder)
    {
        var name = folder.LastIndexOf('/') is var i and >= 0 ? folder[(i + 1)..] : folder;
        return RaceFamilies.Parse(name) is ({ } family, { } gender) && family != RaceFamilies.Multi ? $"{family} {gender}" : null;
    }

    private sealed class Learnt
    {
        public readonly HashSet<string> Existing = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> FolderKey = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Home = new(StringComparer.Ordinal);
        /// <summary>Race family → the folder that holds (nearly) only that race's appearance designs (a character's folder).</summary>
        public readonly Dictionary<string, string> RaceHome = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> FolderRace = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Paths = new(StringComparer.OrdinalIgnoreCase);
    }

    private static Learnt Learn(GlamourerState g)
    {
        var map = new Learnt();
        var homeScore = new Dictionary<string, int>(StringComparer.Ordinal);
        var raceScore = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in g.Designs)
        {
            map.Paths.Add(d.Path);
            var parts = d.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 1; i <= parts.Length; i++)
                map.Existing.Add(string.Join('/', parts.Take(i)));
        }
        // Character folders first: a folder whose designs (subfolders included) are nearly all of one race and gender,
        // or whose name says so ("Female Au'Ra", "Male Viera"). The highest such folder is that character's home.
        foreach (var folder in map.Existing)
        {
            var prefix = folder + "/";
            var raced = g.Designs.Where(d => d.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) || d.Folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(Family).Where(f => f != null).ToList();
            var top = raced.GroupBy(f => f!).OrderByDescending(x => x.Count()).FirstOrDefault();
            string? race = null;
            if (NamedCharacter(folder) is { } named && (top == null || top.Key == named || top.Count() * 100 < raced.Count * 50))
                race = named;
            else if (top != null && raced.Count >= 2 && top.Count() * 100 >= raced.Count * 80)
                race = top.Key;
            if (race == null)
                continue;
            map.FolderRace[folder] = race;
            var depth = folder.Count(c => c == '/');
            if (!map.RaceHome.TryGetValue(race, out var home) || depth < home.Count(c => c == '/')
                || depth == home.Count(c => c == '/') && (top?.Count() ?? 0) > raceScore.GetValueOrDefault(race))
            {
                map.RaceHome[race] = folder;
                raceScore[race] = top?.Count() ?? 0;
            }
        }

        // Folders for each type of design. Folders inside a character's folder are that character's, not the general ones.
        foreach (var grp in g.Designs.Where(d => d.Folder.Length > 0).GroupBy(d => d.Folder, StringComparer.OrdinalIgnoreCase))
        {
            var keyed = grp.Select(d => (D: d, Key: Key(d))).Where(x => x.Key != null).ToList();
            if (keyed.Count < 2)
                continue;
            var top = keyed.GroupBy(x => x.Key!).OrderByDescending(x => x.Count()).First();
            if (top.Count() * 100 >= keyed.Count * 60)
            {
                map.FolderKey[grp.Key] = top.Key;
                if (RaceOf(grp.Key, map) == null)
                    Consider(map.Home, homeScore, top.Key, grp.Key, top.Count());
            }
        }
        return map;
    }

    private static void Consider(Dictionary<string, string> homes, Dictionary<string, int> scores, string key, string folder, int score)
    {
        if (!scores.TryGetValue(key, out var best) || score > best || score == best && folder.Length < homes[key].Length)
        {
            scores[key] = score;
            homes[key] = folder;
        }
    }

    /// <summary>Race folder of a folder or of one of its parents, if learnt.</summary>
    private static string? RaceOf(string folder, Learnt map)
    {
        for (var f = folder; f.Length > 0; f = f.LastIndexOf('/') is var i and > 0 ? f[..i] : string.Empty)
            if (map.FolderRace.TryGetValue(f, out var r))
                return r;
        return null;
    }

    private static string Target(DesignEntry d, string key, Learnt map, Configuration cfg)
    {
        // Appearance of one race: that race's (character's) folder first, so a character's looks stay together.
        if (Family(d) is { } family && map.RaceHome.TryGetValue(family, out var raceHome))
            return raceHome;
        return map.Home.TryGetValue(key, out var home) ? home : DefaultFolder(key, cfg);
    }

    /// <summary>Folder for a type the user has no folder for: the name chosen in the settings, or the default.</summary>
    public static string DefaultFolder(string key, Configuration cfg) =>
        cfg.DesignFolderNames.TryGetValue(key, out var custom) && !string.IsNullOrWhiteSpace(custom)
            ? custom.Trim().Trim('/')
            : Folders.First(x => x.Key == key).Default;

    public static DesignPlan Plan(GlamourerState g, Configuration cfg)
    {
        var plan = new DesignPlan();
        var map = Learn(g);
        foreach (var (key, _) in Folders)
            plan.Homes[key] = map.Home.TryGetValue(key, out var learnt) ? (learnt, true) : (DefaultFolder(key, cfg), false);
        foreach (var (race, folder) in map.RaceHome)
            plan.RaceHomes[race] = folder;
        foreach (var d in g.Designs)
            if (Key(d) is { } k)
                plan.Counts[k] = plan.Counts.GetValueOrDefault(k) + 1;
        var taken = new Dictionary<string, PlannedDesignMove>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in g.Designs)
        {
            if (cfg.Ignored.Contains(NeverMoveKey(d.Id)))
                continue;
            // A folder linked to a Penumbra collection was arranged by hand (its pictures use that collection).
            if (CollectionLinks.For(d.Folder, cfg.FolderCollections) != null)
            {
                plan.Kept++;
                continue;
            }
            if (Key(d) is not { } key)
            {
                plan.Unclear++;
                continue;
            }
            var target = Target(d, key, map, cfg);
            string? reason = null;
            if (d.Folder.Length == 0)
                reason = T("In the root", "En la raíz");
            // Only designs that apply their race: one merely made on another character may well belong where it is.
            else if (d.RaceApplied && Family(d) is { } family && RaceOf(d.Folder, map) is { } folderRace && folderRace != family
                     && !d.Folder.Equals(target, StringComparison.OrdinalIgnoreCase) && map.RaceHome.ContainsKey(family))
                reason = TF("In the folder of another race ({0})", "En la carpeta de otra raza ({0})", folderRace);
            if (reason == null || d.Folder.Equals(target, StringComparison.OrdinalIgnoreCase))
            {
                plan.Kept++;
                continue;
            }
            var move = new PlannedDesignMove { Design = d, To = target, Reason = reason, NewFolder = !map.Existing.Contains(target) };
            if (map.Paths.Contains(move.ToPath))
                move.Clash = true;
            if (taken.TryGetValue(move.ToPath, out var first))
                first.Clash = move.Clash = true;
            else
                taken[move.ToPath] = move;
            plan.Moves.Add(move);
        }
        plan.Moves.Sort((a, b) =>
        {
            var c = string.Compare(a.To, b.To, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.Compare(a.Design.Name, b.Design.Name, StringComparison.OrdinalIgnoreCase);
        });
        return plan;
    }

    public static string NeverMoveKey(Guid id) => "dorganize|" + id;
}
