using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;

namespace ModCurator.Analysis;

/// <summary>
/// The suggested folder layout for Penumbra: one top folder per type of content, with sub-folders where a type is
/// big (gear by slot). English names, like Penumbra's own interface and most mod pages. Every name can be changed in
/// the settings.
/// </summary>
public static class FolderScheme
{
    public static readonly (string Key, string Default)[] Folders =
    {
        ("Body", "Body"),
        ("Ears", "Body/Ears"),
        ("Tail", "Body/Tails"),
        ("Skeleton", "Body/Skeleton & Physics"),
        ("Scaling", "Body/Scaling"),
        ("Face", "Face"),
        ("FaceSculpt", "Face/Sculpts"),
        ("FaceAll", "Face/All races"),
        ("Eyes", "Face/Eyes"),
        ("FacePaint", "Face/Face Paint"),
        ("Hair", "Hair"),
        ("GearHead", "Gear/Head"),
        ("GearBody", "Gear/Body"),
        ("GearHands", "Gear/Hands"),
        ("GearLegs", "Gear/Legs"),
        ("GearFeet", "Gear/Feet"),
        ("Outfit", "Gear/Outfits"),
        ("GearPack", "Gear/Refits & Packs"),
        ("Accessory", "Accessories"),
        ("Weapon", "Weapons"),
        ("Animation", "Animations"),
        ("Emote", "Animations/Emotes"),
        ("Vfx", "VFX"),
        ("VfxSkill", "VFX/Skills"),
        ("VfxTeleport", "VFX/Teleport"),
        ("VfxSwap", "VFX/Class swaps"),
        ("Sound", "Sound"),
        ("Ui", "UI"),
        ("World", "World"),
        ("Creature", "Mounts & Minions"),
        ("Shader", "Shaders"),
        ("Pack", "Packs"),
    };

    /// <summary>Different equipment/accessory models from which a gear mod is a refit or texture pack.</summary>
    public const int PackItems = 6;

    public static string Name(Configuration cfg, string key)
    {
        if (cfg.FolderNames.TryGetValue(key, out var custom) && !string.IsNullOrWhiteSpace(custom))
            return custom.Trim().Trim('/');
        return Folders.First(f => f.Key == key).Default;
    }

    /// <summary>Scheme key for a mod, or null when its content is unclear.</summary>
    public static string? Key(ModFiles f)
    {
        // Many different items (refits of a whole wardrobe for a body, texture upscales): a pack, not an outfit.
        if (f.Items >= PackItems && (GamePaths.IsGear(f.Kind) || f.Kind is ContentKind.Accessory or ContentKind.Weapon))
            return "GearPack";
        // Two or more pieces of equipment (e.g. halter + bottoms, coat + trousers + boots, top + necklace) is a set.
        var gearMod = GamePaths.IsGear(f.Kind) || f.Kind == ContentKind.Accessory;
        if (gearMod && f.GearSlots.Count >= 1 && f.Pieces >= 2 || f.Kinds.Count(GamePaths.IsGear) >= 3)
            return "Outfit";
        // Animations, effects and sounds go together (an emote with its effect and sound is not a pack).
        var tops = f.Kinds.Select(Top).Distinct().Count();
        if (tops >= 3)
            return "Pack";
        if (f.Emote && f.Kind is ContentKind.Animation or ContentKind.Vfx or ContentKind.Sound)
            return "Emote";
        // Effects of a job's skills, teleports and class swaps each get their own folder under VFX.
        switch (Jobs.Role(f))
        {
            case VfxRole.Skill: return "VfxSkill";
            case VfxRole.Teleport: return "VfxTeleport";
            case VfxRole.Swap: return "VfxSwap";
        }
        // Face sculpts (new face models) and face textures (makeup, skin) are kept apart, as most people do.
        if (f.Kind == ContentKind.Face && f.FaceModels)
            return "FaceSculpt";
        // Face textures for every race (teeth, Faces+-style improvements): not one race's makeup.
        if (f.Kind == ContentKind.Face && f.Races.Select(RaceFamilies.Of).Where(x => x != null).Distinct().Count() >= 3)
            return "FaceAll";
        return f.Kind switch
        {
            ContentKind.Unknown => f.AllPaths.Count == 0 && f.AllManipulations.Contains("Rsp") ? "Scaling" : null,
            _ => f.Kind.ToString(),
        };
    }

    /// <summary>Suggested folder for a mod, or null.</summary>
    public static string? Suggest(Configuration cfg, ModFiles f)
    {
        if (Key(f) is not { } key)
            return null;
        var folder = Name(cfg, key);
        if (cfg.RaceSubfolders && GamePaths.IsRaceSpecific(f.Kind) && f.Races.Count == 1)
            folder += "/" + GamePaths.RaceFolder(f.Races.First());
        return folder;
    }

    /// <summary>
    /// Broad family of a scheme key: Character (body, face, hair…), Gear, Performance (animations, emotes, effects,
    /// sounds) or the key itself. A mod is only "in a folder of another type" when the families differ, so an emote
    /// effect in an emotes folder or face scales in a body folder stay where the user put them.
    /// </summary>
    public static string Family(string key) => key switch
    {
        "Body" or "Ears" or "Tail" or "Skeleton" or "Scaling" or "Face" or "FaceSculpt" or "FaceAll" or "Eyes" or "FacePaint" or "Hair" => "Character",
        "GearHead" or "GearBody" or "GearHands" or "GearLegs" or "GearFeet" or "Outfit" or "GearPack" or "Accessory" or "Weapon" => "Gear",
        "Animation" or "Emote" or "Vfx" or "VfxSkill" or "VfxTeleport" or "VfxSwap" or "Sound" => "Performance",
        _ => key,
    };

    /// <summary>Keys of the effects folders (general VFX and its subfolders): a mod in the one of another of these is misplaced.</summary>
    public static bool IsVfxKey(string? key) => key is "Vfx" or "VfxSkill" or "VfxTeleport" or "VfxSwap";

    /// <summary>Families of everything a mod changes (its main type and every kind that is at least 15 % of it).</summary>
    public static HashSet<string> Families(ModFiles f)
    {
        var set = f.Kinds.Where(k => k != ContentKind.Unknown).Select(k => Family(k.ToString())).ToHashSet();
        if (f.Pieces > 0)
            set.Add("Gear");
        if (Key(f) is { } key)
            set.Add(Family(key));
        return set;
    }

    private static string Top(ContentKind k) => k switch
    {
        ContentKind.Animation or ContentKind.Vfx or ContentKind.Sound => "Performance",
        ContentKind.Body or ContentKind.Ears or ContentKind.Tail or ContentKind.Skeleton => "Body",
        ContentKind.Face or ContentKind.Eyes or ContentKind.FacePaint => "Face",
        _ when GamePaths.IsGear(k) => "Gear",
        _ => k.ToString(),
    };
}
