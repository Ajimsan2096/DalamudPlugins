using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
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
        Hint(T("Glamourer has no way for other plugins to move designs: drag them into folders in Glamourer, or rename them as “Folder/Name”.",
               "Glamourer no deja que otros plugins muevan diseños: arrástralos a carpetas en Glamourer, o renómbralos como “Carpeta/Nombre”."));

        using var table = ImRaii.Table("designs", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                     | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Design", "Diseño"), ImGuiTableColumnFlags.WidthStretch, 3f);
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
}
