using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public static partial class Analyzer
{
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
                        : TF("{0}: it is in {1} and changes {2}. Suggested folder: {3}{4}.", "{0}: está en {1} y cambia {2}. Carpeta sugerida: {3}{4}.",
                             move.Reason, Quote(m.Folder), KindList(f), move.To, move.NewFolder ? T(" (new)", " (nueva)") : string.Empty),
                    fix: move.Clash
                        ? T("There is already a mod with this name in that folder: rename one of them first, then move it.",
                            "Ya hay un mod con este nombre en esa carpeta: renombra uno antes de moverlo.")
                        : T("Use “Move” (it can be undone), or Folders › Organize to review all the moves at once.",
                            "Usa “Mover” (se puede deshacer), o Carpetas › Ordenar para revisar todos los movimientos a la vez."));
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
}
