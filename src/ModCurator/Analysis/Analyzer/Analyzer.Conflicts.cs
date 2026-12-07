using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using ModCurator.Ipc;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public static partial class Analyzer
{
    // ================================================================== conflicts

    private static HashSet<string> ActivePaths(ModFiles f, ModSetting s)
    {
        var paths = new HashSet<string>(f.Default.Paths, StringComparer.Ordinal);
        foreach (var g in f.Groups)
        {
            if (!s.Options.TryGetValue(g.Name, out var chosen) || chosen.Count == 0)
                continue;
            if (g.Type.Equals("Combining", StringComparison.OrdinalIgnoreCase))
            {
                var index = 0;
                for (var i = 0; i < g.Options.Count && i < 31; i++)
                    if (chosen.Contains(g.Options[i].Name))
                        index |= 1 << i;
                if (index < g.Containers.Count)
                    paths.UnionWith(g.Containers[index].Paths);
                continue;
            }
            foreach (var o in g.Options)
                if (chosen.Contains(o.Name))
                    paths.UnionWith(o.Paths);
        }
        return paths;
    }

    /// <summary>
    /// True when the chosen options also change metadata (EQP, IMC, RSP, attributes…) or use an IMC group: that part
    /// is not a file and can't be overridden by file priority, so the mod still does something.
    /// </summary>
    private static bool ActiveMeta(ModFiles f, ModSetting s)
    {
        if (f.Default.Manipulations.Count > 0)
            return true;
        foreach (var g in f.Groups)
        {
            if (!s.Options.TryGetValue(g.Name, out var chosen) || chosen.Count == 0)
                continue;
            if (g.Type.Equals("Imc", StringComparison.OrdinalIgnoreCase))
                return true;
            if (g.Type.Equals("Combining", StringComparison.OrdinalIgnoreCase))
            {
                var index = 0;
                for (var i = 0; i < g.Options.Count && i < 31; i++)
                    if (chosen.Contains(g.Options[i].Name))
                        index |= 1 << i;
                if (index < g.Containers.Count && g.Containers[index].Manipulations.Count > 0)
                    return true;
                continue;
            }
            if (g.Options.Any(o => chosen.Contains(o.Name) && o.Manipulations.Count > 0))
                return true;
        }
        return false;
    }

    private static void Conflicts(Report r, PenumbraState p)
    {
        var mods = p.Mods.ToDictionary(m => m.Dir, StringComparer.OrdinalIgnoreCase);
        foreach (var c in p.Collections)
        {
            var active = new List<(ModEntry Mod, ModSetting Set, HashSet<string> Paths)>();
            foreach (var (dir, set) in c.Settings)
                if (set.Enabled && mods.TryGetValue(dir, out var m))
                    active.Add((m, set, ActivePaths(m.Files, set)));

            var byPath = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (var i = 0; i < active.Count; i++)
                foreach (var path in active[i].Paths)
                {
                    if (!byPath.TryGetValue(path, out var l))
                        byPath[path] = l = new List<int>(2);
                    l.Add(i);
                }

            var ties = new Dictionary<(int, int), int>();
            var lost = new int[active.Count];
            var winners = new Dictionary<int, HashSet<int>>();
            foreach (var (_, idx) in byPath)
            {
                if (idx.Count < 2)
                    continue;
                var max = idx.Max(i => active[i].Set.Priority);
                var top = idx.Where(i => active[i].Set.Priority == max).ToList();
                for (var a = 0; a < top.Count; a++)
                    for (var b = a + 1; b < top.Count; b++)
                    {
                        var key = top[a] < top[b] ? (top[a], top[b]) : (top[b], top[a]);
                        ties[key] = ties.GetValueOrDefault(key) + 1;
                    }
                foreach (var i in idx.Where(i => active[i].Set.Priority < max))
                {
                    lost[i]++;
                    if (!winners.TryGetValue(i, out var w))
                        winners[i] = w = new HashSet<int>();
                    w.UnionWith(top);
                }
            }

            foreach (var ((a, b), count) in ties)
            {
                var (ma, mb) = (active[a], active[b]);
                if (ma.Set.Inherited && mb.Set.Inherited)
                    continue; // reported in the collection they are inherited from
                Add(r, "mod.tie", Severity.Warning, Area.Mods, $"{ma.Mod.Name} ↔ {mb.Mod.Name}", $"{c.Id}:{ma.Mod.Dir}:{mb.Mod.Dir}", mod: ma.Mod, collection: c,
                    detail: TF("In collection {0}, both are enabled with priority {1} and replace {2} of the same files.",
                               "En la colección {0}, los dos están activados con prioridad {1} y cambian {2} archivos iguales.", Quote(c.Name), ma.Set.Priority, count),
                    fix: TF("Decide which one should win and give it a higher priority (mod → Settings → Priority), or disable one. To leave both, choose options that don't overlap.",
                            "Decide cuál debe ganar y dale más prioridad (mod → Settings → Priority), o desactiva uno. Para dejar los dos, elige opciones que no se pisen."));
            }

            for (var i = 0; i < active.Count; i++)
            {
                var (m, set, paths) = active[i];
                // A mod that also changes metadata still does something even when all its files lose.
                if (set.Inherited || paths.Count == 0 || lost[i] < paths.Count || ActiveMeta(m.Files, set))
                    continue;
                var by = winners[i].Select(w => Quote(active[w].Mod.Name)).Take(4);
                Add(r, "mod.overridden", Severity.Info, Area.Mods, $"{m.Name}   ·  {T("in", "en")} {c.Name}", $"{c.Id}:{m.Dir}", mod: m, collection: c,
                    detail: TF("In collection {0} all its {1} files are replaced by mods with higher priority: {2}.",
                               "En la colección {0} sus {1} archivos los pisan mods con más prioridad: {2}.", Quote(c.Name), paths.Count, string.Join(", ", by)),
                    fix: T("Use “Disable” (preview first, can be undone), or raise its priority if it should win.",
                           "Usa “Desactivar” (con vista previa, se puede deshacer), o súbele la prioridad si debería ganar."));
            }
        }
    }
}
