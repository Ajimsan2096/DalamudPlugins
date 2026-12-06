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
        ("Eyes", "Face/Eyes"),
        ("FacePaint", "Face/Face Paint"),
        ("Hair", "Hair"),
        ("GearHead", "Gear/Head"),
        ("GearBody", "Gear/Body"),
        ("GearHands", "Gear/Hands"),
        ("GearLegs", "Gear/Legs"),
        ("GearFeet", "Gear/Feet"),
        ("Outfit", "Gear/Outfits"),
        ("Accessory", "Accessories"),
        ("Weapon", "Weapons"),
        ("Animation", "Animations"),
        ("Vfx", "VFX"),
        ("Sound", "Sound"),
        ("Ui", "UI"),
        ("World", "World"),
        ("Creature", "Mounts & Minions"),
        ("Shader", "Shaders"),
        ("Pack", "Packs"),
    };

    public static string Name(Configuration cfg, string key)
    {
        if (cfg.FolderNames.TryGetValue(key, out var custom) && !string.IsNullOrWhiteSpace(custom))
            return custom.Trim().Trim('/');
        return Folders.First(f => f.Key == key).Default;
    }

    /// <summary>Top-level folder names of the scheme, to recognise a folder that belongs to a type.</summary>
    public static Dictionary<string, string> TopFolders(Configuration cfg)
    {
        var result = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var (key, _) in Folders)
        {
            var top = Name(cfg, key).Split('/')[0];
            result.TryAdd(top, key);
        }
        return result;
    }

    /// <summary>Scheme key for a mod, or null when its content is unclear.</summary>
    public static string? Key(ModFiles f)
    {
        var gear = f.Kinds.Count(GamePaths.IsGear);
        if (gear >= 3)
            return "Outfit";
        var tops = f.Kinds.Select(Top).Distinct().Count();
        if (tops >= 3)
            return "Pack";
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

    private static string Top(ContentKind k) => k switch
    {
        ContentKind.Body or ContentKind.Ears or ContentKind.Tail or ContentKind.Skeleton => "Body",
        ContentKind.Face or ContentKind.Eyes or ContentKind.FacePaint => "Face",
        _ when GamePaths.IsGear(k) => "Gear",
        _ => k.ToString(),
    };
}
