using System.Collections.Generic;
using System.Text.RegularExpressions;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public static partial class Analyzer
{
    // ================================================================== helper

    private static void Add(Report r, string rule, Severity sev, Area area, string item, string id, string detail, string fix,
                            ModEntry? mod = null, DesignEntry? design = null, CollectionEntry? collection = null, string? moveTo = null,
                            string? renameTo = null, List<PlannedMove>? split = null, List<Fixes.HairPair>? hair = null,
                            string? designFolder = null, ModAssociation? association = null)
    {
        r.Findings.Add(new Finding
        {
            Key = $"{rule}|{id}",
            Rule = rule,
            Severity = sev,
            Area = area,
            Item = item,
            Detail = detail,
            Fix = fix,
            Mod = mod,
            Design = design,
            Collection = collection,
            MoveTo = moveTo,
            RenameTo = renameTo,
            Split = split,
            Hair = hair,
            DesignFolder = designFolder,
            Association = association,
        });
    }
}
