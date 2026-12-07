using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public static partial class Analyzer
{
    // ================================================================== folders

    private static void Folders(Report r, PenumbraState p, Configuration cfg)
    {
        var direct = new Dictionary<string, int>(StringComparer.Ordinal);
        var total = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var m in p.Mods)
        {
            if (m.Folder.Length == 0)
                continue;
            direct[m.Folder] = direct.GetValueOrDefault(m.Folder) + 1;
            var parts = m.Folder.Split('/');
            for (var i = 1; i <= parts.Length; i++)
            {
                var f = string.Join('/', parts.Take(i));
                total[f] = total.GetValueOrDefault(f) + 1;
            }
        }

        var deep = total.Keys.Where(f => f.Count(ch => ch == '/') >= 4).ToList();
        if (deep.Count > 0)
            Add(r, "folder.deep", Severity.Info, Area.Mods, TF("{0} folders", "{0} carpetas", deep.Count), "deep",
                detail: string.Join("\n", deep.Take(10).Select(Quote)),
                fix: T("Flatten to 2–3 levels: Type / Subtype (or Character / Type).", "Aplánalas a 2–3 niveles: Tipo / Subtipo (o Personaje / Tipo)."));

        var single = total.Where(kv => kv.Value == 1 && !total.Keys.Any(k => k.StartsWith(kv.Key + "/", StringComparison.Ordinal))).Select(kv => kv.Key).ToList();
        if (single.Count >= 5)
            Add(r, "folder.single", Severity.Info, Area.Mods, TF("{0} folders", "{0} carpetas", single.Count), "single",
                detail: string.Join("\n", single.Take(12).Select(Quote)) + (single.Count > 12 ? "\n…" : ""),
                fix: T("Merge them into their parent or a type folder. A folder pays off from about 3 mods.",
                       "Júntalas en la carpeta superior o en una de tipo. Una carpeta compensa a partir de unos 3 mods."));

        foreach (var (folder, count) in direct.Where(kv => kv.Value > cfg.BigFolderSize))
        {
            var split = Splitter.Plan(p, folder, cfg);
            var subs = split.GroupBy(x => x.To).Select(g => $"{g.Key[(folder.Length + 1)..]} ({g.Count()})").ToList();
            Add(r, "folder.big", Severity.Suggestion, Area.Mods, folder, folder, split: split.Count > 0 ? split : null,
                detail: TF("It has {0} mods directly inside.", "Tiene {0} mods directamente dentro.", count)
                        + (split.Count > 0 ? TF(" It can be split into: {0}.", " Se puede dividir en: {0}.", string.Join(", ", subs)) : string.Empty),
                fix: split.Count > 0
                    ? T("Use “Split into subfolders” (preview first, can be undone). Mods with an unclear type, or alone in their type, stay where they are.",
                        "Usa “Dividir en subcarpetas” (con vista previa, se puede deshacer). Los mods de tipo poco claro, o solos en su tipo, se quedan donde están.")
                    : T("Split it into subfolders (by slot, race, style or author). With “race subfolders” on in the settings, suggestions already include the race.",
                        "Divídela en subcarpetas (por pieza, raza, estilo o autor). Con “subcarpetas por raza” activado en los ajustes, las sugerencias ya incluyen la raza."));
        }

        // Smaller folders are checked too: a folder that mixes several types, each with a few mods, reads better split.
        foreach (var (folder, count) in direct.Where(kv => kv.Value >= Math.Max(4, cfg.MixedFolderSize) && kv.Value <= cfg.BigFolderSize))
        {
            var leaf = folder[(folder.LastIndexOf('/') + 1)..];
            if (Splitter.GearFolders.Contains(leaf) || Organizer.InArchive(folder, cfg))
                continue;
            var split = Splitter.Plan(p, folder, cfg);
            var groups = split.GroupBy(x => x.To).Where(g => g.Count() >= 3).ToList();
            if (groups.Count < 2)
                continue;
            var subs = split.GroupBy(x => x.To).Select(g => $"{g.Key[(folder.Length + 1)..]} ({g.Count()})").ToList();
            Add(r, "folder.mixed", Severity.Info, Area.Mods, folder, folder, split: split,
                detail: TF("Its {0} mods mix several types. It can be split into: {1}.", "Sus {0} mods mezclan varios tipos. Se puede dividir en: {1}.",
                           count, string.Join(", ", subs)),
                fix: T("Use “Split into subfolders” (preview first, can be undone), or ignore it if you like it mixed.",
                       "Usa “Dividir en subcarpetas” (con vista previa, se puede deshacer), o ignóralo si te gusta mezclada."));
        }

        CaseDuplicates(r, total.Keys, "folder.case", Area.Mods);
    }

    private static void CaseDuplicates(Report r, IEnumerable<string> folders, string rule, Area area)
    {
        foreach (var grp in folders.GroupBy(f => DoubleSpace().Replace(f.Trim(), " ").ToLowerInvariant()).Where(g => g.Count() > 1))
        {
            var names = grp.ToList();
            Add(r, rule, Severity.Warning, area, names[0], grp.Key,
                detail: string.Join("  ·  ", names.Select(Quote)),
                fix: T("Move everything into one of them and keep a single spelling.", "Pásalo todo a una de ellas y quédate con una sola forma de escribirla."));
        }
    }
}
