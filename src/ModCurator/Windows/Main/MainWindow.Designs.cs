using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;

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
        ImGui.TextColored(Muted, TF("{0} of {1} designs", "{0} de {1} diseños", rows.Count, g.Designs.Count));
        ImGui.SameLine();
        DrawViewSwitch();
        if (plugin.Configuration.DesignGallery)
        {
            DrawWardrobe(rows);
            return;
        }
        DrawDesignBridge(report, g);

        using var table = ImRaii.Table("designs", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                     | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Design", "Diseño"), ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn(T("Type", "Tipo"), ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn(T("Folder", "Carpeta"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Tags", "Etiquetas"), ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn(T("Mods", "Mods"), ImGuiTableColumnFlags.WidthFixed, S(50));
        ImGui.TableSetupColumn(T("Issues", "Avisos"), ImGuiTableColumnFlags.WidthFixed, S(56));
        ImGui.TableHeadersRow();
        Clipped(rows.Count, i =>
        {
            var d = rows[i];
            using var id = ImRaii.PushId(d.Id.ToString());
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (ImGui.Selectable(d.Name + "##open", false))
                plugin.Glamourer.Open(d.Id);
            if (ImGui.IsItemHovered())
                Tooltip(T("Click to open it in Glamourer.", "Clic para abrirlo en Glamourer.")
                        + (d.Mods.Count > 0 ? "\n" + TF("Mods: {0}", "Mods: {0}", string.Join(", ", d.Mods.Select(m => m.Name))) : string.Empty));
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, DesignType(d));
            ImGui.TableNextColumn();
            ImGui.TextColored(d.Folder.Length == 0 ? Orange : Muted, d.Folder.Length == 0 ? T("(root)", "(raíz)") : d.Folder);
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, string.Join(", ", d.Tags));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(d.Mods.Count > 0 ? d.Mods.Count.ToString() : "");
            ImGui.TableNextColumn();
            if (designIssues.TryGetValue(d.Id, out var n))
            {
                if (ImGui.SmallButton($"{n}##issues"))
                {
                    search = d.Name;
                    onlyRule = null;
                    forceTab = Tab.Issues;
                }
                Tooltip(T("Show its issues.", "Ver sus avisos."));
            }
        });
    }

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
        if (!ImGui.CollapsingHeader(T("Organize designs (Glamourer bridge)", "Ordenar diseños (puente con Glamourer)") + "###designbridge", ImGuiTreeNodeFlags.DefaultOpen))
            return;
        using var indent = ImRaii.PushIndent();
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
        Hint(T("Renaming designs and removing broken mod associations: buttons in the Issues tab (Designs area).",
               "Renombrar diseños y quitar asociaciones a mods que no existen: botones en la pestaña Problemas (zona Diseños)."));
        ImGui.Spacing();
    }
}
