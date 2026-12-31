using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Tutorial;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// The frame of the main window: a sidebar grouped by plugin (Penumbra, Glamourer) with the open issues of each
/// section, a common header for every section, sub-tabs inside a section, and a fixed bottom bar with the analysis
/// state, the running tasks and a single undo menu.
/// </summary>
public sealed partial class MainWindow
{

    // Ids of the sub-tabs, to select one from elsewhere (ShowIssues, Go).
    internal const string IssuesSub = "issues";
    internal const string ListSub = "list";
    internal const string OrganizeSub = "organize";
    internal const string TreeSub = "tree";

    private float SidebarWidth => S(196);

    public override void Draw()
    {
        var report = plugin.Scanner.Latest;
        if (report != null)
            RefreshCounts(report);
        forceSub = pendingSub;
        pendingSub = null;
        if (forceTab is { } f)
            Select(f);
        forceTab = null;
        plugin.Tutorial.AnchorWindow("main.window");

        var barHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y + S(4);
        var bodyHeight = Math.Max(S(100), ImGui.GetContentRegionAvail().Y - barHeight);

        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.35f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
        using (var side = ImRaii.Child("##sidebar", new Vector2(SidebarWidth, bodyHeight), false))
        {
            if (side)
            {
                plugin.Tutorial.AnchorWindow("sidebar");
                DrawSidebar(report);
            }
        }
        ImGui.SameLine();
        using (var body = ImRaii.Child("##section", new Vector2(0, bodyHeight), false))
        {
            if (body)
            {
                plugin.Tutorial.AnchorWindow("section");
                DrawSection(report);
            }
        }
        DrawBottomBar(report);
        fileDialog.Draw();
        forceSub = null;
    }

    private void Select(Tab tab)
    {
        if (current == tab)
            return;
        current = tab;
        if (forceSub != IssuesSub)
        {
            search = string.Empty;
            onlyRule = null;
        }
        plugin.Configuration.LastSection = (int)tab;
        plugin.SaveConfig();
    }

    private void DrawSection(Report? report)
    {
        switch (current)
        {
            case Tab.Home: DrawHome(report); break;
            case Tab.Issues: DrawAllIssues(report); break;
            case Tab.Mods: DrawModsSection(report); break;
            case Tab.Folders: DrawFoldersSection(report); break;
            case Tab.Collections: DrawCollectionsSection(report); break;
            case Tab.Tools: DrawToolsSection(report); break;
            case Tab.Wardrobe: DrawWardrobeSection(report); break;
            case Tab.Designs: DrawDesignsSection(report); break;
            case Tab.Automation: DrawAutomationSection(report); break;
            case Tab.Guide:
                Header(FontAwesomeIcon.QuestionCircle, T("Guide", "Guía"),
                       T("How to keep Penumbra and Glamourer tidy, and what Mod Curator checks.", "Cómo tener Penumbra y Glamourer en orden, y qué comprueba Mod Curator."));
                Scroll("##guide", DrawGuide);
                break;
            case Tab.Settings:
                Header(FontAwesomeIcon.Cog, T("Settings", "Ajustes"), T("Language, folders, races and live help.", "Idioma, carpetas, razas y ayuda en directo."));
                Scroll("##settings", DrawSettings);
                break;
        }
    }

    /// <summary>Draws the rest of the section in its own scrolling area.</summary>
    private static void Scroll(string id, Action body)
    {
        using var child = ImRaii.Child(id, Vector2.Zero, false);
        if (child)
            body();
    }

    // ================================================================== sidebar

