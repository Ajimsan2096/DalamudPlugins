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

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    // ================================================================== home

    private void DrawHome(Report? report)
    {
        Header(FontAwesomeIcon.Home, T("Home", "Inicio"),
               T("Mod Curator reads Penumbra and Glamourer and tells you what to tidy up. It changes something only when you apply it from a preview, and everything can be undone (bottom right).",
                 "Mod Curator lee Penumbra y Glamourer y te dice qué ordenar. Solo cambia algo cuando lo aplicas desde una vista previa, y todo se puede deshacer (abajo a la derecha)."));
        if (report == null)
        {
            AnalysisPanel();
            return;
        }
        using var scroll = ImRaii.Child("##home", Vector2.Zero, false);
        if (!scroll)
            return;
        var s = report.Snapshot;

        var wide = ImGui.GetContentRegionAvail().X > S(620);
        using (var cards = ImRaii.Table("##homecards", wide ? 2 : 1, ImGuiTableFlags.SizingStretchSame))
        {
            if (cards)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                StatusCard("##penumbracard", "Penumbra", PenumbraColor, s.Penumbra?.Version, () => PenumbraCard(report));
                if (!wide)
                    ImGui.TableNextRow();
                ImGui.TableNextColumn();
                StatusCard("##glamourercard", "Glamourer", GlamourerColor, s.Glamourer?.Version, () => GlamourerCard(report));
            }
        }

        ImGui.Spacing();
        var groups = topGroups;
        if (groups.Count == 0)
        {
            ImGui.Spacing();
            using (Card(ImGui.GetContentRegionAvail().X, Green))
            {
                IconText(FontAwesomeIcon.CheckCircle, Green, T("Everything looks tidy", "Todo parece ordenado"));
                ImGui.TextColored(Muted, reminderCount > 0
                    ? TF("Nothing to fix. {0} reminders are there if you want to have a look.", "Nada que arreglar. Tienes {0} recordatorios por si quieres echar un vistazo.", reminderCount)
                    : T("Nothing to fix: enjoy your mods.", "Nada que arreglar: disfruta de tus mods."));
            }
            DrawHomeStats(report);
            return;
        }
        ImGui.Spacing();
        ImGui.TextColored(Accent, T("What to look at first", "Qué mirar primero"));
        ImGui.Separator();
        using (var t = ImRaii.Table("##top", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            if (t)
            {
                ImGui.TableSetupColumn("##sev", ImGuiTableColumnFlags.WidthFixed, S(22));
                ImGui.TableSetupColumn("##rule", ImGuiTableColumnFlags.WidthStretch, 4f);
                ImGui.TableSetupColumn("##where", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                foreach (var (rule, sev, count) in groups.Take(10))
                {
                    var (icon, color) = Look(sev);
                    var section = SectionOf(rule);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    Icon(icon, color);
                    ImGui.TableNextColumn();
                    if (ImGui.Selectable($"{Rules.Describe(rule).Title}  ({count})##{rule}", false, ImGuiSelectableFlags.SpanAllColumns))
                        ShowIssues(section, null, rule);
                    Tooltip(Rules.Describe(rule).About);
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Muted, "→ " + SectionName(section));
                }
            }
        }
        ImGui.Spacing();
        if (IconTextButton(FontAwesomeIcon.ListUl, TF("See all issues ({0})", "Ver todos los avisos ({0})", visibleCount), "allissues"))
            Select(Tab.Issues);
        if (reminderCount > 0)
        {
            ImGui.SameLine(0, S(10));
            ImGui.AlignTextToFramePadding();
            IconText(FontAwesomeIcon.Bell, Muted, TF("and {0} reminders", "y {0} recordatorios", reminderCount), Muted);
            Tooltip(T("Things to keep in mind, not problems: they don't lower the score.", "Cosas a tener en cuenta, no problemas: no bajan la nota."));
        }
        DrawHomeStats(report);
    }

    private static string SectionName(Tab t) => t switch
    {
        Tab.Mods => T("Mods", "Mods"),
        Tab.Folders or Tab.Organize => T("Folders", "Carpetas"),
        Tab.Collections => T("Collections", "Colecciones"),
        Tab.Hair => T("Tools › Dawntrail hair", "Herramientas › Pelo"),
        Tab.Wardrobe => T("Wardrobe", "Vestidor"),
        Tab.Automation => T("Automation", "Automatización"),
        _ => T("Designs", "Diseños"),
    };

    /// <summary>A framed panel for one plugin: name, version, and its content.</summary>
    private static void StatusCard(string id, string name, Vector4 color, (int, int)? version, Action body)
    {
        using var bg = ImRaii.PushColor(ImGuiCol.ChildBg, color with { W = 0.06f });
        using var border = ImRaii.PushColor(ImGuiCol.Border, color with { W = 0.35f });
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6));
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(S(12), S(10)));
        using var child = ImRaii.Child(id, new Vector2(0, ImGui.GetFrameHeightWithSpacing() * 9 + S(28)), true);
        if (!child)
            return;
        ImGui.TextColored(color, name);
        ImGui.SameLine();
        if (version is { } v)
            ImGui.TextColored(Muted, $"API {v.Item1}.{v.Item2}");
        else
            ImGui.TextColored(Orange, T("not loaded", "no está cargado"));
        ImGui.Separator();
        if (version != null)
            body();
    }

    private void PenumbraCard(Report report)
    {
        var p = report.Snapshot.Penumbra!;
        var folders = p.Mods.Select(m => m.Folder).Where(f => f.Length > 0).Distinct().Count();
        ImGui.TextUnformatted(TF("{0} mods · {1} folders · {2} collections", "{0} mods · {1} carpetas · {2} colecciones", p.Mods.Count, folders, p.Collections.Count));
        if (report.Snapshot.PlayerRace is { } race)
            ImGui.TextColored(Muted, TF("You: {0} · collection {1}", "Tú: {0} · colección {1}", GamePaths.RaceName(race),
                                        p.Collections.FirstOrDefault(c => c.Id == p.PlayerEffective)?.Name ?? "—"));
        Score(report, Area.Mods);
        Score(report, Area.Collections);
        ImGui.Spacing();
        SectionLine(Tab.Mods, FontAwesomeIcon.Cubes);
        SectionLine(Tab.Folders, FontAwesomeIcon.FolderTree);
        SectionLine(Tab.Collections, FontAwesomeIcon.LayerGroup);
        SectionLine(Tab.Hair, FontAwesomeIcon.Cut);
    }

    private void GlamourerCard(Report report)
    {
        var g = report.Snapshot.Glamourer!;
        ImGui.TextUnformatted(TF("{0} designs · {1} automation sets", "{0} diseños · {1} sets de automatización", g.Designs.Count, g.Automation?.Count.ToString() ?? "?"));
        ImGui.TextColored(Muted, TF("{0} with a picture · {1} favourites", "{0} con foto · {1} favoritos",
                                    g.Designs.Count(d => plugin.Thumbnails.Has(d.Id)), plugin.Configuration.FavoriteDesigns.Count));
        Score(report, Area.Designs);
        ImGui.Spacing();
        SectionLine(Tab.Wardrobe, FontAwesomeIcon.Tshirt);
        SectionLine(Tab.Designs, FontAwesomeIcon.Swatchbook);
        SectionLine(Tab.Automation, FontAwesomeIcon.Magic);
    }

    private static void Score(Report report, Area area)
    {
        var score = report.Scores.GetValueOrDefault(area, 100);
        var color = score >= 85 ? Green : score >= 60 ? Orange : Red;
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, color with { W = 0.85f }))
            ImGui.ProgressBar(score / 100f, new Vector2(S(140), ImGui.GetTextLineHeight()), $"{score}%");
        ImGui.SameLine();
        ImGui.TextColored(Muted, TF("tidiness · {0}", "orden · {0}", Finding.AreaName(area)));
        Tooltip(T("100% = nothing to fix. Errors weigh most, suggestions little and reminders nothing; ignored items don't count.",
                  "100% = nada que arreglar. Los errores pesan más, las sugerencias poco y los recordatorios nada; lo ignorado no cuenta."));
    }

    /// <summary>A link to a section, with its open issues.</summary>
    private void SectionLine(Tab tab, FontAwesomeIcon icon)
    {
        var has = sectionIssues.TryGetValue(tab, out var n) && n.Count > 0;
        var (sevIcon, color) = has ? Look(n.Max) : (FontAwesomeIcon.CheckCircle, Green);
        // Columns measured from where the line starts (inside a table cell), the icon centred in its own slot.
        var x0 = ImGui.GetCursorPosX();
        float iconW;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            iconW = ImGui.CalcTextSize(icon.ToIconString()).X;
        ImGui.SetCursorPosX(x0 + (S(22) - iconW) / 2);
        Icon(icon, Muted);
        ImGui.SameLine(x0 + S(34));
        if (ImGui.Selectable($"{SectionName(tab)}##go{tab}", false, ImGuiSelectableFlags.None, new Vector2(S(170), 0)))
            Go(tab, has ? IssuesSub : null);
        ImGui.SameLine(x0 + S(214));
        Icon(sevIcon, color);
        ImGui.SameLine(0, S(8));
        ImGui.TextColored(has ? color : Muted, has ? TF("{0} to review", "{0} por revisar", n.Count) : T("all fine", "todo bien"));
        if (sectionReminders.TryGetValue(tab, out var r) && r > 0)
        {
            ImGui.SameLine(0, S(10));
            if (Chip(TF("{0} reminders", "{0} recordatorios", r), Muted, FontAwesomeIcon.Bell, false, $"rem{tab}"))
                Go(tab, IssuesSub);
            Tooltip(T("Things to keep in mind, not problems: they don't lower the score.", "Cosas a tener en cuenta, no problemas: no bajan la nota."));
        }
    }
}
