using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using static ModCurator.Text;

namespace ModCurator.Windows;

/// <summary>Folders tab: what each folder of Penumbra's list holds (mods, types, size, open issues).</summary>
public sealed partial class MainWindow
{
    private List<FolderStat> folderStats = new();
    private List<FolderStat> folderRows = new();
    private Report? folderReport;
    private int folderIgnoreVersion = -1;
    private string folderKey = string.Empty;
    private string folderFilter = string.Empty;
    private bool foldersWithIssues;
    private int folderSort;

    private void DrawFolders(Report? report)
    {
        if (report?.Snapshot.Penumbra is not { } p)
        {
            ImGui.TextWrapped(T("Penumbra is not loaded.", "Penumbra no está cargado."));
            return;
        }

        ImGui.SetNextItemWidth(S(220));
        ImGui.InputTextWithHint("##folderfilter", T("filter by folder or type…", "filtrar por carpeta o tipo…"), ref folderFilter, 200);
        ImGui.SameLine();
        ImGui.Checkbox(T("Only with issues", "Solo con avisos"), ref foldersWithIssues);
        ImGui.SameLine();
        var sorts = new[] { T("Tree", "Árbol"), T("Most mods", "Más mods"), T("Largest", "Más grandes"), T("Most issues", "Más avisos") };
        ImGui.SetNextItemWidth(S(150));
        ImGui.Combo("##foldersort", ref folderSort, sorts, sorts.Length);

        if (report != folderReport || plugin.IgnoreVersion != folderIgnoreVersion)
        {
            folderReport = report;
            folderIgnoreVersion = plugin.IgnoreVersion;
            folderStats = FolderStats.Build(p, report, plugin.Configuration.Ignored);
            folderKey = string.Empty;
        }
        var key = $"{folderFilter}\n{foldersWithIssues}\n{folderSort}\n{Text.Spanish}";
        if (key != folderKey)
        {
            folderKey = key;
            IEnumerable<FolderStat> rows = folderStats.Where(s =>
                (!foldersWithIssues || s.Issues > 0) && Match(folderFilter, s.Path, string.Join(" ", s.Types.Select(t => t.Type))));
            rows = folderSort switch
            {
                1 => rows.OrderByDescending(s => s.Total),
                2 => rows.OrderByDescending(s => s.Bytes),
                3 => rows.OrderByDescending(s => s.Issues).ThenByDescending(s => s.Direct),
                _ => rows,
            };
            folderRows = rows.ToList();
        }
        var root = folderStats.FirstOrDefault(s => s.Path.Length == 0);
        ImGui.SameLine();
        ImGui.TextColored(Muted, TF("{0} folders · {1} mods · {2}", "{0} carpetas · {1} mods · {2}",
                                    folderStats.Count - 1, root?.Total ?? 0, FolderStats.Size(root?.Bytes ?? 0)));
        Hint(T("Size counts the files each mod uses. “Show mods” opens the Mods section filtered to that folder.",
               "El tamaño cuenta los archivos que usa cada mod. “Ver mods” abre la sección Mods filtrada por esa carpeta."));

        using var table = ImRaii.Table("folders", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                     | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Folder", "Carpeta"), ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn(T("Mods (here / total)", "Mods (aquí / total)"), ImGuiTableColumnFlags.WidthStretch, 1.1f);
        ImGui.TableSetupColumn(T("Types here", "Tipos aquí"), ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn(T("Size", "Tamaño"), ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn(T("Issues", "Avisos"), ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("##show", ImGuiTableColumnFlags.WidthFixed, S(90));
        ImGui.TableHeadersRow();

        var tree = folderSort == 0 && folderFilter.Length == 0;
        Clipped(folderRows.Count, i =>
        {
            var s = folderRows[i];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var name = s.Path.Length == 0 ? T("(root)", "(raíz)") : tree ? new string(' ', (s.Depth - 1) * 3) + s.Leaf : s.Path;
            ImGui.TextUnformatted(s.Subfolders > 0 ? TF("{0}  ({1} subfolders)", "{0}  ({1} subcarpetas)", name, s.Subfolders) : name);
            if (tree && ImGui.IsItemHovered() && s.Path.Length > 0)
                ImGui.SetTooltip(s.Path);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Direct == s.Total ? $"{s.Direct}" : $"{s.Direct} / {s.Total}");
            ImGui.TableNextColumn();
            var types = string.Join(" · ", s.Types.Take(4).Select(t => $"{t.Type} {t.Count}")) + (s.Types.Count > 4 ? " …" : string.Empty);
            if (s.Types.Count > 1 && s.Direct >= plugin.Configuration.MixedFolderSize)
                ImGui.TextColored(Orange, types);
            else
                ImGui.TextUnformatted(types);
            if (s.Types.Count > 4 && ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", s.Types.Select(t => $"{t.Type}: {t.Count}")));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Bytes > 0 ? FolderStats.Size(s.Bytes) : "-"); // loc-ok
            ImGui.TableNextColumn();
            if (s.Issues > 0)
                ImGui.TextColored(Orange, s.Issues.ToString());
            else
                ImGui.TextColored(Muted, "0");
            ImGui.TableNextColumn();
            if (s.Direct > 0 && ImGui.SmallButton(T("Show mods", "Ver mods") + $"##f{i}"))
            {
                modFilter = s.Path;
                Go(Tab.Mods, ListSub);
            }
        });
    }
}
