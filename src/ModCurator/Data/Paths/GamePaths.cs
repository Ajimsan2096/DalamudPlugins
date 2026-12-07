using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using static ModCurator.Text;

namespace ModCurator.Data;

/// <summary>Reads FFXIV game paths: content kind, race code (cXXXX) and legacy (pre-Dawntrail) texture names.</summary>
public static partial class GamePaths
{
    [GeneratedRegex(@"^chara/human/(c\d{4})/obj/(body|face|hair|tail|zear)/", RegexOptions.CultureInvariant)]
    private static partial Regex HumanPart();

    [GeneratedRegex(@"^chara/human/(c\d{4})/", RegexOptions.CultureInvariant)]
    private static partial Regex HumanAny();

    [GeneratedRegex(@"_(met|top|glv|dwn|sho)(_[a-z0-9]+)?\.(mdl|mtrl)$|_(met|top|glv|dwn|sho)_", RegexOptions.CultureInvariant)]
    private static partial Regex GearSlot();

    [GeneratedRegex(@"(^|/)c\d{4}e\d{4}_(met|top|glv|dwn|sho)", RegexOptions.CultureInvariant)]
    private static partial Regex GearSlotStrict();

    /// <summary>Endwalker-era hair texture names (_n / _s / _d / _m). Dawntrail hair uses _norm / _mask.</summary>
    [GeneratedRegex(@"^chara/human/c\d{4}/obj/hair/h\d{4}/texture/.*_(n|s|d|m)\.tex$", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyHairTexture();

    [GeneratedRegex(@"^chara/human/c\d{4}/obj/hair/h\d{4}/texture/.*_(n|s|m)\.tex$", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyHairPair();

    [GeneratedRegex(@"^chara/human/c\d{4}/obj/hair/h\d{4}/texture/.*_(norm|mask)\.tex$", RegexOptions.CultureInvariant)]
    private static partial Regex DawntrailHairTexture();

    /// <summary>Endwalker-era equipment texture names.</summary>
    [GeneratedRegex(@"^chara/(equipment|accessory)/.*_(d|s|m)\.tex$", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyGearTexture();

    [GeneratedRegex(@"^chara/(equipment|accessory)/.*_id\.tex$", RegexOptions.CultureInvariant)]
    private static partial Regex GearIdTexture();

    [GeneratedRegex(@"^(chara|vfx|ui|sound|bg|bgcommon|shader|common|music|cut|exd|game_script)/[^\s]+\.[a-z0-9]{2,5}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GamePathShape();

    /// <summary>True for strings shaped like a game file path (e.g. chara/human/c1701/...mdl).</summary>
    public static bool LooksLikeGamePath(string s) => s.Length > 6 && GamePathShape().IsMatch(s.Replace('\\', '/').Trim());

    public static string Normalize(string path) => path.Replace('\\', '/').Trim().ToLowerInvariant();

    public static ContentKind Classify(string path)
    {
        var p = Normalize(path);
        if (p.EndsWith(".pap") || p.EndsWith(".tmb") || p.Contains("/animation/"))
            return ContentKind.Animation;
        // Head markers (limit cut numbers, target and stack markers…) are part of the interface for most people.
        if (p.StartsWith("vfx/lockon/"))
            return ContentKind.Ui;
        if (p.EndsWith(".avfx") || p.EndsWith(".atex") || p.StartsWith("vfx/"))
            return ContentKind.Vfx;
        if (p.EndsWith(".scd") || p.StartsWith("sound/"))
            return ContentKind.Sound;
        if (p.StartsWith("ui/") || p.StartsWith("common/font"))
            return ContentKind.Ui;
        if (p.StartsWith("bg/") || p.StartsWith("bgcommon/"))
            return ContentKind.World;
        if (p.StartsWith("shader/"))
            return ContentKind.Shader;
        if (p.EndsWith(".sklb") || p.EndsWith(".skp") || p.EndsWith(".phyb") || p.EndsWith(".eid") || p.Contains("/skeleton/"))
            return ContentKind.Skeleton;

        var human = HumanPart().Match(p);
        if (human.Success)
            return human.Groups[2].Value switch
            {
                "body" => ContentKind.Body,
                "face" => p.Contains("_iri_") || p.Contains("/iris") ? ContentKind.Eyes : ContentKind.Face,
                "hair" => ContentKind.Hair,
                "tail" => ContentKind.Tail,
                _ => ContentKind.Ears,
            };
        if (p.StartsWith("chara/common/texture/"))
        {
            if (p.Contains("decal_face") || p.Contains("decal_equip"))
                return ContentKind.FacePaint;
            if (p.Contains("eye") || p.Contains("iri"))
                return ContentKind.Eyes;
            return ContentKind.Body; // skin / shared character textures
        }
        if (p.StartsWith("chara/human/"))
            return ContentKind.Body;
        if (p.StartsWith("chara/equipment/"))
        {
            var m = GearSlotStrict().Match(p);
            var slot = m.Success ? m.Groups[2].Value : GearSlot().Match(p) is { Success: true } g ? (g.Groups[1].Success ? g.Groups[1].Value : g.Groups[4].Value) : "";
            return slot switch
            {
                "met" => ContentKind.GearHead,
                "top" => ContentKind.GearBody,
                "glv" => ContentKind.GearHands,
                "dwn" => ContentKind.GearLegs,
                "sho" => ContentKind.GearFeet,
                _ => ContentKind.GearBody, // shared textures of a set: count them as body, the most common piece
            };
        }
        if (p.StartsWith("chara/accessory/"))
            return ContentKind.Accessory;
        if (p.StartsWith("chara/weapon/"))
            return ContentKind.Weapon;
        if (p.StartsWith("chara/monster/") || p.StartsWith("chara/demihuman/"))
            return ContentKind.Creature;
        return ContentKind.Unknown;
    }

    /// <summary>Race code of a race-specific human part (body, face, hair, tail, ears), or null.</summary>
    public static string? HumanRaceCode(string path)
    {
        var m = HumanPart().Match(Normalize(path));
        return m.Success ? m.Groups[1].Value : null;
    }

    [GeneratedRegex(@"/obj/hair/(h\d{4})/", RegexOptions.CultureInvariant)]
    private static partial Regex HairstylePath();

    /// <summary>Hairstyle number of a hair path ("h0101"), or null.</summary>
    public static string? HairstyleOf(string path)
    {
        var m = HairstylePath().Match(Normalize(path));
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Race code of any chara/human path (also skeletons and animations), or null.</summary>
    public static string? AnyHumanRaceCode(string path)
    {
        var m = HumanAny().Match(Normalize(path));
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsLegacyHairTexture(string path) => LegacyHairTexture().IsMatch(Normalize(path));
    public static bool IsDawntrailHairTexture(string path) => DawntrailHairTexture().IsMatch(Normalize(path));

    /// <summary>Role of an Endwalker hair texture in the Dawntrail conversion (mask _s or normal _n), or None.</summary>
    public static HairRole HairTextureRole(string path)
    {
        var m = LegacyHairPair().Match(Normalize(path));
        return !m.Success ? HairRole.None : m.Groups[1].Value == "n" ? HairRole.Normal : HairRole.Mask;
    }

    /// <summary>Game path of a hair texture without its _n/_s ending, to pair a mask with its normal map.</summary>
    public static string HairPairKey(string path)
    {
        var p = Normalize(path);
        return p.Length > 6 ? p[..^6] : p;
    }

    /// <summary>Paths used by emotes: emote animations, timelines and effects (e.g. …/emote/…, emote_…, emt_…).</summary>
    public static bool IsEmotePath(string path)
    {
        var p = Normalize(path);
        return p.Contains("emote") || p.Contains("/emt_") || p.Contains("/emj_");
    }

    [GeneratedRegex(@"_(ear|nek|wrs|rir|ril)(_[a-z0-9]+)?\.(mdl|mtrl|tex)$|_(ear|nek|wrs|rir|ril)_", RegexOptions.CultureInvariant)]
    private static partial Regex AccessorySlotRegex();

    /// <summary>
    /// The equipment piece a file belongs to (head, body, hands, legs, feet), or null when the path doesn't say
    /// (e.g. a texture shared by the whole set). Used to know which pieces a mod changes, whatever the file counts.
    /// </summary>
    public static ContentKind? GearSlotOf(string path)
    {
        var p = Normalize(path);
        if (!p.StartsWith("chara/equipment/"))
            return null;
        var m = GearSlotStrict().Match(p);
        var slot = m.Success ? m.Groups[2].Value : GearSlot().Match(p) is { Success: true } g ? (g.Groups[1].Success ? g.Groups[1].Value : g.Groups[4].Value) : "";
        return slot switch
        {
            "met" => ContentKind.GearHead,
            "top" => ContentKind.GearBody,
            "glv" => ContentKind.GearHands,
            "dwn" => ContentKind.GearLegs,
            "sho" => ContentKind.GearFeet,
            _ => null,
        };
    }

    /// <summary>Accessory piece of a file: Earrings, Necklace, Bracelets or Ring; null if not an accessory or unknown.</summary>
    public static string? AccessorySlotOf(string path)
    {
        var p = Normalize(path);
        if (!p.StartsWith("chara/accessory/"))
            return null;
        var m = AccessorySlotRegex().Match(p);
        if (!m.Success)
            return null;
        return (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[4].Value) switch
        {
            "ear" => "Earrings",
            "nek" => "Necklace",
            "wrs" => "Bracelets",
            _ => "Ring",
        };
    }

    public static string AccessoryName(string slot) => slot switch
    {
        "Earrings" => T("Earrings", "Pendientes"),
        "Necklace" => T("Necklace", "Collar"),
        "Bracelets" => T("Bracelets", "Pulseras"),
        _ => T("Ring", "Anillo"),
    };

    /// <summary>What a mod changes, piece by piece for gear: "Gear: body, Gear: legs, Earrings, Hair".</summary>
    public static string Describe(ModFiles f)
    {
        var parts = new List<string>();
        foreach (var k in new[] { ContentKind.GearHead, ContentKind.GearBody, ContentKind.GearHands, ContentKind.GearLegs, ContentKind.GearFeet })
            if (f.GearSlots.Contains(k))
                parts.Add(KindName(k));
        foreach (var a in new[] { "Earrings", "Necklace", "Bracelets", "Ring" })
            if (f.AccessorySlots.Contains(a))
                parts.Add(AccessoryName(a));
        foreach (var k in f.Kinds)
            if (!IsGear(k) && !(k == ContentKind.Accessory && f.AccessorySlots.Count > 0))
                parts.Add(KindName(k));
        if (parts.Count == 0)
            return T("nothing recognisable", "nada reconocible");
        switch (Jobs.Role(f))
        {
            case VfxRole.Skill:
                var jobs = Jobs.Find(f.Name);
                parts.Add(jobs.Count > 0 ? TF("skills of {0}", "skills de {0}", string.Join(", ", jobs)) : T("skills", "skills"));
                break;
            case VfxRole.Teleport:
                parts.Add(T("teleport", "teletransporte"));
                break;
            case VfxRole.Swap:
                parts.Add(T("class swap", "class swap"));
                break;
        }
        var text = string.Join(", ", parts);
        // Race-specific parts: which races (and hairstyles) the mod really changes.
        if (f.Races.Count > 0 && f.Kinds.Any(IsRaceSpecific))
        {
            var races = f.Races.OrderBy(r => r, StringComparer.Ordinal).Select(RaceName).ToList();
            var list = races.Count > 4 ? string.Join(", ", races.Take(4)) + $" +{races.Count - 4}" : string.Join(", ", races);
            var styles = f.Hairstyles.Count switch
            {
                0 => string.Empty,
                <= 3 => " · " + string.Join(", ", f.Hairstyles),
                _ => " · " + TF("{0} hairstyles", "{0} peinados", f.Hairstyles.Count),
            };
            text += $" ({list}{styles})";
        }
        return text;
    }

    public static bool IsLegacyGearTexture(string path) => LegacyGearTexture().IsMatch(Normalize(path));
    public static bool IsGearIdTexture(string path) => GearIdTexture().IsMatch(Normalize(path));

    public static bool IsGear(ContentKind k) => k is >= ContentKind.GearHead and <= ContentKind.GearFeet;

    public static bool IsRaceSpecific(ContentKind k) => k is ContentKind.Body or ContentKind.Face or ContentKind.Eyes or ContentKind.Hair
        or ContentKind.Ears or ContentKind.Tail;

    // ------------------------------------------------------------------ races

    private static readonly Dictionary<string, (string En, string Es)> Races = new()
    {
        ["c0101"] = ("Hyur Midlander ♂", "Hyur Midlander ♂"), ["c0201"] = ("Hyur Midlander ♀", "Hyur Midlander ♀"),
        ["c0301"] = ("Hyur Highlander ♂", "Hyur Highlander ♂"), ["c0401"] = ("Hyur Highlander ♀", "Hyur Highlander ♀"),
        ["c0501"] = ("Elezen ♂", "Elezen ♂"), ["c0601"] = ("Elezen ♀", "Elezen ♀"),
        ["c0701"] = ("Miqo'te ♂", "Miqo'te ♂"), ["c0801"] = ("Miqo'te ♀", "Miqo'te ♀"),
        ["c0901"] = ("Roegadyn ♂", "Roegadyn ♂"), ["c1001"] = ("Roegadyn ♀", "Roegadyn ♀"),
        ["c1101"] = ("Lalafell ♂", "Lalafell ♂"), ["c1201"] = ("Lalafell ♀", "Lalafell ♀"),
        ["c1301"] = ("Au Ra ♂", "Au Ra ♂"), ["c1401"] = ("Au Ra ♀", "Au Ra ♀"),
        ["c1501"] = ("Hrothgar ♂", "Hrothgar ♂"), ["c1601"] = ("Hrothgar ♀", "Hrothgar ♀"),
        ["c1701"] = ("Viera ♂", "Viera ♂"), ["c1801"] = ("Viera ♀", "Viera ♀"),
    };

    /// <summary>Every playable race and gender code (c0101…c1801), in the game's order.</summary>
    public static IEnumerable<string> RaceCodes => Races.Keys;

    public static string RaceName(string code) =>
        Races.TryGetValue(code, out var n) ? T(n.En, n.Es) : code.StartsWith("c9") ? T("NPC", "NPC") : code;

    /// <summary>Short folder-safe race name (no gender symbol), e.g. "Viera M".</summary>
    public static string RaceFolder(string code)
    {
        if (!Races.TryGetValue(code, out var n))
            return code;
        var male = n.En.EndsWith('♂');
        return n.En[..^2] + (male ? " M" : " F");
    }

    /// <summary>
    /// Model race code of a character from its customize data. race: 1 Hyur, 2 Elezen, 3 Lalafell, 4 Miqo'te,
    /// 5 Roegadyn, 6 Au Ra, 7 Hrothgar, 8 Viera; tribe 1/2 tells Midlander/Highlander apart; gender 0 male, 1 female.
    /// </summary>
    public static string? RaceCode(byte race, byte tribe, byte gender)
    {
        int baseCode = race switch
        {
            1 => tribe == 2 ? 3 : 1,
            2 => 5,
            3 => 11,
            4 => 7,
            5 => 9,
            6 => 13,
            7 => 15,
            8 => 17,
            _ => 0,
        };
        if (baseCode == 0)
            return null;
        return $"c{baseCode + (gender == 1 ? 1 : 0):00}01";
    }

    // ------------------------------------------------------------------ labels

    public static string KindName(ContentKind k) => k switch
    {
        ContentKind.Body => T("Body / skin", "Cuerpo / piel"),
        ContentKind.Face => T("Face", "Cara"),
        ContentKind.Eyes => T("Eyes", "Ojos"),
        ContentKind.FacePaint => T("Face paint / tattoo", "Pintura facial / tatuaje"),
        ContentKind.Hair => T("Hair", "Pelo"),
        ContentKind.Ears => T("Ears (Viera)", "Orejas (Viera)"),
        ContentKind.Tail => T("Tail", "Cola"),
        ContentKind.Skeleton => T("Skeleton / physics", "Esqueleto / física"),
        ContentKind.GearHead => T("Gear: head", "Equipo: cabeza"),
        ContentKind.GearBody => T("Gear: body", "Equipo: cuerpo"),
        ContentKind.GearHands => T("Gear: hands", "Equipo: manos"),
        ContentKind.GearLegs => T("Gear: legs", "Equipo: piernas"),
        ContentKind.GearFeet => T("Gear: feet", "Equipo: pies"),
        ContentKind.Accessory => T("Accessory", "Accesorio"),
        ContentKind.Weapon => T("Weapon", "Arma"),
        ContentKind.Animation => T("Animation", "Animación"),
        ContentKind.Vfx => T("Visual effects", "Efectos visuales"),
        ContentKind.Sound => T("Sound", "Sonido"),
        ContentKind.Ui => T("Interface", "Interfaz"),
        ContentKind.World => T("World / housing", "Mundo / casa"),
        ContentKind.Creature => T("Mount / minion / monster", "Montura / minion / monstruo"),
        ContentKind.Shader => T("Shaders", "Shaders"),
        _ => T("Other", "Otro"),
    };
}
