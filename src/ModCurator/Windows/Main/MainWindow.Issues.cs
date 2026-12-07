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

public sealed partial class MainWindow
{
    // ================================================================== issues

    private const int IssuePage = 40;

    /// <summary>The kind of issue picked on the left of the issue list.</summary>
    private string? issueRule;
    /// <summary>How many issues of the picked kind are shown (more with “Show more”).</summary>
    private int issueShown = IssuePage;
    /// <summary>Issues whose details are unfolded.</summary>
    private readonly HashSet<string> openFindings = new();

    /// <summary>
    /// The issues of one section (or of all, with <paramref name="section"/> null): the kinds of issue on the left,
    /// the issues of the picked kind on the right, each a compact row that unfolds into its details and fixes.
    /// </summary>
    private void DrawIssueList(Report? report, Tab? section)
    {
        if (report == null)
        {
            AnalysisPanel();
            return;
        }

        // ---------------------------------------------------------------- filters
        ImGui.SetNextItemWidth(S(220));
        ImGui.InputTextWithHint("##search", T("search mod, design, folder…", "buscar mod, diseño, carpeta…"), ref search, 200);
        plugin.Tutorial.Anchor("issues.search");
        ImGui.SameLine();
        var sevStart = ImGui.GetCursorScreenPos();
        Segmented("sev", ref minSeverity,
                  new[] { T("All", "Todo"), T("Suggestions+", "Sugerencias+"), T("Warnings+", "Avisos+"), T("Problems", "Problemas") },
                  new[] { Accent, Look(Severity.Suggestion).Color, Look(Severity.Warning).Color, Look(Severity.Error).Color });
        Tooltip(T("Which issues to show: all, or only from this severity up.", "Qué mostrar: todo, o solo desde esta gravedad."));
        if (section == null)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(S(190));
            var areas = new[] { T("All areas", "Todas las áreas") }.Concat(Enum.GetValues<Area>().Select(Finding.AreaName)).ToArray();
            ImGui.Combo("##area", ref areaFilter, areas, areas.Length);
        }
        plugin.Tutorial.AnchorRect("issues.severity", sevStart, ImGui.GetItemRectMax());
        ImGui.SameLine();
        ImGui.Checkbox(T("Show ignored", "Ver ignorados"), ref showIgnored);
        plugin.Tutorial.Anchor("issues.ignored");

        var key = $"{section}\n{search}\n{minSeverity}\n{areaFilter}\n{showIgnored}\n{plugin.IgnoreVersion}\n{plugin.Configuration.ShowInfo}\n{Text.Language}";
        if (report != issuesReport || key != issuesKey)
        {
            issuesReport = report;
            issuesKey = key;
            issuesCache = Visible(report).Where(f => f.Severity >= (Severity)minSeverity
                                                     && (section == null ? areaFilter == 0 || (int)f.Area == areaFilter - 1 : SectionOf(f.Rule) == section)
                                                     && Match(search, f.Item, f.Mod?.Path, f.Design?.Path, f.Collection?.Name, f.Detail))
                .GroupBy(f => f.Rule)
                .Select(g => (g.Key, g.Max(f => f.Severity), g.ToList()))
                .OrderByDescending(g => g.Item2).ThenByDescending(g => g.Item3.Count).ToList();
        }
        ImGui.Spacing();

        if (issuesCache.Count == 0)
        {
            using (Card(ImGui.GetContentRegionAvail().X, Green))
            {
                IconText(FontAwesomeIcon.CheckCircle, Green, search.Length > 0 || minSeverity > 0
                    ? T("Nothing to show with these filters.", "Nada que mostrar con estos filtros.")
                    : T("Nothing to fix here.", "Aquí no hay nada que arreglar."));
            }
            return;
        }

        // A rule asked for from elsewhere (Home, a badge) is picked once, then the user picks freely.
        if (onlyRule != null)
        {
            if (issuesCache.Any(g => g.Rule == onlyRule))
                PickRule(onlyRule);
            onlyRule = null;
        }
        if (issueRule == null || issuesCache.All(g => g.Rule != issueRule))
            PickRule(issuesCache[0].Rule);

