using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModCurator.Data;

/// <summary>What an effects mod is for, beyond "visual effects".</summary>
public enum VfxRole
{
    /// <summary>General effects (wings, snow, footsteps, auras…).</summary>
    None,
    /// <summary>Skills of a job (or skills in general).</summary>
    Skill,
    /// <summary>Teleport / Return.</summary>
    Teleport,
    /// <summary>Class or job swap (one job's look on another).</summary>
    Swap,
}

/// <summary>
/// Recognises which job an effects or animation mod is for, and whether it is a teleport or a class swap. Skill
/// effects don't say their job in the game paths in a reliable way, so this reads the mod's name: job abbreviations
/// (AST, BLM…), job and class names in English, and the Chinese names many skill packs use (占星, 黑魔…).
/// </summary>
public static partial class Jobs
{
    /// <summary>Job abbreviation → words that name it (longest first matters for overlaps like 暗黑骑士 / 骑士).</summary>
    private static readonly (string Job, string[] Words)[] Names =
    {
        ("PLD", new[] { "paladin", "gladiator", "骑士" }),
        ("WAR", new[] { "warrior", "marauder", "战士" }),
        ("DRK", new[] { "dark knight", "darkknight", "暗黑骑士", "暗骑" }),
        ("GNB", new[] { "gunbreaker", "绝枪" }),
        ("WHM", new[] { "white mage", "whitemage", "conjurer", "白魔" }),
        ("SCH", new[] { "scholar", "学者" }),
        ("AST", new[] { "astrologian", "占星" }),
        ("SGE", new[] { "sage", "贤者" }),
        ("MNK", new[] { "monk", "pugilist", "武僧" }),
        ("DRG", new[] { "dragoon", "lancer", "龙骑" }),
        ("NIN", new[] { "ninja", "rogue", "忍者" }),
        ("SAM", new[] { "samurai", "武士" }),
        ("RPR", new[] { "reaper", "钐镰" }),
        ("VPR", new[] { "viper", "蝰蛇" }),
        ("BRD", new[] { "bard", "archer", "诗人" }),
        ("MCH", new[] { "machinist", "机工" }),
        ("DNC", new[] { "dancer", "舞者" }),
        ("BLM", new[] { "black mage", "blackmage", "thaumaturge", "黑魔" }),
        ("SMN", new[] { "summoner", "summon", "arcanist", "egi", "召唤" }),
        ("RDM", new[] { "red mage", "redmage", "赤魔" }),
        ("PCT", new[] { "pictomancer", "绘灵" }),
        ("BLU", new[] { "blue mage", "bluemage", "青魔" }),
    };

    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.Ordinal)
    {
        ["PLD"] = "PLD", ["GLA"] = "PLD", ["WAR"] = "WAR", ["MRD"] = "WAR", ["DRK"] = "DRK", ["GNB"] = "GNB",
        ["WHM"] = "WHM", ["CNJ"] = "WHM", ["SCH"] = "SCH", ["AST"] = "AST", ["SGE"] = "SGE",
        ["MNK"] = "MNK", ["PGL"] = "MNK", ["DRG"] = "DRG", ["LNC"] = "DRG", ["NIN"] = "NIN", ["ROG"] = "NIN",
        ["SAM"] = "SAM", ["RPR"] = "RPR", ["VPR"] = "VPR", ["BRD"] = "BRD", ["ARC"] = "BRD", ["MCH"] = "MCH",
        ["DNC"] = "DNC", ["BLM"] = "BLM", ["THM"] = "BLM", ["SMN"] = "SMN", ["ACN"] = "SMN", ["RDM"] = "RDM",
        ["PCT"] = "PCT", ["BLU"] = "BLU",
    };

    // Upper-case abbreviation not glued to other letters: "[SAM]-…", "Classic AST skill", "[WAR7.3]".
    [GeneratedRegex(@"(?<![A-Za-z])(PLD|GLA|WAR|MRD|DRK|GNB|WHM|CNJ|SCH|AST|SGE|MNK|PGL|DRG|LNC|NIN|ROG|SAM|RPR|VPR|BRD|ARC|MCH|DNC|BLM|THM|SMN|ACN|RDM|PCT|BLU)(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex Abbreviation();

    [GeneratedRegex(@"teleport|(?<![a-z])tp(?![a-z])|传送", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TeleportWord();

    [GeneratedRegex(@"swap|换职", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SwapWord();

    [GeneratedRegex(@"skill|ability|abilities|技能|职业包|job ?pack", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SkillWord();

    private static readonly (string Word, string Job, bool Latin)[] Words = Names
        .SelectMany(n => n.Words.Select(w => (w, n.Job, w.All(c => c < 128))))
        .OrderByDescending(x => x.w.Length).ToArray();

    /// <summary>Jobs a mod name talks about (abbreviations, classes count as their job), in the order of the job list.</summary>
    public static List<string> Find(string name)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(name))
            return new List<string>();
        foreach (Match m in Abbreviation().Matches(name))
            found.Add(Abbreviations[m.Value]);
        // Longest words first, cut out once found: 暗黑骑士 is DRK, not DRK + PLD.
        var rest = name.ToLowerInvariant();
        foreach (var (word, job, latin) in Words)
        {
            var i = rest.IndexOf(word, StringComparison.Ordinal);
            while (i >= 0)
            {
                var whole = !latin || (i == 0 || !char.IsLetter(rest[i - 1])) && (i + word.Length == rest.Length || !char.IsLetter(rest[i + word.Length]));
                if (whole)
                {
                    found.Add(job);
                    rest = rest[..i] + new string(' ', word.Length) + rest[(i + word.Length)..];
                }
                i = rest.IndexOf(word, i + 1, StringComparison.Ordinal);
            }
        }
        return Names.Select(n => n.Job).Where(found.Contains).ToList();
    }

    /// <summary>
    /// What an effects / animation mod is for. Swap and teleport win over skills (a "teleport for every job" is a
    /// teleport). Only effects get the Skill role: an animation-only job mod stays an animation.
    /// </summary>
    public static VfxRole Role(ModFiles f)
    {
        if (f.Kind is not (ContentKind.Vfx or ContentKind.Animation or ContentKind.Sound) || f.Emote)
            return VfxRole.None;
        var name = f.Name;
        if (SwapWord().IsMatch(name))
            return VfxRole.Swap;
        if (TeleportWord().IsMatch(name) || f.AllPaths.Any(p => p.Contains("teleport", StringComparison.Ordinal)))
            return VfxRole.Teleport;
        var hasVfx = f.Kind == ContentKind.Vfx || f.Kinds.Contains(ContentKind.Vfx);
        if (hasVfx && (Find(name).Count > 0 || SkillWord().IsMatch(name)))
            return VfxRole.Skill;
        return VfxRole.None;
    }
}
