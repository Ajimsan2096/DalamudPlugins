using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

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
        ImGui.Checkbox(T("Only with issues", "Solo con pendientes"), ref foldersWithIssues);
        ImGui.SameLine();
        var sorts = new[] { T("Tree", "Árbol"), T("Most mods", "Más mods"), T("Largest", "Más grandes"), T("Most issues", "Más pendientes") };
        ImGui.SetNextItemWidth(S(150));
        ImGui.Combo("##foldersort", ref folderSort, sorts, sorts.Length);

        if (report != folderReport || plugin.IgnoreVersion != folderIgnoreVersion)
        {
            folderReport = report;
            folderIgnoreVersion = plugin.IgnoreVersion;
            folderStats = FolderStats.Build(p, report, plugin.Configuration.Ignored);
            folderKey = string.Empty;
        }
        var key = $"{folderFilter}\n{foldersWithIssues}\n{folderSort}\n{Text.Language}";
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
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, TF("{0} folders · {1} mods · {2}", "{0} carpetas · {1} mods · {2}",
                                    folderStats.Count - 1, root?.Total ?? 0, FolderStats.Size(root?.Bytes ?? 0)));
        var tree = folderSort == 0 && folderFilter.Length == 0 && !foldersWithIssues;
        if (tree)
        {
            ImGui.SameLine();
            if (FlatIcon(FontAwesomeIcon.PlusSquare, "expandall", Muted))
                foreach (var f in folderStats.Where(f => f.Subfolders > 0))
                    openFolders.Add(f.Path);
            Tooltip(T("Expand all", "Desplegar todo"));
            ImGui.SameLine(0, S(2));
            if (FlatIcon(FontAwesomeIcon.MinusSquare, "collapseall", Muted))
                openFolders.Clear();
            Tooltip(T("Collapse all", "Plegar todo"));
        }
        ImGui.Spacing();

        // Only the rows of open folders (in tree view); the rest is skipped.
        var visible = new List<FolderStat>();
        foreach (var s in folderRows)
        {
            if (s.Path.Length == 0 && (tree || s.Direct == 0))
                continue;
            if (tree && !AncestorsOpen(s.Path))
                continue;
            visible.Add(s);
        }
        var biggest = Math.Max(1, folderStats.Where(s => s.Depth == 1).Select(s => s.Bytes).DefaultIfEmpty(1).Max());

        using var cell = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, new Vector2(S(6), S(5)));
        using var table = ImRaii.Table("folders", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.PadOuterX
                                                     | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Folder", "Carpeta"), ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn(T("Mods", "Mods"), ImGuiTableColumnFlags.WidthFixed, S(80));
        ImGui.TableSetupColumn(T("What's inside", "Qué contiene"), ImGuiTableColumnFlags.WidthStretch, 3.4f);
        ImGui.TableSetupColumn(T("Size", "Tamaño"), ImGuiTableColumnFlags.WidthFixed, S(140));
        ImGui.TableSetupColumn("##issues", ImGuiTableColumnFlags.WidthFixed, S(76));
        ImGui.TableHeadersRow();

        Clipped(visible.Count, i =>
        {
            var s = visible[i];
            using var id = ImRaii.PushId(s.Path);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();

            // Folder: indent, arrow, icon, name.
            var indent = tree ? (s.Depth - 1) * S(16) : 0;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
            var open = openFolders.Contains(s.Path);
            if (tree && s.Subfolders > 0)
            {
                if (FlatIcon(open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, "arrow", Muted, new Vector2(S(20), ImGui.GetTextLineHeight() + S(2))))
                    Toggle(s.Path);
                ImGui.SameLine(0, S(2));
            }
            else if (tree)
            {
                ImGui.Dummy(new Vector2(S(20), 0));
                ImGui.SameLine(0, S(2));
            }
            var mixed = s.Types.Count > 1 && s.Direct >= plugin.Configuration.MixedFolderSize;
            Icon(open ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder, s.Depth <= 1 ? Accent : Accent with { W = 0.6f });
            ImGui.SameLine(0, S(7));
            var name = s.Path.Length == 0 ? T("(root)", "(raíz)") : tree ? s.Leaf : s.Path;
            if (ImGui.Selectable($"{name}##name", false, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap) && tree && s.Subfolders > 0)
                Toggle(s.Path);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(s.Path.Length == 0 ? T("Mods outside any folder.", "Mods fuera de cualquier carpeta.") : s.Path);

            // Mods: here, and with the subfolders.
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(s.Direct > 0 ? s.Direct.ToString() : "·");
            if (s.Total != s.Direct)
            {
                ImGui.SameLine(0, S(4));
                ImGui.TextColored(Muted, $"/ {s.Total}");
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(TF("{0} here, {1} with its subfolders.", "{0} aquí, {1} con sus subcarpetas.", s.Direct, s.Total));

            // Types as chips.
            ImGui.TableNextColumn();
            var first = true;
            foreach (var (type, count) in s.Types.Take(3))
            {
                if (!first)
                    ImGui.SameLine(0, S(4));
                first = false;
                Chip($"{type} {count}", mixed ? Orange : TypeColor(type), id: $"{type}{i}");
            }
            if (s.Types.Count > 3)
            {
                ImGui.SameLine(0, S(4));
                ImGui.TextColored(Muted, $"+{s.Types.Count - 3}");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(string.Join("\n", s.Types.Select(t => $"{t.Type}: {t.Count}")));
            }
            if (mixed && ImGui.IsItemHovered())
                ImGui.SetTooltip(T("Several types mixed in one folder.", "Varios tipos mezclados en una carpeta."));

            // Size with a bar against the largest top folder.
            ImGui.TableNextColumn();
            if (s.Bytes > 0)
            {
                // Text and bar on one line: every row has the same height, so the clipper scrolls smoothly.
                var x0 = ImGui.GetCursorPosX();
                ImGui.TextColored(s.Depth <= 1 ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted, FolderStats.Size(s.Bytes)); // loc-ok
                ImGui.SameLine(x0 + S(62));
                ShareBar((float)s.Bytes / biggest, Accent, Math.Max(S(20), ImGui.GetContentRegionAvail().X));
            }

            // Issues and the link to the mods.
            ImGui.TableNextColumn();
            if (s.Issues > 0)
            {
                Pill(s.Issues, Orange);
                Tooltip(TF("{0} open issues in this folder.", "{0} pendientes en esta carpeta.", s.Issues));
                ImGui.SameLine(0, S(4));
            }
            if (s.Direct > 0)
            {
                if (FlatIcon(FontAwesomeIcon.List, "show", Accent))
                {
                    modFilter = string.Empty;
                    modFolder = s.Path;
                    Go(Tab.Mods, ListSub);
                }
                Tooltip(T("Show its mods in the Mods section.", "Ver sus mods en la sección Mods."));
            }
        });
    }

    private readonly HashSet<string> openFolders = new(StringComparer.OrdinalIgnoreCase);

    private void Toggle(string path)
    {
        if (!openFolders.Remove(path))
            openFolders.Add(path);
    }

    private bool AncestorsOpen(string path)
    {
        for (var cut = path.LastIndexOf('/'); cut > 0; cut = path.LastIndexOf('/', cut - 1))
            if (!openFolders.Contains(path[..cut]))
                return false;
        return true;
    }

    /// <summary>Colour of a type of content, by family: body and face, gear, animations and effects, the rest.</summary>
    private static Vector4 TypeColor(string type)
    {
        var t = type.ToLowerInvariant();
        // Gear first: "Gear: head" contains "ear" and "Equipo: cuerpo" contains "cuerpo", which would read as body.
        if (t.StartsWith("gear") || t.StartsWith("equipo") || t.Contains("outfit") || t.Contains("accessor") || t.Contains("accesorio")
            || t.Contains("earring") || t.Contains("ring") || t.Contains("necklace") || t.Contains("bracelet") || t.Contains("refit"))
            return Pink;
        if (t.Contains("hair") || t.Contains("pelo") || t.Contains("face") || t.Contains("cara") || t.Contains("body") || t.Contains("cuerpo")
            || t.Contains("ear") || t.Contains("oreja") || t.Contains("tail") || t.Contains("cola") || t.Contains("eye") || t.Contains("ojo")
            || t.Contains("skeleton") || t.Contains("esqueleto") || t.Contains("sculpt"))
            return Purple;
        if (t.Contains("emote") || t.Contains("anim") || t.Contains("vfx") || t.Contains("effect") || t.Contains("efecto") || t.Contains("sound") || t.Contains("sonido"))
            return Blue;
        if (t.Contains("outfit") || t.Contains("gear") || t.Contains("head") || t.Contains("legs") || t.Contains("feet") || t.Contains("hands")
            || t.Contains("accessor") || t.Contains("weapon") || t.Contains("ropa") || t.Contains("equipo") || t.Contains("arma") || t.Contains("refit"))
            return Pink;
        return Teal;
    }
}
