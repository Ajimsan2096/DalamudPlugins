using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ModCurator.Data;
using ModCurator.Ipc;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>Result of one analysis. Immutable once built.</summary>
public sealed class Report
{
    public required Snapshot Snapshot { get; init; }
    public List<Finding> Findings { get; } = new();
    /// <summary>Suggested folder of each mod (by directory), when its content is clear.</summary>
    public Dictionary<string, string> Suggested { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Mods enabled in at least one collection.</summary>
    public HashSet<string> EnabledSomewhere { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<Area, int> Scores { get; } = new();
    /// <summary>Organizer plan with the default scope, shared with the Organize tab.</summary>
    public OrganizePlan? Plan { get; set; }
}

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
            Designs(r, g, s.Penumbra);

        foreach (var area in Enum.GetValues<Area>())
        {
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

    private static bool InArchive(ModEntry m, Configuration cfg) =>
        cfg.ArchiveFolder.Length > 0 && (m.Folder.Equals(cfg.ArchiveFolder, StringComparison.OrdinalIgnoreCase)
                                         || m.Folder.StartsWith(cfg.ArchiveFolder + "/", StringComparison.OrdinalIgnoreCase));

    private static string Quote(string s) => $"“{s}”";

    // ================================================================== mods

    private static void Mods(Report r, PenumbraState p, Snapshot s, Configuration cfg)
    {
        foreach (var c in p.Collections)
            foreach (var (dir, set) in c.Settings)
                if (set.Enabled)
                    r.EnabledSomewhere.Add(dir);

        // If a large share of mods reads as empty, the reading failed (e.g. a new Penumbra file layout), not the mods.
        var withMeta = p.Mods.Count(m => m.Files.MetaFound);
        var emptyCount = p.Mods.Count(m => m.Files.MetaFound && m.Files.IsEmpty);
        var readProblem = withMeta >= 10 && emptyCount * 100 >= withMeta * 30;
        if (readProblem)
            Add(r, "mod.read", Severity.Error, Area.Mods, TF("{0} of {1} mods", "{0} de {1} mods", emptyCount, withMeta), "read",
                detail: T("Mod Curator found the mods but could not read what they change, so it can't classify or organise them. The mods themselves are most likely fine.",
                          "Mod Curator encuentra los mods pero no puede leer qué cambian, así que no puede clasificarlos ni ordenarlos. Lo más probable es que los mods estén bien."),
                fix: T("Settings → Diagnostics → Copy report, and send it so the reading can be fixed for your Penumbra version.",
                       "Ajustes → Diagnóstico → Copiar informe, y envíalo para que se pueda arreglar la lectura para tu versión de Penumbra."));

        var plan = Organizer.Plan(p, cfg, OrganizeScope.Misplaced, cfg.UseOwnFolders);
        r.Plan = plan;
        var planned = plan.Moves.ToDictionary(x => x.Mod.Dir, StringComparer.OrdinalIgnoreCase);
        foreach (var m in p.Mods)
        {
            var f = m.Files;
            var archived = InArchive(m, cfg);
            if (Organizer.Target(f, plan.Map, cfg, cfg.UseOwnFolders) is { } folder)
                r.Suggested[m.Dir] = folder;

            if (!f.MetaFound)
            {
                Add(r, "mod.empty", Severity.Warning, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: T("Penumbra lists this mod but its meta.json can't be read: the folder was probably changed or deleted outside Penumbra.",
                              "Penumbra muestra este mod pero su meta.json no se puede leer: seguramente su carpeta se cambió o borró fuera de Penumbra."),
                    fix: T("In Penumbra, select the mod and use Reload Mod (or rediscover mods in Settings). If it is gone, delete it from the list.",
                           "En Penumbra, selecciona el mod y usa Reload Mod (o vuelve a buscar los mods en Settings). Si ya no existe, bórralo de la lista."));
                continue;
            }
            if (f.IsEmpty && !readProblem)
                Add(r, "mod.empty", Severity.Warning, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: T("The mod has no files, file swaps or metadata changes in any option: it does nothing.",
                              "El mod no tiene archivos, file swaps ni cambios de metadatos en ninguna opción: no hace nada."),
                    fix: T("Delete it, or reinstall it if it should do something (the import may have failed).",
                           "Bórralo, o reinstálalo si debería hacer algo (puede que la importación fallara)."));

            // Placement (same decisions as the Organize tab with its default scope)
            if (!archived && planned.TryGetValue(m.Dir, out var move))
            {
                var root = m.Folder.Length == 0;
                Add(r, root ? "mod.root" : "mod.misfiled", Severity.Suggestion, Area.Mods, m.Name, m.Dir, mod: m, moveTo: move.ToPath,
                    detail: root
                        ? TF("It changes: {0}. Suggested folder: {1}{2}.", "Cambia: {0}. Carpeta sugerida: {1}{2}.", KindList(f), move.To,
                             move.NewFolder ? T(" (new)", " (nueva)") : string.Empty)
                        : TF("It is in {0} but it changes: {1}. Suggested folder: {2}{3}.", "Está en {0} pero cambia: {1}. Carpeta sugerida: {2}{3}.",
                             Quote(m.Folder), KindList(f), move.To, move.NewFolder ? T(" (new)", " (nueva)") : string.Empty),
                    fix: move.Clash
                        ? T("There is already a mod with this name in that folder: rename one of them first, then move it.",
                            "Ya hay un mod con este nombre en esa carpeta: renombra uno antes de moverlo.")
                        : T("Use “Move” (it can be undone), or the Organize tab to review all the moves at once.",
                            "Usa “Mover” (se puede deshacer), o la pestaña Ordenar para revisar todos los movimientos a la vez."));
            }
            else if (!archived && m.Folder.Length == 0 && !f.IsEmpty)
            {
                Add(r, "mod.root", Severity.Suggestion, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: T("Its content is not clear enough to suggest a folder.", "Su contenido no es lo bastante claro para sugerir una carpeta."),
                    fix: T("Drag it to a folder in Penumbra (for example by character or by type).",
                           "Arrástralo a una carpeta en Penumbra (por ejemplo por personaje o por tipo)."));
            }

            // Names (the name shown in Penumbra's list, which is what a rename changes)
            var shown = m.Leaf;
            var problems = new List<string>();
            if (shown != shown.Trim() || DoubleSpace().IsMatch(shown))
                problems.Add(T("extra spaces", "espacios de más"));
            if (ExtensionInName().IsMatch(shown.Trim()))
                problems.Add(T("a file extension", "una extensión de archivo"));
            if (VersionInName().IsMatch(ExtensionInName().Replace(shown.Trim(), "")))
                problems.Add(T("a version number (Penumbra keeps the version apart, in the mod's Version field)",
                               "un número de versión (Penumbra guarda la versión aparte, en el campo Version del mod)"));
            if (CopyInName().IsMatch(shown.Trim()))
                problems.Add(T("“copy” or a number in brackets", "“copy” o un número entre paréntesis"));
            if (problems.Count > 0)
            {
                var clean = Names.Clean(shown);
                var renameTo = clean == null ? null : m.Folder.Length > 0 ? $"{m.Folder}/{clean}" : clean;
                Add(r, "mod.name", Severity.Suggestion, Area.Mods, shown, m.Dir, mod: m, renameTo: renameTo,
                    detail: TF("The name has {0}.", "El nombre tiene {0}.", string.Join(T(", ", ", "), problems))
                            + (clean != null ? TF(" Suggested: “{0}”.", " Sugerido: “{0}”.", clean) : string.Empty),
                    fix: clean != null
                        ? T("Use “Rename” (you see a preview first and it can be undone). It changes the name in Penumbra's mod list; the mod's files stay the same.",
                            "Usa “Renombrar” (primero ves una vista previa y se puede deshacer). Cambia el nombre en la lista de mods de Penumbra; los archivos del mod no cambian.")
                        : T("Rename it in Penumbra's mod list (right click → Rename). A clean name: what it is + author, e.g. “Karen Hair (mayleenmay)”.",
                            "Renómbralo en la lista de mods de Penumbra (clic derecho → Rename). Un nombre limpio: qué es + autor, p. ej. “Karen Hair (mayleenmay)”."));
            }

            // Usage
            var enabled = r.EnabledSomewhere.Contains(m.Dir);
            if (!enabled && !archived && p.Collections.Count > 0)
                Add(r, "mod.unused", Severity.Info, Area.Mods, m.Name, m.Dir, mod: m,
                    moveTo: $"{cfg.ArchiveFolder}/{m.Path}",
                    detail: T("Not enabled in any collection (including through inheritance).",
                              "No está activado en ninguna colección (tampoco por herencia)."),
                    fix: TF("If you keep it for later, move it to {0} (it keeps its folders inside, so it is easy to bring back); if not, delete it. Mods in {0} are not reported.",
                            "Si lo guardas para más adelante, muévelo a {0} (conserva sus carpetas dentro, así es fácil recuperarlo); si no, bórralo. Los mods en {0} no se avisan.", Quote(cfg.ArchiveFolder)));

            if (enabled && !archived && s.PlayedRaces.Count > 0 && f.Races.Count > 0 && GamePaths.IsRaceSpecific(f.Kind)
                && !f.Races.Overlaps(s.PlayedRaces))
                Add(r, "mod.race", Severity.Info, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: TF("It only changes {0}; your characters are {1}.", "Solo cambia {0}; tus personajes son {1}.",
                               string.Join(", ", f.Races.Select(GamePaths.RaceName)), string.Join(", ", s.PlayedRaces.Select(GamePaths.RaceName))),
                    fix: T("It won't show on your characters, only on other characters of that race that use the collection. To use it on your race it must be adapted (Penumbra Item Swap, or Blender for hair and faces).",
                           "No se verá en tus personajes, solo en otros personajes de esa raza que usen la colección. Para usarlo en tu raza hay que adaptarlo (Item Swap de Penumbra, o Blender para pelo y caras)."));

            // Content
            if (f.LegacyHair)
                LegacyHair(r, p, m);
            if (f.LegacyGear)
                Add(r, "mod.legacygear", Severity.Info, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: T("Its equipment textures use Endwalker names (_d/_s/_m) and it has no _id texture. It may be from before Dawntrail.",
                              "Sus texturas de equipo usan nombres de Endwalker (_d/_s/_m) y no tiene textura _id. Puede ser de antes de Dawntrail."),
                    fix: T("Only if it looks wrong in game (colours, dyes, shine): look for an update, or convert it with TexTools → Dawntrail Upgrades.",
                           "Solo si se ve mal en el juego (colores, tintes, brillo): busca una actualización o conviértelo con TexTools → Dawntrail Upgrades."));
            if (f.AllManipulations.Contains("Rsp") && f.Kind is not (ContentKind.Body or ContentKind.Skeleton or ContentKind.Unknown))
                Add(r, "mod.rsp", Severity.Warning, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: TF("It is a {0} mod but it also changes race scaling (RSP), e.g. height or bust size of a whole race.",
                               "Es un mod de {0} pero también cambia el escalado de raza (RSP), p. ej. la altura o el pecho de toda una raza.", GamePaths.KindName(f.Kind).ToLowerInvariant()),
                    fix: T("Penumbra → the mod → Advanced Editing → Meta Manipulations: delete the RSP entries if you don't want them, or keep them as an option.",
                           "Penumbra → el mod → Advanced Editing → Meta Manipulations: borra las entradas RSP si no las quieres, o déjalas como opción."));
        }

        // Duplicates: identical files first, then same name.
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Same paths and sizes is only a hint (recolours of the same item have files of the same size): the bytes must match too.
        foreach (var grp in p.Mods.Where(m => m.Files.Fingerprint.Length > 0).GroupBy(m => m.Files.Fingerprint).Where(g => g.Count() > 1)
                     .SelectMany(g => g.Where(m => m.Files.ContentHash != null).GroupBy(m => m.Files.ContentHash!)).Where(g => g.Count() > 1))
        {
            var list = grp.ToList();
            foreach (var m in list)
            {
                reported.Add(m.Dir);
                Add(r, "mod.duplicate", Severity.Warning, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: TF("It has exactly the same files (byte for byte) as: {0}.", "Tiene exactamente los mismos archivos (byte a byte) que: {0}.",
                               string.Join(", ", list.Where(o => o != m).Select(o => Quote(o.Path)))),
                    fix: T("Keep the newest one (compare Version and the files' dates) and delete the others.",
                           "Quédate con el más nuevo (compara Version y la fecha de los archivos) y borra los demás."));
            }
        }
        foreach (var grp in p.Mods.GroupBy(m => NormalName(m.Leaf)).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            var list = grp.Where(m => !reported.Contains(m.Dir)).ToList();
            if (list.Count == 0)
                continue;
            foreach (var m in list)
                Add(r, "mod.duplicate", Severity.Suggestion, Area.Mods, m.Name, m.Dir, mod: m,
                    detail: TF("Other mods have the same name: {0}.", "Otros mods tienen el mismo nombre: {0}.",
                               string.Join(", ", grp.Where(o => o != m).Select(o => Quote(o.Path)))),
                    fix: T("If it is an old version, delete it. If they are different mods, rename them so you can tell them apart.",
                           "Si es una versión vieja, bórrala. Si son mods distintos, renómbralos para distinguirlos."));
        }
    }

    private static void LegacyHair(Report r, PenumbraState p, ModEntry m)
    {
        var pairs = p.ModDirectory.Length > 0 ? Fixes.HairPairs.Find(p.ModDirectory, m) : new List<Fixes.HairPair>();
        var checkedPairs = pairs.Where(x => x.Lit is >= 0).ToList();
        var bad = checkedPairs.Where(x => x.NeedsFix).ToList();
        // Every mask looked at already takes the hair colour: it is already a Dawntrail texture (old names only).
        if (pairs.Count > 0 && checkedPairs.Count == pairs.Count && bad.Count == 0)
            return;
        var pending = pairs.Count(x => x.Lit == null);
        var fixable = bad.Where(x => x.NormalFull != null).ToList();
        string detail;
        if (bad.Count > 0)
            detail = TF("Checked: {0} of {1} hair masks are Endwalker masks (only {2:0}% of the hair takes the hair colour; a Dawntrail mask is mostly white there). In game the hair looks dark, ignores the hair colour or shines like plastic.",
                        "Comprobado: {0} de {1} máscaras de pelo son de Endwalker (solo el {2:0}% del pelo toma el color de pelo; una máscara de Dawntrail es casi toda blanca ahí). En el juego el pelo sale oscuro, no toma el color o brilla como plástico.",
                        bad.Count, pairs.Count, bad.Min(x => x.Lit!.Value) * 100);
        else if (pending > 0)
            detail = T("Its hair textures use Endwalker names (_n/_s). Mod Curator is checking whether they really are Endwalker textures…",
                       "Sus texturas de pelo usan nombres de Endwalker (_n/_s). Mod Curator está comprobando si de verdad son texturas de Endwalker…");
        else
            detail = T("Its hair textures use Endwalker names (_n/_s), but they could not be checked automatically.",
                       "Sus texturas de pelo usan nombres de Endwalker (_n/_s), pero no se pudieron comprobar automáticamente.")
                     + (pairs.Select(x => Fixes.HairChecks.Error(x.MaskFull)).FirstOrDefault(e => e != null) is { } err
                         ? TF(" Reason: {0}", " Motivo: {0}", err) : string.Empty)
                     + (pairs.Count == 0 ? T(" (no mask file found on disk)", " (no se encontró ningún archivo de máscara en el disco)") : string.Empty);
        var unpaired = bad.Count - fixable.Count;
        Add(r, "mod.legacyhair", bad.Count > 0 ? Severity.Warning : Severity.Info, Area.Mods, m.Name, m.Dir, mod: m,
            hair: fixable.Count > 0 ? fixable : null,
            detail: detail + (unpaired > 0 ? TF(" {0} masks have no matching normal map and can't be converted here.", " {0} máscaras no tienen su mapa de normales y no se pueden convertir aquí.", unpaired) : string.Empty),
            fix: fixable.Count > 0
                ? T("Use “Fix hair” (guide, part A3): you choose the shine and see the textures first; the originals are saved and it can be undone. Or look for a Dawntrail version of the mod.",
                    "Usa “Arreglar pelo” (guía, parte A3): eliges el brillo y ves las texturas antes; los originales se guardan y se puede deshacer. O busca una versión del mod para Dawntrail.")
                : T("Look for a Dawntrail version of the mod first. If there is none: TexTools → Dawntrail Upgrades → Hair Texture Converter, then reinstall.",
                    "Busca primero una versión del mod para Dawntrail. Si no la hay: TexTools → Dawntrail Upgrades → Hair Texture Converter, y reinstálalo."));
    }

    private static string NormalName(string name)
    {
        var n = ExtensionInName().Replace(name.Trim(), "");
        n = VersionInName().Replace(n, " ");
        n = CopyInName().Replace(n.Trim(), "");
        return DoubleSpace().Replace(n, " ").Trim().ToLowerInvariant();
    }

    private static string KindList(ModFiles f) =>
        GamePaths.Describe(f);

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
                if (set.Inherited || paths.Count == 0 || lost[i] < paths.Count)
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

    // ================================================================== collections

    private static void Collections(Report r, PenumbraState p)
    {
        var mods = p.Mods.ToDictionary(m => m.Dir, StringComparer.OrdinalIgnoreCase);
        var byKey = new Dictionary<string, CollectionEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in p.Collections)
        {
            byKey.TryAdd(c.Id.ToString(), c);
            byKey.TryAdd(c.Name, c);
        }
        var inherited = p.Collections.Where(c => c.ReferencedByOthers).Select(c => c.Id).ToHashSet();
        foreach (var c in p.Collections)
            foreach (var parent in c.Inherits)
                if (byKey.TryGetValue(parent, out var pc))
                    inherited.Add(pc.Id);

        foreach (var c in p.Collections)
        {
            if (GenericCollection().IsMatch(c.Name.Trim()))
                Add(r, "coll.name", Severity.Suggestion, Area.Collections, c.Name, c.Id.ToString(), collection: c,
                    detail: T("A generic name doesn't say what the collection is for.", "Un nombre genérico no dice para qué es la colección."),
                    fix: T("Rename it in Penumbra → Collections, e.g. “Faith – RP”, “Base – UI & sounds”, “GPose”.",
                           "Renómbrala en Penumbra → Collections, p. ej. “Faith – RP”, “Base – UI y sonidos”, “GPose”."));

            var assigned = c.Id == p.Yourself || c.Id == p.Default || c.Id == p.Interface || c.Id == p.Current || c.Id == p.PlayerEffective
                           || p.ActiveCollectionsText.Contains(c.Id.ToString(), StringComparison.OrdinalIgnoreCase)
                           || p.ActiveCollectionsText.Contains($"\"{c.Name}\"", StringComparison.Ordinal);
            if (p.CollectionFilesRead && !assigned && !inherited.Contains(c.Id))
                Add(r, "coll.unused", Severity.Suggestion, Area.Collections, c.Name, c.Id.ToString(), collection: c,
                    detail: TF("Not assigned to any character or group and no collection inherits from it. It has {0} enabled mods.",
                               "No está asignada a ningún personaje ni grupo y ninguna colección hereda de ella. Tiene {0} mods activados.",
                               c.Settings.Count(kv => kv.Value.Enabled)),
                    fix: T("If it was a test or an old copy, delete it (Penumbra → Collections). If you switch to it by hand, ignore this.",
                           "Si fue una prueba o una copia vieja, bórrala (Penumbra → Collections). Si la usas cambiándola a mano, ignora esto."));

            if (p.CollectionFilesRead)
            {
                var depth = Depth(c, byKey, new HashSet<Guid>());
                if (depth > 3)
                    Add(r, "coll.deep", Severity.Info, Area.Collections, c.Name, c.Id.ToString(), collection: c,
                        detail: TF("It inherits through {0} levels.", "Hereda a través de {0} niveles.", depth),
                        fix: T("Keep inheritance to 1–2 levels: a shared collection (e.g. UI, sounds, body) and one per character on top.",
                               "Deja la herencia en 1–2 niveles: una colección común (p. ej. UI, sonidos, cuerpo) y encima una por personaje."));
            }
        }

        // Only when we know the player's character really uses Base (logged in, or Base assigned to "Your Character").
        var mine = p.PlayerEffective ?? p.Yourself;
        if (p.Default is { } baseId && mine == baseId
            && p.Collections.FirstOrDefault(c => c.Id == baseId) is { } baseColl)
        {
            var appearance = baseColl.Settings.Where(kv => kv.Value.Enabled && mods.TryGetValue(kv.Key, out var m)
                                                           && (GamePaths.IsRaceSpecific(m.Files.Kind) || GamePaths.IsGear(m.Files.Kind)
                                                               || m.Files.Kind is ContentKind.Accessory or ContentKind.FacePaint or ContentKind.Skeleton))
                .Select(kv => mods[kv.Key].Name).ToList();
            if (appearance.Count > 0)
                Add(r, "coll.base", Severity.Suggestion, Area.Collections, baseColl.Name, baseId.ToString(), collection: baseColl,
                    detail: TF("Your character uses Base, and Base has {0} appearance mods enabled (body, hair, gear...). They also apply to every other player and NPC without a collection.",
                               "Tu personaje usa Base, y Base tiene {0} mods de apariencia activados (cuerpo, pelo, equipo...). También se aplican a todos los demás jugadores y NPC sin colección.",
                               appearance.Count),
                    fix: T("Create a collection for your character, assign it in Penumbra → Collections → Your Character (or by name), and keep Base for mods meant for everybody (UI, sounds, VFX, world).",
                           "Crea una colección para tu personaje, asígnala en Penumbra → Collections → Your Character (o por nombre) y deja Base para los mods que son para todos (UI, sonidos, VFX, mundo)."));
        }
    }

    private static int Depth(CollectionEntry c, Dictionary<string, CollectionEntry> byKey, HashSet<Guid> seen)
    {
        if (!seen.Add(c.Id))
            return 0;
        var max = 0;
        foreach (var parent in c.Inherits)
            if (byKey.TryGetValue(parent, out var pc))
                max = Math.Max(max, 1 + Depth(pc, byKey, seen));
        seen.Remove(c.Id);
        return max;
    }

    // ================================================================== designs

    private static void Designs(Report r, GlamourerState g, PenumbraState? p)
    {
        var modsByDir = p?.Mods.ToDictionary(m => m.Dir, StringComparer.OrdinalIgnoreCase);
        var modsByName = p?.Mods.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var d in g.Designs)
        {
            if (d.Folder.Length == 0)
                Add(r, "design.root", Severity.Suggestion, Area.Designs, d.Name, d.Id.ToString(), design: d,
                    detail: T("The design is not in any folder.", "El diseño no está en ninguna carpeta."),
                    fix: T("In Glamourer → Designs, drag it into a folder, or rename it as “Folder/Name” to create and move in one step.",
                           "En Glamourer → Designs, arrástralo a una carpeta, o renómbralo como “Carpeta/Nombre” para crearla y moverlo de una vez."));
            if (GenericDesign().IsMatch(d.Name.Trim()))
                Add(r, "design.name", Severity.Suggestion, Area.Designs, d.Name, d.Id.ToString(), design: d,
                    detail: T("It still has the default name.", "Sigue con el nombre por defecto."),
                    fix: T("Name it after what it is: “Character – Use – Detail”, e.g. “Faith – RP – Winter coat”.",
                           "Ponle nombre según lo que es: “Personaje – Uso – Detalle”, p. ej. “Faith – RP – Abrigo de invierno”."));

            if (p == null || modsByDir == null || modsByName == null)
                continue;
            foreach (var a in d.Mods)
            {
                if (a.Remove)
                    continue;
                ModEntry? mod = null;
                if (a.Directory.Length > 0)
                    modsByDir.TryGetValue(a.Directory, out mod);
                if (mod == null && a.Name.Length > 0)
                    modsByName.TryGetValue(a.Name, out mod);
                var label = a.Name.Length > 0 ? a.Name : a.Directory;
                if (mod == null)
                {
                    Add(r, "design.brokenmod", Severity.Error, Area.Designs, d.Name, $"{d.Id}:{a.Directory}:{a.Name}", design: d,
                        detail: TF("It is associated with the mod {0}, which is not installed.", "Tiene asociado el mod {0}, que no está instalado.", Quote(label)),
                        fix: T("Glamourer → the design → Mod Associations: remove it, or reinstall the mod and associate it again.",
                               "Glamourer → el diseño → Mod Associations: quítala, o reinstala el mod y vuelve a asociarlo."));
                    continue;
                }
                if (a.Inherit)
                    continue;
                var missing = new List<string>();
                foreach (var (group, options) in a.Settings)
                {
                    var mg = mod.Files.Groups.FirstOrDefault(x => x.Name.Equals(group, StringComparison.Ordinal));
                    if (mg == null)
                    {
                        missing.Add(Quote(group));
                        continue;
                    }
                    if (mg.Type.Equals("Imc", StringComparison.OrdinalIgnoreCase) && mg.Options.Count == 0)
                        continue;
                    missing.AddRange(options.Where(o => !mg.Options.Any(x => x.Name.Equals(o, StringComparison.Ordinal))).Select(o => Quote($"{group} → {o}")));
                }
                if (missing.Count > 0 && mod.Files.MetaFound)
                    Add(r, "design.staleoption", Severity.Warning, Area.Designs, d.Name, $"{d.Id}:{mod.Dir}", design: d, mod: mod,
                        detail: TF("For the mod {0} it sets options the mod no longer has: {1}.", "Para el mod {0} elige opciones que el mod ya no tiene: {1}.",
                                   Quote(mod.Name), string.Join(", ", missing.Take(6))),
                        fix: T("Glamourer → the design → Mod Associations: set the mod's options again (Update from current) and save.",
                               "Glamourer → el diseño → Mod Associations: vuelve a elegir las opciones del mod (Update from current) y guarda."));
            }

            if (d.AdvancedHairParameters.Count > 0)
                Add(r, "design.hair", Severity.Info, Area.Designs, d.Name, d.Id.ToString(), design: d,
                    detail: TF("It applies advanced hair colours ({0}); they override the normal hair colour and highlights.",
                               "Aplica colores de pelo avanzados ({0}); mandan sobre el color de pelo y las mechas normales.", string.Join(", ", d.AdvancedHairParameters)),
                    fix: T("Fine if on purpose. If the hair doesn't change colour when you pick another, turn these off at the end of the design's Advanced Customization.",
                           "Bien si es a propósito. Si el pelo no cambia de color al elegir otro, desactívalos al final de Advanced Customization del diseño."));
        }

        foreach (var grp in g.Designs.GroupBy(d => (d.Folder.ToLowerInvariant(), d.Name.Trim().ToLowerInvariant())).Where(x => x.Count() > 1))
            foreach (var d in grp)
                Add(r, "design.duplicate", Severity.Warning, Area.Designs, d.Name, d.Id.ToString(), design: d,
                    detail: TF("{0} designs are called {1} in {2}.", "Hay {0} diseños llamados {1} en {2}.", grp.Count(), Quote(d.Name),
                               d.Folder.Length > 0 ? Quote(d.Folder) : T("the root", "la raíz")),
                    fix: T("Delete the old copies or add what makes each one different to the name.",
                           "Borra las copias viejas o añade al nombre lo que diferencia a cada uno."));

        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in g.Designs)
        {
            var parts = d.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 1; i <= parts.Length; i++)
                folders.Add(string.Join('/', parts.Take(i)));
        }
        CaseDuplicates(r, folders, "dfolder.case", Area.Designs);

        if (g.Automation is { } sets)
        {
            var ids = g.Designs.Select(d => d.Id).ToHashSet();
            foreach (var set in sets)
            {
                var missing = set.Designs.Count(id => !ids.Contains(id));
                if (missing > 0)
                    Add(r, "auto.missing", Severity.Error, Area.Designs, set.Name, "auto:" + set.Name,
                        detail: TF("Designs in it that no longer exist: {0}.", "Diseños suyos que ya no existen: {0}.", missing),
                        fix: T("Glamourer → Automation → the set: remove the empty rows or pick another design.",
                               "Glamourer → Automation → el set: quita las filas vacías o elige otro diseño."));
                if (!set.Enabled)
                    Add(r, "auto.disabled", Severity.Info, Area.Designs, set.Name, "autooff:" + set.Name,
                        detail: T("This automation set is disabled.", "Este set de automatización está desactivado."),
                        fix: T("Delete it if you no longer use it.", "Bórralo si ya no lo usas."));
            }
        }
    }

    // ================================================================== helper

    private static void Add(Report r, string rule, Severity sev, Area area, string item, string id, string detail, string fix,
                            ModEntry? mod = null, DesignEntry? design = null, CollectionEntry? collection = null, string? moveTo = null,
                            string? renameTo = null, List<PlannedMove>? split = null, List<Fixes.HairPair>? hair = null)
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
        });
    }
}
