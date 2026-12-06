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
    private const int MaxFindingsPerGroup = 300;

    private readonly HashSet<string> selected = new(StringComparer.OrdinalIgnoreCase);
    private string modFilter = string.Empty;
    private bool onlyMisplaced;
    private bool hideArchived = true;
    private string designFilter = string.Empty;
    private List<(ModEntry, string)> pendingMoves = new();

    // Filtered lists are rebuilt only when the report or a filter changes, never every frame.
    private Report? issuesReport;
    private string issuesKey = string.Empty;
    private List<(string Rule, Severity Max, List<Finding> Items, List<Finding> Movable)> issuesCache = new();
    private Report? modsReport;
    private string modsKey = string.Empty;
    private List<ModEntry> modsCache = new();
    private Report? designsReport;
    private string designsKey = string.Empty;
    private List<DesignEntry> designsCache = new();
    private Dictionary<Guid, int> designIssues = new();

    private static string FolderOf(string path) => path.LastIndexOf('/') is var i and > 0 ? path[..i] : path;

    private static bool Match(string filter, params string?[] fields) =>
        filter.Length == 0 || fields.Any(f => f != null && f.Contains(filter, StringComparison.OrdinalIgnoreCase));

    /// <summary>Draws only the rows that are on screen (all rows must be one line high).</summary>
    private static void Clipped(int count, Action<int> row)
    {
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(count);
        while (clipper.Step())
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                row(i);
        clipper.End();
        clipper.Destroy();
    }

    private void Move(IReadOnlyCollection<(ModEntry Mod, string To)> moves)
    {
        if (!plugin.StartMoves(moves))
            SetStatus(T("Wait until the current moves finish.", "Espera a que terminen los movimientos en curso."), true);
    }

    // ================================================================== issues

    private void DrawIssues(Report? report)
    {
        if (report == null)
        {
            ImGui.TextWrapped(T("Reading Penumbra and Glamourer…", "Leyendo Penumbra y Glamourer…"));
            return;
        }

        ImGui.SetNextItemWidth(S(200));
        ImGui.InputTextWithHint("##search", T("search mod, design, folder…", "buscar mod, diseño, carpeta…"), ref search, 200);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(150));
        var sevNames = Enum.GetValues<Severity>().Select(s => T("From ", "Desde ") + Finding.SeverityName(s).ToLowerInvariant()).ToArray();
        ImGui.Combo("##sev", ref minSeverity, sevNames, sevNames.Length);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(190));
        var areas = new[] { T("All areas", "Todas las áreas") }.Concat(Enum.GetValues<Area>().Select(Finding.AreaName)).ToArray();
        ImGui.Combo("##area", ref areaFilter, areas, areas.Length);
        ImGui.SameLine();
        ImGui.Checkbox(T("Show ignored", "Ver ignorados"), ref showIgnored);
        if (onlyRule != null)
        {
            ImGui.TextColored(Blue, TF("Only: {0}", "Solo: {0}", Rules.Describe(onlyRule).Title));
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Show all", "Ver todo")))
                onlyRule = null;
        }
        ImGui.Separator();

        var key = $"{search}\n{minSeverity}\n{areaFilter}\n{showIgnored}\n{onlyRule}\n{plugin.IgnoreVersion}\n{plugin.Configuration.ShowInfo}\n{Text.Spanish}";
        if (report != issuesReport || key != issuesKey)
        {
            issuesReport = report;
            issuesKey = key;
            var ignored = plugin.Configuration.Ignored;
            issuesCache = Visible(report).Where(f => f.Severity >= (Severity)minSeverity
                                                     && (areaFilter == 0 || (int)f.Area == areaFilter - 1)
                                                     && (onlyRule == null || f.Rule == onlyRule)
                                                     && Match(search, f.Item, f.Mod?.Path, f.Design?.Path, f.Collection?.Name, f.Detail))
                .GroupBy(f => f.Rule)
                .Select(g => (g.Key, g.Max(f => f.Severity), g.ToList(),
                              g.Where(f => f.MoveTo != null && f.Mod != null && !ignored.Contains(f.Key)).ToList()))
                .OrderByDescending(g => g.Item2).ThenByDescending(g => g.Item3.Count).ToList();
        }

        if (issuesCache.Count == 0)
        {
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextUnformatted(T("Nothing to show with these filters.", "Nada que mostrar con estos filtros."));
            return;
        }

        var total = issuesCache.Sum(g => g.Items.Count);
        foreach (var (rule, max, items, movable) in issuesCache)
        {
            var (title, about) = Rules.Describe(rule);
            var (icon, color) = Look(max);
            using var id = ImRaii.PushId(rule);
            Icon(icon, color);
            ImGui.SameLine();
            var flags = onlyRule == rule || total < 25 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
            if (!ImGui.CollapsingHeader($"{title}  ({items.Count})###{rule}", flags))
                continue;
            using (ImRaii.PushIndent())
            {
                Hint(about);
                if (movable.Count > 1)
                {
                    using (ImRaii.Disabled(plugin.Moving))
                    {
                        if (ImGui.Button(TF("Move all {0}…", "Mover los {0}…", movable.Count)))
                        {
                            pendingMoves = movable.Select(f => (f.Mod!, f.MoveTo!)).ToList();
                            ImGui.OpenPopup("confirmmove");
                        }
                    }
                    Tooltip(T("Each one goes to the folder shown in its row. You can undo it with “Undo last move”. To choose one by one, use the Organize tab.",
                              "Cada uno va a la carpeta que indica su fila. Se puede deshacer con “Deshacer último movimiento”. Para elegir uno a uno, usa la pestaña Ordenar."));
                    DrawConfirmMove();
                }
                for (var i = 0; i < items.Count; i++)
                {
                    if (i == MaxFindingsPerGroup)
                    {
                        Hint(TF("…and {0} more. Use the search to narrow the list.", "…y {0} más. Usa la búsqueda para acotar la lista.", items.Count - i));
                        break;
                    }
                    DrawFinding(items[i]);
                }
            }
            ImGui.Spacing();
        }
    }

    private void DrawConfirmMove()
    {
        using var popup = ImRaii.Popup("confirmmove");
        if (!popup)
            return;
        ImGui.TextUnformatted(TF("Move {0} mods in Penumbra?", "¿Mover {0} mods en Penumbra?", pendingMoves.Count));
        foreach (var (m, to) in pendingMoves.Take(8))
            ImGui.TextColored(Muted, $"{m.Path}  →  {FolderOf(to)}");
        if (pendingMoves.Count > 8)
            ImGui.TextColored(Muted, TF("…and {0} more", "…y {0} más", pendingMoves.Count - 8));
        if (ImGui.Button(T("Move", "Mover")))
        {
            Move(pendingMoves);
            selected.Clear();
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
            ImGui.CloseCurrentPopup();
    }

    private void DrawFinding(Finding f)
    {
        using var id = ImRaii.PushId(f.Key);
        var ignored = plugin.Configuration.Ignored.Contains(f.Key);
        var (icon, color) = Look(f.Severity);
        Icon(icon, ignored ? Muted : color);
        Tooltip(Finding.SeverityName(f.Severity));
        ImGui.SameLine();
        var label = f.Item + (f.Mod != null && f.Mod.Folder.Length > 0 && f.Rule != "mod.tie" ? $"   ·  {f.Mod.Folder}" : string.Empty)
                    + (f.Design != null && f.Design.Folder.Length > 0 ? $"   ·  {f.Design.Folder}" : string.Empty)
                    + (ignored ? T("   (ignored)", "   (ignorado)") : string.Empty);
        using (ImRaii.PushColor(ImGuiCol.Text, Muted, ignored))
        {
            using var node = ImRaii.TreeNode($"{label}###node", ImGuiTreeNodeFlags.SpanAvailWidth);
            if (!node)
                return;
            ImGui.TextWrapped(f.Detail);
            using (ImRaii.PushColor(ImGuiCol.Text, Green))
                ImGui.TextWrapped("→ " + f.Fix);

            if (f.MoveTo != null && f.Mod != null)
            {
                using (ImRaii.Disabled(plugin.Moving))
                {
                    if (ImGui.Button(TF("Move to {0}", "Mover a {0}", FolderOf(f.MoveTo))))
                        Move(new[] { (f.Mod, f.MoveTo) });
                }
                ImGui.SameLine();
            }
            if (f.Mod != null)
            {
                if (ImGui.Button(T("Open in Penumbra", "Abrir en Penumbra")))
                    plugin.Penumbra.OpenMod(f.Mod.Dir, f.Mod.Name);
                ImGui.SameLine();
            }
            if (f.Design != null)
            {
                if (ImGui.Button(T("Open in Glamourer", "Abrir en Glamourer")))
                    plugin.Glamourer.Open(f.Design.Id);
                ImGui.SameLine();
            }
            if (ImGui.Button(ignored ? T("Stop ignoring", "Dejar de ignorar") : T("Ignore", "Ignorar")))
                plugin.Ignore(f.Key, !ignored);
            Tooltip(T("Ignored items are hidden and don't lower the score. “Show ignored” brings them back.",
                      "Lo ignorado se oculta y no baja la nota. “Ver ignorados” lo vuelve a mostrar."));
            ImGui.SameLine();
            if (ImGui.Button(T("Copy", "Copiar")))
                ImGui.SetClipboardText($"{f.Item}\n{f.Detail}\n→ {f.Fix}");
            ImGui.Spacing();
        }
    }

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
        var movableCount = selected.Count == 0 ? 0 : rows.Count(m => selected.Contains(m.Dir) && report.Suggested.ContainsKey(m.Dir));
        using (ImRaii.Disabled(movableCount == 0 || plugin.Moving))
        {
            if (ImGui.Button(TF("Move {0} to their suggested folder…", "Mover {0} a su carpeta sugerida…", movableCount)))
            {
                pendingMoves = rows.Where(m => selected.Contains(m.Dir) && report.Suggested.ContainsKey(m.Dir))
                    .Select(m => (m, $"{report.Suggested[m.Dir]}/{m.Leaf}")).ToList();
                ImGui.OpenPopup("confirmmove");
            }
        }
        DrawConfirmMove();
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
            var kinds = m.Files.Kinds.Count == 0 ? "—" : string.Join(", ", m.Files.Kinds.Select(GamePaths.KindName));
            if (m.Files.Races.Count > 0)
                kinds += " · " + string.Join(", ", m.Files.Races.Select(GamePaths.RaceName));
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
