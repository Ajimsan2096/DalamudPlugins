using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    // ================================================================== mods

    private void DrawMods(Report? report)
    {
        if (report?.Snapshot.Penumbra is not { } p)
        {
            ImGui.TextWrapped(T("Penumbra is not loaded.", "Penumbra no está cargado."));
            return;
        }
        var cfg = plugin.Configuration;

        ImGui.SetNextItemWidth(S(220));
        ImGui.InputTextWithHint("##modfilter", T("filter by name, folder, type…", "filtrar por nombre, carpeta, tipo…"), ref modFilter, 200);
        ImGui.SameLine();
        ImGui.Checkbox(T("Only outside their suggested folder", "Solo fuera de su carpeta sugerida"), ref onlyMisplaced);
        ImGui.SameLine();
        ImGui.Checkbox(TF("Hide {0}", "Ocultar {0}", cfg.ArchiveFolder), ref hideArchived);

        var key = $"{modFilter}\n{onlyMisplaced}\n{hideArchived}\n{cfg.ArchiveFolder}\n{Text.Spanish}";
        if (report != modsReport || key != modsKey)
        {
            modsReport = report;
            modsKey = key;
            modsCache = p.Mods.Where(m =>
            {
                var sug = report.Suggested.GetValueOrDefault(m.Dir);
                if (hideArchived && Organizer.InArchive(m.Folder, cfg))
                    return false;
                if (onlyMisplaced && (sug == null || (m.Folder + "/").StartsWith(sug + "/", StringComparison.OrdinalIgnoreCase)))
                    return false;
                return Match(modFilter, m.Name, m.Folder, m.Files.Author, sug, GamePaths.KindName(m.Files.Kind));
            }).ToList();
        }
        var rows = modsCache;

        if (ImGui.Button(T("Select shown", "Seleccionar los visibles")))
            foreach (var m in rows)
                selected.Add(m.Dir);
        ImGui.SameLine();
        if (ImGui.Button(T("Clear selection", "Quitar selección")))
            selected.Clear();
        ImGui.SameLine();
        // Only selected mods that are not in their suggested folder yet (the others would be empty moves).
        bool Movable(ModEntry m) => selected.Contains(m.Dir) && report.Suggested.TryGetValue(m.Dir, out var s)
                                    && !(m.Folder + "/").StartsWith(s + "/", StringComparison.OrdinalIgnoreCase);
        var movableCount = selected.Count == 0 ? 0 : rows.Count(Movable);
        using (ImRaii.Disabled(movableCount == 0 || plugin.Moving))
        {
            if (ImGui.Button(TF("Move {0} to their suggested folder…", "Mover {0} a su carpeta sugerida…", movableCount)))
            {
                PreviewMoves(T("Move selected mods", "Mover los mods seleccionados"),
                             T("Each selected mod goes to its suggested folder.", "Cada mod seleccionado va a su carpeta sugerida."),
                             rows.Where(Movable)
                                 .Select(m => (m, report.Suggested[m.Dir], KindsOf(m), false)).ToList());
                selected.Clear();
            }
        }
        ImGui.SameLine();
        ImGui.TextColored(Muted, TF("{0} of {1} mods", "{0} de {1} mods", rows.Count, p.Mods.Count));

        using var table = ImRaii.Table("mods", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                  | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("##sel", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn(T("Mod", "Mod"), ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn(T("Folder", "Carpeta"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Changes", "Cambia"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Suggested", "Sugerida"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("On", "Activo"), ImGuiTableColumnFlags.WidthFixed, S(46));
        ImGui.TableHeadersRow();

        Clipped(rows.Count, i =>
        {
            var m = rows[i];
            using var id = ImRaii.PushId(m.Dir);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var sel = selected.Contains(m.Dir);
            if (ImGui.Checkbox("##s", ref sel))
            {
                if (sel)
                    selected.Add(m.Dir);
                else
                    selected.Remove(m.Dir);
            }
            ImGui.TableNextColumn();
            if (ImGui.Selectable(m.Name + "##open", false))
                plugin.Penumbra.OpenMod(m.Dir, m.Name);
            if (ImGui.IsItemHovered())
                Tooltip(T("Click to open it in Penumbra.", "Clic para abrirlo en Penumbra.")
                        + (m.Files.Author.Length > 0 ? "\n" + TF("Author: {0}", "Autor: {0}", m.Files.Author) : string.Empty)
                        + (m.Files.Version.Length > 0 ? "\n" + TF("Version: {0}", "Versión: {0}", m.Files.Version) : string.Empty)
                        + "\n" + TF("{0} game files", "{0} archivos del juego", m.Files.AllPaths.Count)
                        + (m.Files.AllManipulations.Count > 0 ? "\n" + TF("Metadata: {0}", "Metadatos: {0}", string.Join(", ", m.Files.AllManipulations)) : string.Empty));
            ImGui.TableNextColumn();
            ImGui.TextColored(m.Folder.Length == 0 ? Orange : Muted, m.Folder.Length == 0 ? T("(root)", "(raíz)") : m.Folder);
            ImGui.TableNextColumn();
            var kinds = m.Files.Kinds.Count == 0 && m.Files.Pieces == 0 ? "—" : GamePaths.Describe(m.Files);
            if (m.Files.Races.Count > 0)
                kinds += " · " + string.Join(", ", m.Files.Races.Select(GamePaths.RaceName));
            else if (m.Files.Gender is { } gender)
                kinds += gender == 'M' ? " · ♂" : " · ♀";
            ImGui.TextUnformatted(kinds);
            ImGui.TableNextColumn();
            if (report.Suggested.TryGetValue(m.Dir, out var sug))
            {
                var ok = (m.Folder + "/").StartsWith(sug + "/", StringComparison.OrdinalIgnoreCase);
                ImGui.TextColored(ok ? Green : Blue, sug);
            }
            else
            {
                ImGui.TextColored(Muted, "—");
            }
            ImGui.TableNextColumn();
            if (report.EnabledSomewhere.Contains(m.Dir))
                Icon(FontAwesomeIcon.Check, Green);
        });
    }
}
