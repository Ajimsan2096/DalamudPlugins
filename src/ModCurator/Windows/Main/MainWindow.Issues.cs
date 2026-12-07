using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using static ModCurator.Text;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    // ================================================================== issues

    /// <summary>The issues of one section (or of all, with <paramref name="section"/> null), grouped by rule, with their fixes.</summary>
    private void DrawIssueList(Report? report, Tab? section)
    {
        if (report == null)
        {
            ImGui.TextWrapped(ReadingText());
            return;
        }

        ImGui.SetNextItemWidth(S(200));
        ImGui.InputTextWithHint("##search", T("search mod, design, folder…", "buscar mod, diseño, carpeta…"), ref search, 200);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(150));
        var sevNames = Enum.GetValues<Severity>().Select(s => T("From ", "Desde ") + Finding.SeverityName(s).ToLowerInvariant()).ToArray();
        ImGui.Combo("##sev", ref minSeverity, sevNames, sevNames.Length);
        if (section == null)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(S(190));
            var areas = new[] { T("All areas", "Todas las áreas") }.Concat(Enum.GetValues<Area>().Select(Finding.AreaName)).ToArray();
            ImGui.Combo("##area", ref areaFilter, areas, areas.Length);
        }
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

        var key = $"{section}\n{search}\n{minSeverity}\n{areaFilter}\n{showIgnored}\n{onlyRule}\n{plugin.IgnoreVersion}\n{plugin.Configuration.ShowInfo}\n{Text.Spanish}";
        if (report != issuesReport || key != issuesKey)
        {
            issuesReport = report;
            issuesKey = key;
            var ignored = plugin.Configuration.Ignored;
            issuesCache = Visible(report).Where(f => f.Severity >= (Severity)minSeverity
                                                     && (section == null ? areaFilter == 0 || (int)f.Area == areaFilter - 1 : SectionOf(f.Rule) == section)
                                                     && (onlyRule == null || f.Rule == onlyRule)
                                                     && Match(search, f.Item, f.Mod?.Path, f.Design?.Path, f.Collection?.Name, f.Detail))
                .GroupBy(f => f.Rule)
                .Select(g => (g.Key, g.Max(f => f.Severity), g.ToList()))
                .OrderByDescending(g => g.Item2).ThenByDescending(g => g.Item3.Count).ToList();
        }

        if (issuesCache.Count == 0)
        {
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextUnformatted(search.Length > 0 || onlyRule != null || minSeverity > 0
                ? T("Nothing to show with these filters.", "Nada que mostrar con estos filtros.")
                : T("Nothing to fix here.", "Aquí no hay nada que arreglar."));
            return;
        }

        var total = issuesCache.Sum(g => g.Items.Count);
        foreach (var (rule, max, items) in issuesCache)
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
                DrawGroupActions(rule, items);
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
            DrawFindingActions(f);
            if (f.Mod != null)
            {
                if (ImGui.Button(T("Open in Penumbra", "Abrir en Penumbra")))
                    plugin.Penumbra.OpenMod(f.Mod.Dir, f.Mod.Name);
                ImGui.SameLine();
            }
            if (f.Design != null)
            {
                if (ImGui.Button(T("Open in Glamourer", "Abrir en Glamourer")))
                    OpenInGlamourer(f.Design);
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
}
