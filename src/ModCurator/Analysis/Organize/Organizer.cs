using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>
/// Decides where each mod should live. With "use my folders" it reuses the folders the user already has for each type
/// of content (learnt from what is inside them) and only falls back to the suggested layout, creating those folders,
/// for types the user has no folder for. It never moves archived mods or mods the user excluded.
/// </summary>
public static class Organizer
{
    public static bool InArchive(string folder, Configuration cfg) =>
        cfg.ArchiveFolder.Length > 0 && (folder.Equals(cfg.ArchiveFolder, StringComparison.OrdinalIgnoreCase)
                                         || folder.StartsWith(cfg.ArchiveFolder + "/", StringComparison.OrdinalIgnoreCase));

    public static string NeverMoveKey(string dir) => "organize|" + dir;

    private static string? Race(ModFiles f) => GamePaths.IsRaceSpecific(f.Kind) && f.Races.Count == 1 ? f.Races.First() : null;

    public static FolderMap Learn(PenumbraState p, Configuration cfg)
    {
        var map = new FolderMap();
        var byFolder = new Dictionary<string, List<ModEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in p.Mods)
        {
            map.Paths.Add(m.Path);
            if (m.Folder.Length == 0)
                continue;
            var parts = m.Folder.Split('/');
            for (var i = 1; i <= parts.Length; i++)
                map.Existing.Add(string.Join('/', parts.Take(i)));
            if (InArchive(m.Folder, cfg))
                continue;
            if (!byFolder.TryGetValue(m.Folder, out var l))
                byFolder[m.Folder] = l = new List<ModEntry>();
            l.Add(m);
        }

