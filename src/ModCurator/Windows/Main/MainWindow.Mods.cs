using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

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

        var filterStart = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(S(220));
        ImGui.InputTextWithHint("##modfilter", T("filter by name, folder, type…", "filtrar por nombre, carpeta, tipo…"), ref modFilter, 200);
        ImGui.SameLine();
        ImGui.Checkbox(T("Only outside their suggested folder", "Solo fuera de su carpeta sugerida"), ref onlyMisplaced);
        ImGui.SameLine();
        ImGui.Checkbox(TF("Hide {0}", "Ocultar {0}", cfg.ArchiveFolder), ref hideArchived);
        plugin.Tutorial.AnchorRect("mods.filter", filterStart, ImGui.GetItemRectMax());

        if (modFolder != null)
        {
            ImGui.SameLine();
            if (Chip(TF("Folder: {0}  ×", "Carpeta: {0}  ×", modFolder.Length == 0 ? RootName : modFolder), Accent, FontAwesomeIcon.Folder, false, "folderfilter"))
                modFolder = null;
            Tooltip(T("Only the mods directly in this folder. Click to show all.", "Solo los mods que están en esta carpeta. Clic para ver todos."));
        }

        var key = $"{modFolder}\n{modFilter}\n{onlyMisplaced}\n{hideArchived}\n{cfg.ArchiveFolder}\n{Text.Language}";
        if (report != modsReport || key != modsKey)
        {
            if (report != modsReport)
                modToggles.Clear();
            modsReport = report;
            modsKey = key;
            modsCache = p.Mods.Where(m =>
            {
                if (modFolder != null && !m.Folder.Equals(modFolder, StringComparison.OrdinalIgnoreCase))
                    return false;
                var sug = report.Suggested.GetValueOrDefault(m.Dir);
                if (modFolder == null && hideArchived && Organizer.InArchive(m.Folder, cfg))
                    return false;
                if (onlyMisplaced && (sug == null || (m.Folder + "/").StartsWith(sug + "/", StringComparison.OrdinalIgnoreCase)))
                    return false;
                return Match(modFilter, m.Name, m.Folder, m.Files.Author, sug, GamePaths.KindName(m.Files.Kind));
            }).ToList();
        }
        var rows = modsCache;

        var selectStart = ImGui.GetCursorScreenPos();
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
                                 .Select(m => (m, report.Suggested[m.Dir], KindsOf(m), false)).ToList(),
                             // The selection is kept if the preview is closed without applying.
                             () => selected.Clear());
            }
        }
        plugin.Tutorial.AnchorRect("mods.select", selectStart, ImGui.GetItemRectMax());
        ImGui.SameLine();
        ImGui.TextColored(Muted, TF("{0} of {1} mods", "{0} de {1} mods", rows.Count, p.Mods.Count));
        plugin.Tutorial.AnchorRect("mods.table", ImGui.GetCursorScreenPos(), ImGui.GetCursorScreenPos() + ImGui.GetContentRegionAvail());

        var mine = p.Collections.FirstOrDefault(c => c.Id == p.PlayerEffective);
        using var table = ImRaii.Table("mods", 8, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.Sortable
                                                  | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Hideable);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("##sel", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.NoHide, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn(T("Mod", "Mod"), ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.NoHide, 3f);
        ImGui.TableSetupColumn(T("Folder", "Carpeta"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Changes", "Cambia"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Size", "Tamaño"), ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, S(64));
        ImGui.TableSetupColumn(T("Author", "Autor"), ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn(T("Suggested", "Sugerida"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(mine != null ? T("Mine", "Mío") : T("On", "Activo"), ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, S(46));
        ImGui.TableHeadersRow();
        if (ImGui.TableGetColumnFlags(7).HasFlag(ImGuiTableColumnFlags.IsHovered) && mine != null)
            ImGui.SetTooltip(TF("Enabled in your collection ({0}). Click a box to turn the mod on or off there.",
                                "Activado en tu colección ({0}). Pulsa una casilla para activar o desactivar el mod ahí.", mine.Name));

        bool IsOn(ModEntry m) => modToggles.TryGetValue(m.Dir, out var t) ? t
            : mine != null ? mine.Settings.TryGetValue(m.Dir, out var set) && set.Enabled
            : report.EnabledSomewhere.Contains(m.Dir);

        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsDirty || !ReferenceEquals(modsSorted, modsCache))
        {
            if (specs.SpecsCount > 0)
            {
                var spec = specs.Specs;
                Func<ModEntry, IComparable> by = spec.ColumnIndex switch
                {
                    2 => m => m.Folder,
                    3 => m => GamePaths.KindName(m.Files.Kind),
                    4 => m => m.Files.Bytes,
                    5 => m => m.Files.Author.Trim(),
                    6 => m => report.Suggested.GetValueOrDefault(m.Dir) ?? "\uffff",
                    7 => m => IsOn(m),
                    _ => m => m.Name,
                };
                var cmp = StringComparer.OrdinalIgnoreCase;
                var keyed = modsCache.Select(m => (m, by(m))).ToList();
                keyed.Sort((a, b) =>
                {
                    var c = a.Item2 is string x && b.Item2 is string y ? cmp.Compare(x, y) : a.Item2.CompareTo(b.Item2);
                    return spec.SortDirection == ImGuiSortDirection.Descending ? -c : c;
                });
                modsCache = keyed.Select(x => x.m).ToList();
                rows = modsCache;
            }
            modsSorted = modsCache;
            specs.SpecsDirty = false;
        }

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
            // Hover actions on the right of the name: open in Penumbra, see its issues.
            var nameW = ImGui.GetContentRegionAvail().X;
            var rowY = ImGui.GetCursorScreenPos().Y;
            var cellPad = ImGui.GetStyle().CellPadding.Y;
            var mouseY = ImGui.GetMousePos().Y;
            var rowHovered = ImGui.IsWindowHovered() && mouseY >= rowY - cellPad && mouseY < rowY + ImGui.GetFrameHeight() + cellPad;
            var actionsW = rowHovered ? ImGui.GetTextLineHeight() * 2 + S(16) : 0;
            if (ImGui.Selectable(Fit(m.Name, nameW - actionsW) + "##open", false, ImGuiSelectableFlags.None, new Vector2(nameW - actionsW, 0)))
                plugin.Penumbra.OpenMod(m.Dir, m.Name);
            if (ImGui.IsItemHovered())
                Tooltip(m.Name + "\n" + T("Click to open it in Penumbra.", "Clic para abrirlo en Penumbra.")
                        + (m.Files.Version.Length > 0 ? "\n" + TF("Version: {0}", "Versión: {0}", m.Files.Version) : string.Empty)
                        + "\n" + TF("{0} game files", "{0} archivos del juego", m.Files.AllPaths.Count)
                        + (m.Files.AllManipulations.Count > 0 ? "\n" + TF("Metadata: {0}", "Metadatos: {0}", string.Join(", ", m.Files.AllManipulations)) : string.Empty));
            if (rowHovered)
            {
                var small = new Vector2(ImGui.GetTextLineHeight() + S(4), ImGui.GetTextLineHeight());
                using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, Vector2.Zero);
                ImGui.SameLine(0, S(4));
                if (FlatIcon(FontAwesomeIcon.ExternalLinkAlt, "open", Accent, small))
                    plugin.Penumbra.OpenMod(m.Dir, m.Name);
                Tooltip(T("Open in Penumbra", "Abrir en Penumbra"));
                ImGui.SameLine(0, S(2));
                if (FlatIcon(FontAwesomeIcon.Bell, "issues", Muted, small))
                    ShowIssues(Tab.Mods, m.Name);
                Tooltip(T("See what is pending for this mod", "Ver lo pendiente de este mod"));
            }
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
            ImGui.TextColored(m.Files.Bytes >= 500L << 20 ? Orange : Muted, m.Files.Bytes > 0 ? FolderStats.Size(m.Files.Bytes) : "—");
            ImGui.TableNextColumn();
            if (m.Files.Author.Trim().Length > 0)
            {
                if (ImGui.Selectable(m.Files.Author.Trim() + "##author"))
                    modFilter = m.Files.Author.Trim();
                Tooltip(T("Click to show only this author's mods.", "Clic para ver solo los mods de este autor."));
            }
            else
            {
                ImGui.TextColored(Muted, "—");
            }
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
            var on = IsOn(m);
            if (mine == null)
            {
                if (on)
                    Icon(FontAwesomeIcon.Check, Green);
            }
            else
            {
                if (ImGui.Checkbox("##on", ref on))
                    ToggleMod(mine, m, on);
                if (ImGui.IsItemHovered())
                    Tooltip(TF("{0} in {1}.", "{0} en {1}.", on ? T("Enabled", "Activado") : T("Disabled", "Desactivado"), mine.Name)
                            + (report.EnabledSomewhere.Contains(m.Dir) && !on ? "\n" + T("Enabled in another collection.", "Activado en otra colección.") : string.Empty));
            }
        });
    }

    /// <summary>Turns a mod on or off in a collection at once (a direct switch, like Penumbra's own checkbox).</summary>
    private void ToggleMod(CollectionEntry collection, ModEntry mod, bool on)
    {
        try
        {
            var ec = plugin.Penumbra.SetEnabled(collection.Id, mod.Dir, mod.Name, on);
            if (ec is 0 or 1)
            {
                modToggles[mod.Dir] = on;
                plugin.Scanner.Request(1500);
            }
            else
            {
                SetStatus(TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", mod.Name, ec), true);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "TrySetMod failed");
            SetStatus(T("Penumbra is not available.", "Penumbra no está disponible."), true);
        }
    }
}
