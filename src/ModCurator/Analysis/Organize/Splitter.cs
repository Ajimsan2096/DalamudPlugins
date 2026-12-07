using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>
/// Splits a folder with too many mods into subfolders: by gear slot (head, body, hands, legs, feet, accessories,
/// outfits…) or by type, and by race when everything inside is the same type. Existing subfolders are reused, and a
/// subfolder is only proposed when at least 2 mods would go into it; the rest stay where they are.
/// </summary>
public static class Splitter
{
    public const int MinPerSubfolder = 2;

    /// <summary>Subfolder names used for equipment, so a mod in the wrong one can be spotted later.</summary>
    public static readonly HashSet<string> GearFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Head", "Body", "Hands", "Legs", "Feet", "Accessories", "Outfits", "Weapons", "Refits & Packs", "Earrings", "Necklaces", "Bracelets", "Rings", "Accessory sets",
    };

    public static bool IsAccessoryFolder(string name) =>
        name is "Earrings" or "Necklaces" or "Bracelets" or "Rings" or "Accessory sets";

    /// <summary>
    /// English subfolder name for a mod's type, or null when its type is unclear. Equipment goes by the pieces it
    /// changes: one piece → that piece, two or more → Outfits. With <paramref name="accessoryDetail"/>, accessories
    /// are split by piece too (inside an accessories folder).
    /// </summary>
    public static string? TypeName(ModFiles f, bool accessoryDetail = false)
    {
        if (!f.MetaFound || f.IsEmpty)
            return null;
        var key = FolderScheme.Key(f);
        if (key == "Outfit")
            return f.GearSlots.Count == 0 ? "Accessory sets" : "Outfits";
        if (key == "Pack")
            return "Packs";
        if (key == "GearPack")
            return "Refits & Packs";
        if (key == "FaceSculpt")
            return "Sculpts";
        if (key == "FaceAll")
            return "Face textures";
        if (key is "VfxSkill" or "VfxTeleport" or "VfxSwap")
            return key switch { "VfxSkill" => "Skills", "VfxTeleport" => "Teleport", _ => "Class swaps" };
        if (f.Kind == ContentKind.Accessory && accessoryDetail)
            return f.AccessorySlots.Count switch
            {
                0 => null,
                1 => f.AccessorySlots.First() switch { "Earrings" => "Earrings", "Necklace" => "Necklaces", "Bracelets" => "Bracelets", _ => "Rings" },
                _ => "Accessory sets",
            };
        return f.Kind switch
        {
            ContentKind.GearHead => "Head",
            ContentKind.GearBody => "Body",
            ContentKind.GearHands => "Hands",
            ContentKind.GearLegs => "Legs",
            ContentKind.GearFeet => "Feet",
            ContentKind.Accessory => "Accessories",
            ContentKind.Weapon => "Weapons",
            ContentKind.Body => "Body mods",
            ContentKind.Face => "Faces",
            ContentKind.Eyes => "Eyes",
            ContentKind.FacePaint => "Face paint",
            ContentKind.Hair => "Hair",
            ContentKind.Ears => "Ears",
            ContentKind.Tail => "Tails",
            ContentKind.Skeleton => "Skeleton",
            ContentKind.Animation => f.Emote ? "Emotes" : "Animations",
            ContentKind.Vfx => f.Emote ? "Emotes" : "VFX",
            ContentKind.Sound => "Sound",
            ContentKind.Ui => "UI",
            ContentKind.World => "World",
            ContentKind.Creature => "Mounts & Minions",
            ContentKind.Shader => "Shaders",
            _ => null,
        };
    }

    /// <summary>Race subfolder of a mod when splitting by race: its race family (Miqo'te, Viera…) or "All races".</summary>
    private static string? RaceName(ModFiles f) => RaceFamilies.FolderFor(f);

    /// <summary>The existing subfolder with that name, also when a race folder is written differently ("Aura" for Au Ra).</summary>
    private static string? ExistingName(List<string> existing, string sub)
    {
        if (existing.FirstOrDefault(e => e.Equals(sub, StringComparison.OrdinalIgnoreCase)) is { } same)
            return same;
        return RaceFamilies.Parse(sub) is { } race
            ? existing.FirstOrDefault(e => RaceFamilies.Parse(e) is { } r && r.Family == race.Family && r.Gender == null)
            : null;
    }

    /// <summary>Moves that split <paramref name="folder"/>, or an empty list when no useful split was found.</summary>
    public static List<PlannedMove> Plan(PenumbraState p, string folder, Configuration cfg)
    {
        var inside = p.Mods.Where(m => m.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)
                                       && !cfg.Ignored.Contains(Organizer.NeverMoveKey(m.Dir))).ToList();
        var existing = p.Mods.Select(m => m.Folder)
            .Where(f => f.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
            .Select(f => f[(folder.Length + 1)..].Split('/')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var paths = p.Mods.Select(m => m.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // By type first; if that puts (nearly) everything in one group, split that type by race instead.
        // A folder of accessories is split by piece (earrings, necklaces…).
        var share = Math.Clamp(cfg.SameTypeShare, 50, 100);
        var accessories = inside.Count(m => m.Files.Kind == ContentKind.Accessory) * 100 >= inside.Count * share;
        var byType = inside.Select(m => (Mod: m, Sub: TypeName(m.Files, accessories))).ToList();
        var groups = byType.Where(x => x.Sub != null).GroupBy(x => x.Sub!, StringComparer.OrdinalIgnoreCase).ToList();
        List<(ModEntry Mod, string? Sub)> chosen;
        string reason;
        if (groups.Count >= 2 && groups.Max(g => g.Count()) * 100 < inside.Count * share)
        {
            chosen = byType;
            reason = T("Split by type", "Dividir por tipo");
        }
        else
        {
            chosen = inside.Select(m => (m, RaceName(m.Files))).ToList();
            reason = T("Split by race", "Dividir por raza");
            if (chosen.Where(x => x.Item2 != null).Select(x => x.Item2).Distinct().Count() < 2)
            {
                chosen = byType;
                reason = T("Split by type", "Dividir por tipo");
            }
        }

        var counts = chosen.Where(x => x.Sub != null).GroupBy(x => x.Sub!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var moves = new List<PlannedMove>();
        var taken = new Dictionary<string, PlannedMove>(StringComparer.OrdinalIgnoreCase);
        foreach (var (mod, sub) in chosen)
        {
            if (sub == null || counts[sub] < MinPerSubfolder)
                continue;
            var name = ExistingName(existing, sub) ?? sub;
            var move = new PlannedMove
            {
                Mod = mod,
                To = $"{folder}/{name}",
                Reason = reason,
                NewFolder = !existing.Contains(name, StringComparer.OrdinalIgnoreCase),
            };
            if (paths.Contains(move.ToPath))
                move.Clash = true;
            if (taken.TryGetValue(move.ToPath, out var first))
                first.Clash = move.Clash = true;
            else
                taken[move.ToPath] = move;
            moves.Add(move);
        }
        // Only worth it if at least two subfolders come out of it.
        if (moves.Select(m => m.To).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
            return new List<PlannedMove>();
        moves.Sort((a, b) =>
        {
            var c = string.Compare(a.To, b.To, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.Compare(a.Mod.Leaf, b.Mod.Leaf, StringComparison.OrdinalIgnoreCase);
        });
        return moves;
    }
}