        var homeScore = new Dictionary<string, int>(StringComparer.Ordinal);
        var raceScore = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (folder, mods) in byFolder)
        {
            var keyed = mods.Select(m => (Mod: m, Key: FolderScheme.Key(m.Files))).Where(x => x.Key != null).ToList();
            if (keyed.Count == 0)
                continue;
            var top = keyed.GroupBy(x => x.Key!).OrderByDescending(g => g.Count()).First();
            if (top.Count() < 2 || top.Count() * 100 < keyed.Count * 60)
                continue;
            map.FolderKey[folder] = top.Key;
            Consider(map.Home, homeScore, top.Key, folder, top.Count());
            foreach (var race in top.GroupBy(x => Race(x.Mod.Files)).Where(g => g.Key != null))
                if (race.Count() * 100 >= top.Count() * 80)
                    Consider(map.RaceHome, raceScore, $"{top.Key}|{race.Key}", folder, race.Count());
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

    /// <summary>Folder a mod belongs in, or null when its content is unclear.</summary>
    public static string? Target(ModFiles f, FolderMap map, Configuration cfg, bool useMine)
    {
        if (FolderScheme.Key(f) is not { } key)
            return null;
        if (!useMine)
            return FolderScheme.Suggest(cfg, f);
        var race = Race(f);
        if (race != null && map.RaceHome.TryGetValue($"{key}|{race}", out var rh))
            return rh;
        if (key == "Emote" && !map.Home.ContainsKey(key))
        {
            // No emote folder yet: put them under the user's folder for that kind of content (e.g. Animations/Emotes, VFX/Emotes).
            var kindKey = f.Kind.ToString();
            if (map.Home.TryGetValue(kindKey, out var kindHome))
                return $"{kindHome}/Emotes";
            if (map.Home.TryGetValue("Animation", out var animHome))
                return $"{animHome}/Emotes";
        }
        if (map.Home.TryGetValue(key, out var home))
        {
            // The user's folder for this type is really for one race (e.g. Viera hair): don't put another race's mods in it.
            if (race != null && map.RaceHome.Any(kv => kv.Value.Equals(home, StringComparison.OrdinalIgnoreCase) && kv.Key != $"{key}|{race}"))
                return $"{FolderScheme.Name(cfg, key)}/{GamePaths.RaceFolder(race)}";
            return cfg.RaceSubfolders && race != null ? $"{home}/{GamePaths.RaceFolder(race)}" : home;
        }
        return FolderScheme.Suggest(cfg, f);
    }

    /// <summary>True when a folder (or one of its parents) is one of the user's folders for that type.</summary>
    private static bool FolderIsFor(string folder, string key, FolderMap map)
    {
        for (var f = folder; f.Length > 0; f = f.LastIndexOf('/') is var i and > 0 ? f[..i] : string.Empty)
            if (map.FolderKey.TryGetValue(f, out var k))
                return k == key;
        return false;
    }

    /// <summary>Family (see FolderScheme.Family) of the closest folder, itself or a parent, whose type is known.</summary>
    private static string? FolderFamily(string folder, FolderMap map, Configuration cfg)
    {
        for (var f = folder; f.Length > 0; f = f.LastIndexOf('/') is var i and > 0 ? f[..i] : string.Empty)
        {
            if (map.FolderKey.TryGetValue(f, out var k))
                return FolderScheme.Family(k);
            if (NamedFor(f, cfg) is { } named)
                return FolderScheme.Family(named);
        }
        return null;
    }

    /// <summary>
    /// For a gear mod inside a folder split by piece (a parent with at least two of Head, Body, Hands, Legs, Feet,
    /// Outfits… as subfolders): the right sibling folder when it is in the wrong one, else null.
    /// </summary>
    private static string? WrongPieceFolder(ModEntry m, FolderMap map)
    {
        var folder = m.Folder;
        var cut = folder.LastIndexOf('/');
        if (cut <= 0)
            return null;
        var leaf = folder[(cut + 1)..];
        var parent = folder[..cut];
        if (!Splitter.GearFolders.Contains(leaf) || FolderScheme.Key(m.Files) is not { } key || FolderScheme.Family(key) != "Gear")
            return null;
        var siblings = map.Existing.Count(e => e.Length > parent.Length + 1 && e.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase)
                                               && !e[(parent.Length + 1)..].Contains('/') && Splitter.GearFolders.Contains(e[(parent.Length + 1)..]));
        if (siblings < 2)
            return null;
        var wanted = Splitter.TypeName(m.Files, Splitter.IsAccessoryFolder(leaf));
        if (wanted == null || wanted.Equals(leaf, StringComparison.OrdinalIgnoreCase))
            return null;
        // Reuse the existing spelling of the sibling folder if there is one.
        var existing = map.Existing.FirstOrDefault(e => e.Equals($"{parent}/{wanted}", StringComparison.OrdinalIgnoreCase));
        return existing ?? $"{parent}/{wanted}";
    }

    /// <summary>
    /// For a mod directly inside a folder: the one subfolder meant for its type, if there is exactly one. A subfolder
    /// is meant for a type when most mods inside it are of that type (learnt), or when it has the piece/type name
    /// the splitter uses (Body, Feet, Outfits, Earrings…). Race subfolders of another race are skipped.
    /// </summary>
    private static string? SubfolderFor(ModEntry m, string key, FolderMap map)
    {
        var folder = m.Folder;
        if (folder.Length == 0)
            return null;
        var typeName = Splitter.TypeName(m.Files);
        var detailName = Splitter.TypeName(m.Files, true);
        var race = Race(m.Files);
        var children = map.Existing.Where(e => e.Length > folder.Length + 1 && e.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
                                               && !e[(folder.Length + 1)..].Contains('/')).ToList();
        var matches = children.Where(c =>
        {
            var leaf = c[(folder.Length + 1)..];
            if (map.FolderKey.TryGetValue(c, out var k) && k == key)
            {
                // A race folder (learnt from its mods) only takes mods of that race.
                var raceOf = map.RaceHome.FirstOrDefault(kv => kv.Value.Equals(c, StringComparison.OrdinalIgnoreCase)).Key;
                return raceOf == null || race != null && raceOf == $"{key}|{race}";
            }
            return typeName != null && Splitter.GearFolders.Contains(leaf)
                   && (leaf.Equals(typeName, StringComparison.OrdinalIgnoreCase) || leaf.Equals(detailName, StringComparison.OrdinalIgnoreCase));
        }).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>Scheme key a folder is named after (e.g. "Hair", "Gear/Body"), or null.</summary>
    private static string? NamedFor(string folder, Configuration cfg)
    {
        foreach (var (key, _) in FolderScheme.Folders)
        {
            var name = FolderScheme.Name(cfg, key);
            if (folder.Equals(name, StringComparison.OrdinalIgnoreCase))
                return key;
        }
        return null;
    }

    public static OrganizePlan Plan(PenumbraState p, Configuration cfg, OrganizeScope scope, bool useMine)
    {
        var plan = new OrganizePlan { Map = Learn(p, cfg) };
        var map = plan.Map;
        var taken = new Dictionary<string, PlannedMove>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in p.Mods)
        {
            if (InArchive(m.Folder, cfg) || cfg.Ignored.Contains(NeverMoveKey(m.Dir)) || !m.Files.MetaFound || m.Files.IsEmpty)
                continue;
            var key = FolderScheme.Key(m.Files);
            var target = Target(m.Files, map, cfg, useMine);
            if (key == null || target == null)
            {
                plan.Unclear.Add(m);
                continue;
            }

            string? reason = null;
            var folder = m.Folder;
            if (scope >= OrganizeScope.Misplaced && WrongPieceFolder(m, map) is { } sibling)
            {
                // Inside a split gear folder (Head, Body, Legs, Outfits…) but in the subfolder of another piece.
                target = sibling;
                reason = T("In the subfolder of another piece", "En la subcarpeta de otra pieza");
            }
            else if (scope >= OrganizeScope.Misplaced && SubfolderFor(m, key, map) is { } child)
            {
                // Loose in a folder that already has a subfolder for exactly this type (whatever the folder's size).
                target = child;
                reason = T("Next to the subfolder for its type", "Junto a la subcarpeta de su tipo");
            }
            else if (folder.Length == 0)
            {
                reason = T("In the root", "En la raíz");
            }
            else if (folder.Equals(target, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(target + "/", StringComparison.OrdinalIgnoreCase)
                     || FolderIsFor(folder, key, map))
            {
                // Already in a folder for its type: respect the user's own subdivisions.
            }
            else if (scope >= OrganizeScope.Misplaced && FolderFamily(folder, map, cfg) is { } family
                     && !FolderScheme.Families(m.Files).Contains(family))
            {
                reason = T("In a folder for another type", "En una carpeta de otro tipo");
            }
            else if (scope == OrganizeScope.Everything && !map.FolderKey.ContainsKey(folder))
            {
                reason = T("In a mixed folder", "En una carpeta mezclada");
            }

            if (reason == null)
            {
                plan.Kept++;
                continue;
            }
            var move = new PlannedMove
            {
                Mod = m,
                To = target,
                Reason = reason,
                NewFolder = !map.Existing.Contains(target),
            };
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
            return c != 0 ? c : string.Compare(a.Mod.Name, b.Mod.Name, StringComparison.OrdinalIgnoreCase);
        });
        return plan;
    }
}