        var avail = ImGui.GetContentRegionAvail();
        var leftW = Math.Clamp(avail.X * 0.32f, S(200), S(290));
        using (var left = ImRaii.Child("##rules", new Vector2(leftW, 0), false))
        {
            if (left)
            {
                plugin.Tutorial.AnchorWindow("issues.rules");
                DrawRuleList();
            }
        }
        ImGui.SameLine(0, S(10));
        using (var right = ImRaii.Child("##findings", Vector2.Zero, false))
        {
            if (right)
            {
                plugin.Tutorial.AnchorWindow("issues.findings");
                var group = issuesCache.First(g => g.Rule == issueRule);
                DrawRuleFindings(group.Rule, group.Max, group.Items);
            }
        }
    }

    private void PickRule(string rule)
    {
        if (issueRule == rule)
            return;
        issueRule = rule;
        issueShown = IssuePage;
    }

    /// <summary>The kinds of issue: severity icon, title and count; click to show them on the right.</summary>
    private void DrawRuleList()
    {
        var total = issuesCache.Where(g => g.Max > Severity.Info).Sum(g => g.Items.Count);
        var reminders = issuesCache.Where(g => g.Max == Severity.Info).Sum(g => g.Items.Count);
        if (total > 0)
            Caption(TF("{0} issues", "{0} pendientes", total));
        ImGui.Spacing();
        var remindersShown = false;
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetTextLineHeight() + S(14);
        foreach (var (rule, max, items) in issuesCache)
        {
            if (max == Severity.Info && !remindersShown)
            {
                // Reminders go last, under their own title: they are not problems.
                remindersShown = true;
                if (total > 0)
                    ImGui.Dummy(new Vector2(0, S(8)));
                Caption(TF("{0} reminders", "{0} recordatorios", reminders));
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Muted with { W = Muted.W * 0.8f }, T("Not problems: just things to keep in mind.", "No son problemas: solo cosas a tener en cuenta."));
                ImGui.PopTextWrapPos();
                ImGui.Spacing();
            }
            using var id = ImRaii.PushId(rule);
            var (title, _) = Rules.Describe(rule);
            var (icon, color) = Look(max);
            var picked = rule == issueRule;
            var p = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##rule", new Vector2(w, h)))
                PickRule(rule);
            var hovered = ImGui.IsItemHovered();
            var dl = ImGui.GetWindowDrawList();
            if (picked || hovered)
                dl.AddRectFilled(p, p + new Vector2(w, h), ImGui.GetColorU32((picked ? color : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]) with { W = picked ? 0.14f : 0.05f }), S(6));
            if (picked)
                dl.AddRectFilled(p + new Vector2(0, S(5)), p + new Vector2(S(3), h - S(5)), ImGui.GetColorU32(color), S(2));
            var y = p.Y + (h - ImGui.GetTextLineHeight()) / 2;
            using (ImRaii.PushFont(UiBuilder.IconFont))
                dl.AddText(new Vector2(p.X + S(10), y), ImGui.GetColorU32(color), icon.ToIconString());
            // Count pill on the right, title fitted between.
            var count = items.Count.ToString();
            var cw = ImGui.CalcTextSize(count).X + S(14);
            var cx = p.X + w - cw - S(6);
            dl.AddRectFilled(new Vector2(cx, y - S(1)), new Vector2(cx + cw, y + ImGui.GetTextLineHeight() + S(1)), ImGui.GetColorU32(color with { W = 0.18f }), S(9));
            dl.AddText(new Vector2(cx + S(7), y), ImGui.GetColorU32(color), count);
            var tx = p.X + S(32);
            var text = Fit(title, cx - tx - S(6));
            dl.AddText(new Vector2(tx, y), ImGui.GetColorU32(picked ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted with { W = 0.95f }), text);
            if (hovered && text != title)
                ImGui.SetTooltip(title);
        }
    }

    /// <summary>The picked kind of issue: what it means, buttons for all of them, then one row per issue.</summary>
    private void DrawRuleFindings(string rule, Severity max, List<Finding> items)
    {
        var (title, about) = Rules.Describe(rule);
        var (icon, color) = Look(max);
        using (Card(ImGui.GetContentRegionAvail().X - S(4), color))
        {
            Icon(icon, color);
            ImGui.SameLine(0, S(8));
            ImGui.TextUnformatted(title);
            ImGui.SameLine(0, S(8));
            Pill(items.Count, color, true);
            ImGui.TextColored(Muted, about);
            if (max == Severity.Info)
                IconText(FontAwesomeIcon.Bell, Muted, T("A reminder, not a problem: it doesn't lower the score. Ignore the ones that are on purpose.",
                                                         "Un recordatorio, no un problema: no baja la nota. Ignora los que sean a propósito."), Muted);
            ImGui.Spacing();
            if (rule == "mod.race")
            {
                if (IconTextButton(FontAwesomeIcon.Users, T("Races you play (Settings)", "Razas que juegas (Ajustes)"), "races"))
                    Select(Tab.Settings);
                Tooltip(T("Is a race missing? Add it in Settings and these reminders go away.", "¿Falta alguna raza? Añádela en Ajustes y estos recordatorios desaparecen."));
            }
            DrawGroupActions(rule, items);
        }
        ImGui.Spacing();

        var shown = Math.Min(items.Count, issueShown);
        for (var i = 0; i < shown; i++)
            DrawFinding(items[i]);
        if (shown < items.Count)
        {
            ImGui.Spacing();
            ImGui.TextColored(Muted, TF("Showing {0} of {1}.", "Mostrando {0} de {1}.", shown, items.Count));
            ImGui.SameLine();
            if (IconTextButton(FontAwesomeIcon.AngleDown, TF("Show {0} more", "Mostrar {0} más", Math.Min(IssuePage, items.Count - shown)), "more"))
                issueShown += IssuePage;
            ImGui.SameLine();
            if (IconTextButton(FontAwesomeIcon.AngleDoubleDown, T("Show all", "Mostrar todo"), "moreall"))
                issueShown = int.MaxValue;
        }
        ImGui.Spacing();
    }

    /// <summary>
    /// One issue: a row with its severity, name and folder, quick buttons on the right; click it to unfold what is
    /// wrong, how to fix it and the buttons that do it.
    /// </summary>
    private void DrawFinding(Finding f)
    {
        using var id = ImRaii.PushId(f.Key);
        var ignored = plugin.Configuration.Ignored.Contains(f.Key);
        var open = openFindings.Contains(f.Key);
        var (icon, color) = Look(f.Severity);
        if (ignored)
            color = Muted;
        var folder = f.Mod != null && f.Mod.Folder.Length > 0 && f.Rule != "mod.tie" ? f.Mod.Folder
                     : f.Design != null && f.Design.Folder.Length > 0 ? f.Design.Folder
                     : f.Collection?.Name ?? string.Empty;

        var w = ImGui.GetContentRegionAvail().X - S(4);
        var line = ImGui.GetTextLineHeight();
        var h = (folder.Length > 0 ? line * 2 + S(2) : line) + S(12);
        var btn = ImGui.GetFrameHeight();
        var buttons = 2 + (f.Mod != null || f.Design != null ? 1 : 0);
        var buttonsW = buttons * (btn + S(2)) + S(6);
        var p = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        if (ImGui.InvisibleButton("##row", new Vector2(w - buttonsW, h)))
        {
            if (!openFindings.Add(f.Key))
                openFindings.Remove(f.Key);
            open = !open;
        }
        var hovered = ImGui.IsItemHovered();
        var y = p.Y + S(6);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            dl.AddText(new Vector2(p.X + S(10), p.Y + (h - line) / 2), ImGui.GetColorU32(color), icon.ToIconString());
            dl.AddText(new Vector2(p.X + w - buttonsW - S(16), p.Y + (h - line) / 2), ImGui.GetColorU32(Muted),
                       (open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown).ToIconString());
        }
        var textW = w - buttonsW - S(56);
        var name = Fit(f.Item + (ignored ? T("  (ignored)", "  (ignorado)") : string.Empty), textW);
        dl.AddText(new Vector2(p.X + S(34), y), ImGui.GetColorU32(ignored ? Muted : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), name);
        if (folder.Length > 0)
        {
            float folderW;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                folderW = ImGui.CalcTextSize(FontAwesomeIcon.Folder.ToIconString()).X;
                dl.AddText(new Vector2(p.X + S(34), y + line + S(2)), ImGui.GetColorU32(Muted with { W = 0.5f }), FontAwesomeIcon.Folder.ToIconString());
            }
            dl.AddText(new Vector2(p.X + S(34) + folderW + S(6), y + line + S(2)), ImGui.GetColorU32(Muted), Fit(folder, textW - folderW - S(6)));
        }
        if (hovered && f.Item.Length > 0)
            ImGui.SetTooltip(f.Item);

        // Quick buttons, right-aligned and centred on the row (each placed by hand: SameLine would put them at the
        // top of the row).
        var bx = p.X + w - buttonsW + S(6);
        var by = p.Y + (h - btn) / 2;
        bool QuickButton(FontAwesomeIcon qi, string qid, System.Numerics.Vector4 qc, string tip)
        {
            ImGui.SetCursorScreenPos(new Vector2(bx, by));
            bx += btn + S(2);
            var clicked = FlatIcon(qi, qid, qc, new Vector2(btn));
            Tooltip(tip);
            return clicked;
        }
        if (f.Mod != null)
        {
            if (QuickButton(FontAwesomeIcon.ExternalLinkAlt, "open", PenumbraColor, T("Open in Penumbra", "Abrir en Penumbra")))
                plugin.Penumbra.OpenMod(f.Mod.Dir, f.Mod.Name);
        }
        else if (f.Design != null)
        {
            if (QuickButton(FontAwesomeIcon.ExternalLinkAlt, "open", GlamourerColor, T("Open in Glamourer", "Abrir en Glamourer")))
                OpenInGlamourer(f.Design);
        }
        if (QuickButton(ignored ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash, "ignore", Muted,
                        ignored ? T("Stop ignoring", "Dejar de ignorar")
                                : T("Ignore: hidden and doesn't lower the score. “Show ignored” brings it back.",
                                    "Ignorar: se oculta y no baja la nota. “Ver ignorados” lo vuelve a mostrar.")))
            plugin.Ignore(f.Key, !ignored);
        if (QuickButton(FontAwesomeIcon.Copy, "copy", Muted, T("Copy", "Copiar")))
            ImGui.SetClipboardText($"{f.Item}\n{f.Detail}\n→ {f.Fix}");
        plugin.Tutorial.AnchorFirst("issues.quick", new Vector2(p.X + w - buttonsW + S(6), by), new Vector2(bx, by + btn));
        ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + h));

        // Details: what is wrong, the fix, and the buttons that do it.
        if (open)
        {
            ImGui.Dummy(new Vector2(0, S(2)));
            ImGui.Indent(S(34));
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w - S(48));
            ImGui.TextUnformatted(f.Detail);
            Icon(FontAwesomeIcon.Wrench, Green);
            ImGui.SameLine(0, S(6));
            ImGui.TextColored(Green, f.Fix);
            ImGui.PopTextWrapPos();
            ImGui.Spacing();
            var any = false;
            if (f.MoveTo != null && f.Mod != null)
            {
                using (ImRaii.Disabled(plugin.Moving))
                {
                    if (IconTextButton(FontAwesomeIcon.ArrowRight, TF("Move to {0}", "Mover a {0}", FolderOf(f.MoveTo)), "move"))
                        Move(new[] { (f.Mod, f.MoveTo) });
                }
                ImGui.SameLine();
                any = true;
            }
            if (DrawFindingActions(f) || any)
                ImGui.NewLine();
            ImGui.Unindent(S(34));
            ImGui.Dummy(new Vector2(0, S(4)));
        }
        var end = new Vector2(p.X + w, open ? ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y : p.Y + h);
        dl.ChannelsSetCurrent(0);
        var bg = ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg];
        dl.AddRectFilled(p, end, ImGui.GetColorU32(bg with { W = open ? 0.6f : hovered ? 0.5f : 0.3f }), S(6));
        if (open)
            dl.AddRect(p, end, ImGui.GetColorU32(color with { W = 0.35f }), S(6));
        dl.ChannelsMerge();
        ImGui.Dummy(new Vector2(0, S(1)));
    }
}