    private void DrawSidebar(Report? report)
    {
        var penumbra = report?.Snapshot.Penumbra != null;
        var glamourer = report?.Snapshot.Glamourer != null;
        ImGui.Dummy(new Vector2(0, S(4)));
        NavItem(Tab.Home, FontAwesomeIcon.Home, T("Home", "Inicio"), true);

        GroupTitle("PENUMBRA", PenumbraColor, penumbra, report);
        NavItem(Tab.Mods, FontAwesomeIcon.Cubes, T("Mods", "Mods"), penumbra);
        NavItem(Tab.Folders, FontAwesomeIcon.FolderTree, T("Folders", "Carpetas"), penumbra);
        NavItem(Tab.Collections, FontAwesomeIcon.LayerGroup, T("Collections", "Colecciones"), penumbra);

        GroupTitle("GLAMOURER", GlamourerColor, glamourer, report);
        NavItem(Tab.Wardrobe, FontAwesomeIcon.Tshirt, T("Wardrobe", "Vestidor"), glamourer);
        NavItem(Tab.Designs, FontAwesomeIcon.Swatchbook, T("Designs", "Diseños"), glamourer);
        NavItem(Tab.Automation, FontAwesomeIcon.Magic, T("Automation", "Automatización"), glamourer);

        // Settings and help at the bottom of the sidebar.
        var rest = ImGui.GetContentRegionAvail().Y - (ImGui.GetFrameHeight() + S(6) + ImGui.GetStyle().ItemSpacing.Y) * 3 - S(4);
        if (rest > 0)
            ImGui.Dummy(new Vector2(0, rest));
        NavItem(Tab.Tools, FontAwesomeIcon.Toolbox, T("Tools", "Herramientas"), penumbra);
        NavItem(Tab.Settings, FontAwesomeIcon.Cog, T("Settings", "Ajustes"), true);
        NavItem(Tab.Guide, FontAwesomeIcon.QuestionCircle, T("Guide", "Guía"), true);
    }

