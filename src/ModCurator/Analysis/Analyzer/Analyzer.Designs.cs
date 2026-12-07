using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

public static partial class Analyzer
{
    // ================================================================== designs

    private static void Designs(Report r, GlamourerState g, PenumbraState? p, Configuration cfg)
    {
        var plan = DesignOrganizer.Plan(g, cfg);
        r.DesignPlan = plan;
        var planned = plan.Moves.ToDictionary(m => m.Design.Id);

        var modsByDir = p?.Mods.ToDictionary(m => m.Dir, StringComparer.OrdinalIgnoreCase);
        var modsByName = p?.Mods.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var d in g.Designs)
        {
            planned.TryGetValue(d.Id, out var move);
            var kind = DesignOrganizer.Key(d) is { } k ? DesignOrganizer.KeyName(k) : null;
            if (d.Folder.Length == 0)
                Add(r, "design.root", Severity.Suggestion, Area.Designs, d.Name, d.Id.ToString(), design: d, designFolder: move?.To,
                    detail: move != null
                        ? TF("The design is not in any folder. It is: {0}. Suggested folder: {1}.", "El diseño no está en ninguna carpeta. Es: {0}. Carpeta sugerida: {1}.", kind, Quote(move.To))
                        : T("The design is not in any folder.", "El diseño no está en ninguna carpeta."),
                    fix: move != null
                        ? T("Use “Move” (preview first, can be undone): Glamourer closes for a moment while the folder is changed.",
                            "Usa “Mover” (con vista previa, se puede deshacer): Glamourer se cierra un momento mientras se cambia la carpeta.")
                        : T("In Glamourer → Designs, drag it into a folder, or rename it as “Folder/Name” to create and move in one step.",
                            "En Glamourer → Designs, arrástralo a una carpeta, o renómbralo como “Carpeta/Nombre” para crearla y moverlo de una vez."));
            else if (move != null)
                Add(r, "design.misfiled", Severity.Suggestion, Area.Designs, d.Name, d.Id.ToString(), design: d, designFolder: move.To,
                    detail: TF("{0}. It is: {1}. Suggested folder: {2}.", "{0}. Es: {1}. Carpeta sugerida: {2}.", move.Reason, kind, Quote(move.To)),
                    fix: T("Use “Move” (preview first, can be undone).", "Usa “Mover” (con vista previa, se puede deshacer)."));
            if (GenericDesign().IsMatch(d.Name.Trim()))
                Add(r, "design.name", Severity.Suggestion, Area.Designs, d.Name, d.Id.ToString(), design: d, renameTo: SuggestDesignName(d),
                    detail: T("It still has the default name.", "Sigue con el nombre por defecto."),
                    fix: T("Use “Rename” and name it after what it is: “Character – Use – Detail”, e.g. “Faith – RP – Winter coat”.",
                           "Usa “Renombrar” y ponle nombre según lo que es: “Personaje – Uso – Detalle”, p. ej. “Faith – RP – Abrigo de invierno”."));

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
                    Add(r, "design.brokenmod", Severity.Error, Area.Designs, d.Name, $"{d.Id}:{a.Directory}:{a.Name}", design: d, association: a,
                        detail: TF("It is associated with the mod {0}, which is not installed.", "Tiene asociado el mod {0}, que no está instalado.", Quote(label)),
                        fix: T("Use “Remove association” (preview first, can be undone), or reinstall the mod.",
                               "Usa “Quitar asociación” (con vista previa, se puede deshacer), o reinstala el mod."));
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
            foreach (var (d, i) in grp.Select((d, i) => (d, i)))
                Add(r, "design.duplicate", Severity.Warning, Area.Designs, d.Name, d.Id.ToString(), design: d,
                    renameTo: i == 0 ? null : $"{d.Name.Trim()} ({i + 1})",
                    detail: TF("{0} designs are called {1} in {2}.", "Hay {0} diseños llamados {1} en {2}.", grp.Count(), Quote(d.Name),
                               d.Folder.Length > 0 ? Quote(d.Folder) : T("the root", "la raíz")),
                    fix: T("Delete the old copies or add what makes each one different to the name.",
                           "Borra las copias viejas o añade al nombre lo que diferencia a cada uno."));

        static string? SuggestDesignName(DesignEntry d)
        {
            var kind = DesignOrganizer.Key(d) switch
            {
                "Outfit" => "Outfit",
                "Look" => "Look",
                "Appearance" => "Appearance",
                "Hair" => "Hair",
                "Mods" => "Mods",
                _ => null,
            };
            if (kind == null)
                return null;
            return d.RaceCode != null ? $"{GamePaths.RaceFolder(d.RaceCode)} – {kind}" : kind;
        }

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
}
