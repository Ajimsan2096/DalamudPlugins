using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    // ================================================================== designs

    private void DrawDesigns(Report? report)
    {
        if (report?.Snapshot.Glamourer is not { } g)
        {
            ImGui.TextWrapped(T("Glamourer is not loaded.", "Glamourer no está cargado."));
            return;
        }
        ImGui.SetNextItemWidth(S(240));
        ImGui.InputTextWithHint("##designfilter", T("filter by name, folder, tag, mod…", "filtrar por nombre, carpeta, etiqueta, mod…"), ref designFilter, 200);
        plugin.Tutorial.Anchor("designs.filter");
        var key = $"{designFilter}\n{plugin.IgnoreVersion}";
        if (report != designsReport || key != designsKey)
        {
            designsReport = report;
            designsKey = key;
            designIssues = report.Findings.Where(f => f.Design != null && !plugin.Configuration.Ignored.Contains(f.Key))
                .GroupBy(f => f.Design!.Id).ToDictionary(x => x.Key, x => x.Count());
            designsCache = g.Designs.Where(d => Match(designFilter, d.Name, d.Folder, string.Join(' ', d.Tags), string.Join(' ', d.Mods.Select(m => m.Name)))).ToList();
        }
        var rows = designsCache;
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, TF("{0} of {1} designs", "{0} de {1} diseños", rows.Count, g.Designs.Count));

        ImGui.Spacing();
        using var cell = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, new Vector2(S(6), S(5)));
        using var table = ImRaii.Table("designs", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.PadOuterX
                                                     | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Design", "Diseño"), ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, 3f);
        ImGui.TableSetupColumn(T("Type", "Tipo"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Folder", "Carpeta"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Tags", "Etiquetas"), ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoSort, 1.5f);
        ImGui.TableSetupColumn(T("Mods", "Mods"), ImGuiTableColumnFlags.WidthFixed, S(56));
        ImGui.TableSetupColumn(T("Issues", "Pendientes"), ImGuiTableColumnFlags.WidthFixed, S(60));
        ImGui.TableHeadersRow();
        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsDirty || !ReferenceEquals(designsSorted, designsCache))
        {
            if (specs.SpecsCount > 0)
            {
                var spec = specs.Specs;
                Func<DesignEntry, IComparable> by = spec.ColumnIndex switch
                {
                    1 => d => DesignType(d),
                    2 => d => d.Folder,
                    4 => d => d.Mods.Count,
                    5 => d => designIssues.GetValueOrDefault(d.Id),
                    _ => d => d.Name,
                };
                designsCache = (spec.SortDirection == ImGuiSortDirection.Descending ? designsCache.OrderByDescending(by) : designsCache.OrderBy(by)).ToList();
                rows = designsCache;
            }
            designsSorted = designsCache;
            specs.SpecsDirty = false;
        }
        Clipped(rows.Count, i =>
        {
            var d = rows[i];
            using var id = ImRaii.PushId(d.Id.ToString());
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var (icon, color) = DesignLook(d);
            Icon(icon, color);
            ImGui.SameLine(0, S(8));
            if (ImGui.Selectable(d.Name + "##open", false))
                OpenInGlamourer(d);
            if (ImGui.IsItemHovered())
                Tooltip(T("Click to open it in Glamourer.", "Clic para abrirlo en Glamourer.")
                        + (d.Mods.Count > 0 ? "\n" + TF("Mods: {0}", "Mods: {0}", string.Join(", ", d.Mods.Select(m => m.Name))) : string.Empty));
            ImGui.TableNextColumn();
            var type = DesignOrganizer.Key(d) is null ? DesignType(d) : DesignTypeName(d);
            Chip(type, color, id: "type");
            if (d.RaceCode is { } code && RaceFamilies.Of(code) is { } race)
            {
                ImGui.SameLine(0, S(4));
                var male = RaceFamilies.Gender(code) == 'M';
                Chip($"{race} {(male ? "♂" : "♀")}", male ? Blue : Pink, id: "race");
            }
            ImGui.TableNextColumn();
            if (d.Folder.Length == 0)
            {
                IconText(FontAwesomeIcon.ExclamationTriangle, Orange, T("(root)", "(raíz)"), Orange);
            }
            else
            {
                IconText(FontAwesomeIcon.Folder, Accent with { W = 0.6f }, d.Folder.Replace("/", " › "), Muted);
            }
            ImGui.TableNextColumn();
            var firstTag = true;
            foreach (var tag in d.Tags.Take(3))
            {
                if (!firstTag)
                    ImGui.SameLine(0, S(4));
                firstTag = false;
                Chip(tag, Teal, id: "tag" + tag);
            }
            ImGui.TableNextColumn();
            if (d.Mods.Count > 0)
            {
                Pill(d.Mods.Count, Purple);
                Tooltip(string.Join("\n", d.Mods.Select(m => m.Name)));
            }
            ImGui.TableNextColumn();
            if (designIssues.TryGetValue(d.Id, out var n))
            {
                if (Chip(n.ToString(), Orange, FontAwesomeIcon.ExclamationTriangle, id: "issues"))
                    ShowIssues(Tab.Designs, d.Name);
                Tooltip(T("Show its issues.", "Ver sus pendientes."));
            }
        });
    }

    private List<DesignEntry>? designsSorted;

    /// <summary>Icon and colour of a design by what it applies.</summary>
    private static (FontAwesomeIcon Icon, Vector4 Color) DesignLook(DesignEntry d) => DesignOrganizer.Key(d) switch
    {
        "Outfit" => (FontAwesomeIcon.Tshirt, Pink),
        "Appearance" => (FontAwesomeIcon.UserEdit, Purple),
        "Look" => (FontAwesomeIcon.UserTie, Accent),
        "Hair" => (FontAwesomeIcon.Cut, Teal),
        null => (FontAwesomeIcon.QuestionCircle, Muted),
        _ => (FontAwesomeIcon.Cubes, Blue),
    };

    /// <summary>The type of a design without the race (the race has its own chip).</summary>
    private static string DesignTypeName(DesignEntry d) => DesignOrganizer.Key(d) switch
    {
        "Outfit" => T("Outfit", "Ropa"),
        "Appearance" => T("Appearance", "Apariencia"),
        "Look" => T("Full look", "Look completo"),
        "Hair" => T("Hair", "Pelo"),
        _ => T("Mods", "Mods"),
    };

    private static string DesignType(DesignEntry d)
    {
        if (DesignOrganizer.Key(d) is not { } key)
            return d.DataRead ? T("nothing applied", "no aplica nada") : "?";
        var name = key switch
        {
            "Outfit" => T("Outfit", "Ropa"),
            "Appearance" => T("Appearance", "Apariencia"),
            "Look" => T("Full look", "Look completo"),
            "Hair" => T("Hair", "Pelo"),
            _ => T("Mods", "Mods"),
        };
        return d.RaceCode is { } code && RaceFamilies.Of(code) is { } race ? $"{name} · {race} {RaceFamilies.Gender(code)}" : name;
    }

    /// <summary>
    /// The Glamourer bridge, always visible: what each type of design goes to (learnt from the user's folders or a
    /// default), how changes are applied, and the button to organize.
    /// </summary>
    private void DrawDesignBridge(Report report, GlamourerState g)
    {
        var dplan = report.DesignPlan;
        if (dplan == null)
        {
            Hint(T("Reading the designs…", "Leyendo los diseños…"));
            return;
        }

        using (ImRaii.Disabled(plugin.Designs.Busy || dplan.Moves.Count == 0))
        {
            if (ImGui.Button(dplan.Moves.Count > 0
                    ? TF("Organize {0} designs…", "Ordenar {0} diseños…", dplan.Moves.Count)
                    : T("Organize designs…", "Ordenar diseños…")))
                PreviewDesignPlan(dplan);
        }
        plugin.Tutorial.Anchor("designs.organize");
        Tooltip(T("Designs in the root (and appearance designs in another race's folder) go to the folder of their type, learnt from your folders. Preview first; can be undone.",
                  "Los diseños de la raíz (y los de apariencia en la carpeta de otra raza) van a la carpeta de su tipo, aprendida de tus carpetas. Con vista previa; se puede deshacer."));
        ImGui.SameLine();
        if (dplan.Moves.Count == 0)
            ImGui.TextColored(Green, T("Every design is already in its place.", "Todos los diseños ya están en su sitio."));
        else
            ImGui.TextColored(Orange, TF("{0} designs to move ({1} in their place).", "{0} diseños por mover ({1} en su sitio).", dplan.Moves.Count, dplan.Kept));
        if (dplan.Unclear > 0)
            Hint(TF("{0} designs apply nothing Mod Curator can read and are left where they are.",
                    "{0} diseños no aplican nada que Mod Curator pueda leer y se quedan donde están.", dplan.Unclear));

        using (var t = ImRaii.Table("designhomes", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            if (t)
            {
                ImGui.TableSetupColumn(T("Type", "Tipo"), ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableSetupColumn(T("Designs", "Diseños"), ImGuiTableColumnFlags.WidthFixed, S(60));
                ImGui.TableSetupColumn(T("Goes to", "Va a"), ImGuiTableColumnFlags.WidthStretch, 3f);
                ImGui.TableHeadersRow();
                foreach (var (key, _) in DesignOrganizer.Folders)
                {
                    var (folder, learnt) = dplan.Homes[key];
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(DesignOrganizer.KeyName(key));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(dplan.Counts.GetValueOrDefault(key).ToString());
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(folder);
                    ImGui.SameLine();
                    ImGui.TextColored(learnt ? Green : Muted, learnt ? T("(your folder)", "(tu carpeta)") : T("(default; rename it in Settings)", "(por defecto; cámbiala en Ajustes)"));
                }
                foreach (var (race, folder) in dplan.RaceHomes)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(TF("Designs of {0} (character)", "Diseños de {0} (personaje)", race));
                    ImGui.TableNextColumn();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(folder);
                    ImGui.SameLine();
                    ImGui.TextColored(Green, T("(your folder)", "(tu carpeta)"));
                }
            }
        }

        Hint(plugin.Glamourer.CanUpdate
            ? T("Names and mod associations change live. To move designs between folders Glamourer closes for a moment (Glamourer only reads folders when it starts); the files are backed up first.",
                "Los nombres y los mods asociados cambian en vivo. Para mover diseños de carpeta Glamourer se cierra un momento (solo lee las carpetas al arrancar); antes se hace copia de los archivos.")
            : T("Your Glamourer can't change designs live, so every change closes it for a moment: Mod Curator backs up and edits the design files and opens it again.",
                "Tu Glamourer no puede cambiar diseños en vivo, así que cada cambio lo cierra un momento: Mod Curator hace copia, edita los archivos de los diseños y lo vuelve a abrir."));
        Hint(T("Renaming designs and removing broken mod associations: buttons in the Issues sub-tab.",
               "Renombrar diseños y quitar asociaciones a mods que no existen: botones en la sub-pestaña Pendientes."));
        ImGui.Spacing();
    }
}