    private static void GroupTitle(string name, Vector4 color, bool loaded, Report? report)
    {
        ImGui.Dummy(new Vector2(0, S(8)));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + S(10));
        ImGui.TextColored(color with { W = loaded ? 0.95f : 0.4f }, name);
        if (report != null && !loaded)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, T("(not loaded)", "(no cargado)"));
        }
    }

    private void NavItem(Tab tab, FontAwesomeIcon icon, string label, bool enabled)
    {
        // "All issues" is opened from Home: its sidebar entry stays lit.
        var selected = current == tab || tab == Tab.Home && current == Tab.Issues;
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight() + S(6);
        using (ImRaii.PushColor(ImGuiCol.Header, Accent with { W = 0.22f })
                   .Push(ImGuiCol.HeaderHovered, Accent with { W = 0.14f })
                   .Push(ImGuiCol.HeaderActive, Accent with { W = 0.30f }))
        {
            if (ImGui.Selectable($"##nav{tab}", selected, ImGuiSelectableFlags.None, new Vector2(width, height)))
                Select(tab);
        }
        plugin.Tutorial.Anchor("nav." + tab);
        var dl = ImGui.GetWindowDrawList();
        if (selected)
            dl.AddRectFilled(pos, pos + new Vector2(S(3), height), ImGui.GetColorU32(Accent), S(2));
        var textColor = selected ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : enabled ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] with { W = 0.85f } : Muted with { W = 0.4f };
        var y = pos.Y + (height - ImGui.GetTextLineHeight()) / 2;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iw = ImGui.CalcTextSize(icon.ToIconString()).X;
            dl.AddText(new Vector2(pos.X + S(14) + (S(18) - iw) / 2, y), ImGui.GetColorU32(selected ? Accent : textColor with { W = textColor.W * 0.8f }), icon.ToIconString());
        }
        dl.AddText(new Vector2(pos.X + S(40), y), ImGui.GetColorU32(textColor), label);

        if (sectionIssues.TryGetValue(tab, out var n) && n.Count > 0)
        {
            var color = Look(n.Max).Color;
            var text = n.Count > 999 ? "999+" : n.Count.ToString(); // loc-ok
            var size = ImGui.CalcTextSize(text);
            var pad = new Vector2(S(6), S(1));
            var min = new Vector2(pos.X + width - size.X - pad.X * 2 - S(8), pos.Y + (height - size.Y - pad.Y * 2) / 2);
            dl.AddRectFilled(min, min + size + pad * 2, ImGui.GetColorU32(color with { W = 0.22f }), S(8));
            dl.AddText(min + pad, ImGui.GetColorU32(color), text);
        }
        if (ImGui.IsItemHovered() && sectionIssues.TryGetValue(tab, out var h) && h.Count > 0)
            ImGui.SetTooltip(TF("{0} open issues in this section.", "{0} pendientes en esta sección.", h.Count));
    }

    // ================================================================== section frame

    /// <summary>
    /// Common header of a section: icon and title, a short description, and the section's issue count (a button to its
    /// Issues sub-tab) on the right.
    /// </summary>
    private void Header(FontAwesomeIcon icon, string title, string about, Tab? issuesOf = null)
    {
        ImGui.Dummy(new Vector2(0, S(2)));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(Accent, icon.ToIconString());
        ImGui.SameLine();
        ImGui.TextUnformatted(title);
        if (TourContent.TourFor(current) is { } tour)
        {
            ImGui.SameLine(0, S(8));
            if (FlatIcon(FontAwesomeIcon.GraduationCap, "sectiontour", Muted, new Vector2(0, ImGui.GetTextLineHeight() + S(2))))
                plugin.Tutorial.StartTour(tour);
            plugin.Tutorial.Anchor("header.tour");
            Tooltip(T("Guided tour of this section: every part and button, step by step.", "Visita guiada de esta sección: cada parte y cada botón, paso a paso."));
        }
        if (issuesOf is { } tab && sectionIssues.TryGetValue(tab, out var n) && n.Count > 0)
        {
            var (badgeIcon, color) = Look(n.Max);
            var label = TF("{0} issues", "{0} pendientes", n.Count);
            using var font = ImRaii.PushFont(UiBuilder.IconFont);
            var w = ImGui.CalcTextSize(badgeIcon.ToIconString()).X;
            font.Pop();
            w += ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2 + S(6);
            SameLineX(ImGui.GetContentRegionMax().X - w);
            using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(color, 0.16f))
                       .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(color, 0.28f))
                       .Push(ImGuiCol.ButtonActive, PluginTheme.Fill(color, 0.38f))
                       .Push(ImGuiCol.Text, color))
            {
                var start = ImGui.GetCursorScreenPos();
                if (ImGui.Button($"##badge{tab}", new Vector2(w, ImGui.GetTextLineHeight() + S(2))))
                    forceSub = IssuesSub;
                plugin.Tutorial.Anchor("header.issues");
                var dl = ImGui.GetWindowDrawList();
                var x = start.X + ImGui.GetStyle().FramePadding.X;
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    dl.AddText(new Vector2(x, start.Y + S(1)), ImGui.GetColorU32(color), badgeIcon.ToIconString());
                    x += ImGui.CalcTextSize(badgeIcon.ToIconString()).X + S(6);
                }
                dl.AddText(new Vector2(x, start.Y + S(1)), ImGui.GetColorU32(color), label);
            }
            Tooltip(T("Show the issues of this section, with the buttons to fix them.", "Ver lo pendiente de esta sección, con los botones para arreglarlo."));
        }
        using (ImRaii.PushColor(ImGuiCol.Text, Muted))
            ImGui.TextWrapped(about);
        ImGui.Spacing();
        if (plugin.Scanner.Latest != null && current is not (Tab.Settings or Tab.Guide))
            AnalysisBanner();
    }

    /// <summary>
    /// Shown instead of a section while there is no analysis yet: a card that says it is reading, or asks to analyse
    /// (with the button right there), or shows what went wrong.
    /// </summary>
    private void AnalysisPanel()
    {
        var busy = plugin.Scanner.Busy;
        var error = plugin.Scanner.LastError;
        var color = busy ? Blue : error != null ? Red : Accent;
        var width = Math.Min(ImGui.GetContentRegionAvail().X, S(560));
        ImGui.Dummy(new Vector2(0, S(24)));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2));
        using (Card(width, color, true))
        {
            ImGui.Dummy(new Vector2(0, S(4)));
            var icon = busy ? FontAwesomeIcon.Sync : error != null ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Search;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var s = icon.ToIconString();
                var w = ImGui.CalcTextSize(s).X;
                var p = ImGui.GetCursorScreenPos();
                var dl = ImGui.GetWindowDrawList();
                var r = S(22);
                var c = p + new Vector2(r, r);
                dl.AddCircleFilled(c, r, ImGui.GetColorU32(color with { W = 0.18f }));
                if (busy)
                {
                    // A turning arc while it reads.
                    var a = (float)(ImGui.GetTime() * 4 % (Math.PI * 2));
                    dl.PathArcTo(c, r - S(2), a, a + 4.2f, 24);
                    dl.PathStroke(ImGui.GetColorU32(color), ImDrawFlags.None, S(2.5f));
                }
                dl.AddText(c - new Vector2(w, ImGui.GetTextLineHeight()) / 2, ImGui.GetColorU32(color), s);
                ImGui.Dummy(new Vector2(r * 2));
            }
            ImGui.SameLine(0, S(14));
            ImGui.BeginGroup();
            if (busy)
            {
                ImGui.TextColored(color, T("Analysing Penumbra and Glamourer…", "Analizando Penumbra y Glamourer…"));
                ImGui.TextColored(Muted, T("Reading your mods, collections and designs. This takes a few seconds; the sections fill in by themselves.",
                                           "Leyendo tus mods, colecciones y diseños. Tarda unos segundos; las secciones se rellenan solas."));
            }
            else if (error != null)
            {
                ImGui.TextColored(color, T("The analysis failed", "El análisis ha fallado"));
                ImGui.TextColored(Muted, error);
            }
            else
            {
                ImGui.TextColored(color, T("Let's look at your mods and designs", "Vamos a revisar tus mods y diseños"));
                ImGui.TextColored(Muted, T("Mod Curator needs to read Penumbra and Glamourer first. It only reads: nothing changes until you apply something.",
                                           "Mod Curator necesita leer Penumbra y Glamourer primero. Solo lee: nada cambia hasta que apliques algo."));
            }
            ImGui.EndGroup();
            if (!busy)
            {
                ImGui.Spacing();
                AnalyseButton(error != null ? T("Try again", "Reintentar") : T("Analyse now", "Analizar ahora"), "panel");
                ImGui.SameLine(0, S(12));
                AutoToggle();
            }
            ImGui.Dummy(new Vector2(0, S(2)));
        }
    }

    /// <summary>A strip under the section header when the results are out of date or the last analysis failed.</summary>
    private void AnalysisBanner()
    {
        var error = plugin.Scanner.LastError;
        var pending = !plugin.Configuration.AutoAnalyze && plugin.Scanner.ChangesPending;
        if (plugin.Scanner.Busy || error == null && !pending)
            return;
        var color = error != null ? Red : Orange;
        using (Card(ImGui.GetContentRegionAvail().X, color))
        {
            ImGui.AlignTextToFramePadding();
            Icon(error != null ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.History, color);
            ImGui.SameLine(0, S(8));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(color, error != null ? T("The last analysis failed", "El último análisis falló")
                                                   : T("Something changed since the last analysis", "Algo ha cambiado desde el último análisis"));
            ImGui.SameLine(0, S(8));
            ImGui.AlignTextToFramePadding();
            var when = plugin.Scanner.Latest is { } r ? TF("results from {0:HH:mm}", "resultados de las {0:HH:mm}", r.Snapshot.Time) : string.Empty;
            ImGui.TextColored(Muted, error != null ? error : when);
            var label = error != null ? T("Try again", "Reintentar") : T("Analyse now", "Analizar ahora");
            float iconW;
            using (ImRaii.PushFont(UiBuilder.IconFont))
                iconW = ImGui.CalcTextSize(FontAwesomeIcon.Sync.ToIconString()).X;
            var w = iconW + S(6) + ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2;
            SameLineAt(ImGui.GetContentRegionMax().X - w - S(4));
            AnalyseButton(label, "banner");
        }
        ImGui.Spacing();
    }

    private void AnalyseButton(string label, string id)
    {
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.35f)).Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.5f))
                   .Push(ImGuiCol.ButtonActive, PluginTheme.Fill(Accent, 0.65f)))
        {
            if (IconTextButton(FontAwesomeIcon.Sync, label, "analyse" + id))
                plugin.Scanner.Request(0);
        }
        Tooltip(T("Reads Penumbra and Glamourer again and checks everything (also /curator scan).", "Vuelve a leer Penumbra y Glamourer y lo comprueba todo (también /curator scan)."));
    }

    private void AutoToggle()
    {
        ImGui.AlignTextToFramePadding();
        var auto = plugin.Configuration.AutoAnalyze;
        if (ImGui.Checkbox(T("Analyse by itself when something changes", "Analizar solo cuando algo cambie"), ref auto))
        {
            plugin.Configuration.AutoAnalyze = auto;
            plugin.SaveConfig();
            if (auto && plugin.Scanner.ChangesPending)
                plugin.Scanner.Request(200);
        }
    }

    /// <summary>Sub-tabs of a section. The one named in <see cref="forceSub"/> gets selected.</summary>
    private void SubTabs(string id, params (string Id, string Label, Action Body)[] tabs)
    {
        using var bar = ImRaii.TabBar(id);
        if (!bar)
            return;
        foreach (var (sub, label, body) in tabs)
        {
            using var tab = ImRaii.TabItem($"{label}###{sub}", forceSub == sub ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);
            if (!tab)
                continue;
            using var child = ImRaii.Child($"##{id}{sub}", Vector2.Zero, false);
            if (child)
                body();
        }
    }

    /// <summary>Label of a section's Issues sub-tab, with its count.</summary>
    private string IssuesLabel(Tab section) =>
        sectionIssues.TryGetValue(section, out var n) && n.Count > 0 ? TF("Issues ({0})", "Pendientes ({0})", n.Count)
        : sectionReminders.TryGetValue(section, out var r) && r > 0 ? TF("Reminders ({0})", "Recordatorios ({0})", r)
        : T("Issues", "Pendientes");

    /// <summary>A section that needs a plugin that is not loaded.</summary>
    private bool Missing(Report? report, bool penumbra)
    {
        if (report == null)
        {
            AnalysisPanel();
            return true;
        }
        if (penumbra ? report.Snapshot.Penumbra != null : report.Snapshot.Glamourer != null)
            return false;
        Icon(FontAwesomeIcon.PlugCircleXmark, Orange);
        ImGui.SameLine();
        ImGui.TextWrapped(penumbra ? T("Penumbra is not loaded.", "Penumbra no está cargado.") : T("Glamourer is not loaded.", "Glamourer no está cargado."));
        return true;
    }


    // ================================================================== bottom bar

    private void DrawBottomBar(Report? report)
    {
        ImGui.Separator();
        var barStart = ImGui.GetCursorScreenPos();
        var busy = plugin.Scanner.Busy;
        var pending = !plugin.Configuration.AutoAnalyze && plugin.Scanner.ChangesPending;
        var error = plugin.Scanner.LastError;
        var dotColor = error != null ? Red : busy ? Blue : pending ? Orange : report != null ? Green : Muted;
        ImGui.AlignTextToFramePadding();
        Icon(busy ? FontAwesomeIcon.Sync : FontAwesomeIcon.Circle, dotColor);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (error != null)
        {
            // A long error would push the buttons and the undo menu out of the window: cut it, full text on hover.
            var full = TF("Error: {0}", "Error: {0}", error);
            var shown = Fit(full.ReplaceLineEndings(" "), Math.Max(S(120), ImGui.GetContentRegionAvail().X * 0.4f));
            ImGui.TextColored(Red, shown);
            if (shown != full)
                Tooltip(full);
        }
        else if (busy)
            ImGui.TextColored(Muted, T("Analysing…", "Analizando…"));
        else if (pending)
            ImGui.TextColored(Orange, T("Changes since the last analysis", "Hay cambios desde el último análisis"));
        else if (report != null)
            ImGui.TextColored(Muted, TF("Analysed {0:HH:mm}", "Analizado {0:HH:mm}", report.Snapshot.Time));
        if (report != null && error == null)
            Tooltip(TF("Last analysis {0:HH:mm:ss}. Reading Penumbra/Glamourer in the game thread: {1:0} ms; files and rules in the background: {2:0} ms.",
                       "Último análisis {0:HH:mm:ss}. Lectura de Penumbra/Glamourer en el hilo del juego: {1:0} ms; archivos y reglas en segundo plano: {2:0} ms.",
                       report.Snapshot.Time, report.Snapshot.GatherTime.TotalMilliseconds, (report.Snapshot.Duration - report.Snapshot.GatherTime).TotalMilliseconds));
        ImGui.SameLine();
        using (ImRaii.Disabled(busy))
        {
            if (IconTextButton(FontAwesomeIcon.Sync, T("Analyse", "Analizar"), "analyse"))
                plugin.Scanner.Request(0);
        }
        Tooltip(T("Reads Penumbra and Glamourer again and checks everything (also /curator scan).", "Vuelve a leer Penumbra y Glamourer y lo comprueba todo (también /curator scan)."));
        ImGui.SameLine();
        var auto = plugin.Configuration.AutoAnalyze;
        if (ImGui.Checkbox(T("Auto", "Auto"), ref auto))
        {
            plugin.Configuration.AutoAnalyze = auto;
            plugin.SaveConfig();
            if (auto && plugin.Scanner.ChangesPending)
                plugin.Scanner.Request(200);
        }
        plugin.Tutorial.AnchorRect("bottom.analyse", barStart, ImGui.GetItemRectMax());
        Tooltip(T("On: analyses again by itself a moment after you install, move or change mods, or edit designs. Off: only when you press “Analyse” (and once when the game starts). Your own actions here always refresh the results.",
                  "Activado: vuelve a analizar solo poco después de instalar, mover o cambiar mods o editar diseños. Desactivado: solo al pulsar “Analizar” (y una vez al iniciar el juego). Lo que haces aquí siempre actualiza los resultados."));

        DrawTasks();

        // Undo, on the right.
        var undoLabel = T("Undo", "Deshacer");
        using (ImRaii.PushFont(UiBuilder.IconFont))
            undoWidth = ImGui.CalcTextSize(FontAwesomeIcon.Undo.ToIconString() + FontAwesomeIcon.CaretDown.ToIconString()).X;
        undoWidth += ImGui.CalcTextSize(undoLabel).X + ImGui.GetStyle().FramePadding.X * 2 + S(14);
        SameLineAt(ImGui.GetContentRegionMax().X - undoWidth);
        DrawUndoMenu(undoLabel);
    }

    private float undoWidth;

    /// <summary>Running tasks (hair, moves, Glamourer, pictures) as small progress bars in the bottom bar.</summary>
    private void DrawTasks()
    {
        void Bar(float fraction, string text)
        {
            ImGui.SameLine();
            ImGui.ProgressBar(fraction, new Vector2(S(170), 0), text);
        }
        if (plugin.Hair.Checking || plugin.Hair.Fixing)
        {
            var (done, total) = plugin.Hair.Progress;
            Bar(total == 0 ? 0 : (float)done / total,
                plugin.Hair.Fixing ? TF("Hair {0}/{1}", "Pelo {0}/{1}", done, total) : TF("Checking hair {0}/{1}", "Comprobando pelo {0}/{1}", done, total));
        }
        if (plugin.Moving)
        {
            var (done, total) = plugin.MoveProgress;
            Bar(total == 0 ? 0 : (float)done / total, TF("Moving {0}/{1}", "Moviendo {0}/{1}", done, total));
        }
        if (plugin.Studio.Busy || plugin.Thumbnails.Busy)
        {
            var (done, total) = plugin.Studio.Busy ? plugin.Studio.Progress : plugin.Thumbnails.Progress;
            Bar(total == 0 ? 0 : (float)done / total, TF("Pictures {0}/{1}", "Fotos {0}/{1}", done, total));
        }
        if (plugin.Mcdf.Busy)
        {
            Bar(plugin.Mcdf.Progress, plugin.Mcdf.Batch is var (n, all) ? TF("Saving .mcdf {0}/{1}", "Guardando .mcdf {0}/{1}", n, all)
                                       : plugin.Mcdf.Dressing ? T("Loading the design…", "Cargando el diseño…")
                                                           : TF("Saving .mcdf {0}%", "Guardando .mcdf {0}%", (int)(plugin.Mcdf.Progress * 100)));
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Stop", "Parar") + "##mcdfstop"))
                plugin.Mcdf.Stop();
        }
        if (plugin.Designs.Status is { } glamStatus)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Orange, glamStatus);
            if (plugin.Designs.CanCancel)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Stop waiting", "Dejar de esperar") + "##glamcancel"))
                    plugin.Designs.Cancel();
            }
        }
    }

    // ================================================================== undo

    /// <summary>The kinds of change that can be undone, with the name shown in the undo menu.</summary>
    private static IEnumerable<(ChangeKind Kind, string Label)> UndoKinds() => new[]
    {
        (ChangeKind.Move, T("Mod moves", "Movimientos de mods")),
        (ChangeKind.Rename, T("Mod renames", "Renombrados de mods")),
        (ChangeKind.Disable, T("Disabled mods", "Mods desactivados")),
        (ChangeKind.DesignMove, T("Design moves", "Movimientos de diseños")),
        (ChangeKind.DesignRename, T("Design renames", "Renombrados de diseños")),
        (ChangeKind.DesignMods, T("Removed mod associations", "Asociaciones quitadas")),
        (ChangeKind.DesignDelete, T("Deleted designs", "Diseños borrados")),
    };

    private void DrawUndoMenu(string label)
    {
        var steps = UndoKinds().Select(k => (k.Kind, k.Label, Last: plugin.History.Last(k.Kind))).Where(k => k.Last != null).ToList();
        var blocked = plugin.Moving || plugin.Designs.Busy;
        using (ImRaii.Disabled(steps.Count == 0))
        {
            var start = ImGui.GetCursorScreenPos();
            if (ImGui.Button("##undomenu", new Vector2(undoWidth, ImGui.GetFrameHeight())))
                ImGui.OpenPopup("##undo");
            plugin.Tutorial.Anchor("bottom.undo");
            var color = ImGui.GetColorU32(ImGuiCol.Text);
            var dl = ImGui.GetWindowDrawList();
            var pad = ImGui.GetStyle().FramePadding;
            var x = start.X + pad.X;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                dl.AddText(new Vector2(x, start.Y + pad.Y), color, FontAwesomeIcon.Undo.ToIconString());
                x += ImGui.CalcTextSize(FontAwesomeIcon.Undo.ToIconString()).X + S(6);
            }
            dl.AddText(new Vector2(x, start.Y + pad.Y), color, label);
            x += ImGui.CalcTextSize(label).X + S(6);
            using (ImRaii.PushFont(UiBuilder.IconFont))
                dl.AddText(new Vector2(x, start.Y + pad.Y), color, FontAwesomeIcon.CaretDown.ToIconString());
        }
        Tooltip(steps.Count == 0
            ? T("Nothing to undo yet. Every change made from Mod Curator can be undone here, also after restarting the game.",
                "Aún no hay nada que deshacer. Todo cambio hecho desde Mod Curator se puede deshacer aquí, también tras reiniciar el juego.")
            : T("Undo the last change of each kind. Undoing a move only puts back the folder, undoing a rename only the name.",
                "Deshace el último cambio de cada tipo. Deshacer un movimiento solo devuelve la carpeta; deshacer un renombrado, solo el nombre."));

        using var popup = ImRaii.Popup("##undo");
        if (!popup)
            return;
        ImGui.TextColored(Muted, T("Undo the last…", "Deshacer el último…"));
        ImGui.Separator();
        foreach (var (kind, name, last) in steps)
        {
            using var disabled = ImRaii.Disabled(blocked);
            var text = TF("{0}  ·  {1} items  ·  {2:g}", "{0}  ·  {1} elementos  ·  {2:g}", name, last!.Items.Count, last.Time);
            if (ImGui.Selectable($"{text}##undo{kind}") && plugin.Undo(kind, out var result))
            {
                if (result is var (done, error))
                    SetStatus(error ?? (kind == ChangeKind.DesignDelete
                        ? TF("{0} designs restored.", "{0} diseños recuperados.", done)
                        : TF("{0} mods enabled again.", "{0} mods activados de nuevo.", done)), error != null);
            }
            Tooltip(TF("{0} step(s) of this kind can be undone.", "Se pueden deshacer {0} paso(s) de este tipo.", plugin.UndoSteps(kind)));
        }
        if (blocked)
            ImGui.TextColored(Orange, T("Wait until the current task finishes.", "Espera a que termine la tarea en curso."));
    }
}
