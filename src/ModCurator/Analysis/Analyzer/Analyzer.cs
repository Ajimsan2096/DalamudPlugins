using System;
using System.Linq;
using System.Text.RegularExpressions;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>All the rules. Each rule only reads the snapshot and adds findings.</summary>
public static partial class Analyzer
{
    [GeneratedRegex(@"(^|[\s_\-\(\[])v?\d+(\.\d+){1,3}([\s_\-\)\]]|$)|(^|[\s_\-\(\[])v\d+([\s_\-\)\]]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionInName();

    [GeneratedRegex(@"\.(pmp|ttmp2?|zip|rar|7z)$", RegexOptions.IgnoreCase)]
    private static partial Regex ExtensionInName();

    [GeneratedRegex(@"(\s-\s?(copy|copia)|\((copy|copia|\d)\))$", RegexOptions.IgnoreCase)]
    private static partial Regex CopyInName();

    [GeneratedRegex(@"^(new collection|collection|nueva colecci[oó]n|colecci[oó]n|copy of .*|.*\(copy\)|.* copy|copia de .*)$", RegexOptions.IgnoreCase)]
    private static partial Regex GenericCollection();

    [GeneratedRegex(@"^(new design|design|unnamed|untitled|nuevo dise[nñ]o|dise[nñ]o|sin nombre)(\s*\(?\d+\)?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GenericDesign();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex DoubleSpace();

    public static Report Run(Snapshot s, Configuration cfg)
    {
        var r = new Report { Snapshot = s };
        if (s.Penumbra is { } p)
        {
            Mods(r, p, s, cfg);
            Conflicts(r, p);
            Folders(r, p, cfg);
            Collections(r, p);
        }
        if (s.Glamourer is { } g)
            Designs(r, g, s.Penumbra, cfg);

        foreach (var area in Enum.GetValues<Area>())
        {
            // Only the areas of loaded plugins get a score: a missing plugin must not count as 100% tidy.
            if (area == Area.Designs ? s.Glamourer == null : s.Penumbra == null)
                continue;
            var penalty = r.Findings.Where(f => f.Area == area && !cfg.Ignored.Contains(f.Key))
                .GroupBy(f => f.Rule)
                .Sum(grp => Math.Min(20, grp.Sum(f => f.Severity switch
                {
                    Severity.Error => 8,
                    Severity.Warning => 3,
                    Severity.Suggestion => 1,
                    _ => 0,
                })));
            r.Scores[area] = Math.Max(0, 100 - penalty);
        }
        return r;
    }

    private static bool InArchive(ModEntry m, Configuration cfg) => Organizer.InArchive(m.Folder, cfg);

    private static string Quote(string s) => $"“{s}”";
}
