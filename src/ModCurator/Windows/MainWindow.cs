using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Windows;

public sealed partial class MainWindow : Window
{
    public enum Tab
    {
        Overview,
        Issues,
        Organize,
        Mods,
        Designs,
        Guide,
        Settings,
    }

    private readonly Plugin plugin;
    private Tab? forceTab;
    private string status = string.Empty;
    private bool statusIsError;

    // Issues filters
    private string search = string.Empty;
    private int minSeverity; // index into Severity, 0 = Info
    private int areaFilter;  // 0 = all, 1.. = Area + 1
    private bool showIgnored;
    private string? onlyRule;

    public MainWindow(Plugin plugin) : base("Mod Curator###ModCuratorMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(560, 380), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(860, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        plugin.MovesFinished += OnMovesFinished;
        plugin.Hair.Finished += (text, error) => SetStatus(text, error);
    }

    private void OnMovesFinished(int moved, string? error) =>
        SetStatus(error != null ? TF("{0} moved. {1}", "{0} movidos. {1}", moved, error) : TF("{0} mods moved.", "{0} mods movidos.", moved), error != null);

    // Counters for the tab label and the overview, rebuilt only when the report or the ignored list changes.
    private Report? countsReport;
    private string countsKey = string.Empty;
    private int visibleCount;
    private List<(string Rule, Severity Sev, int Count)> topGroups = new();

    private void RefreshCounts(Report report)
    {
        var key = $"{plugin.IgnoreVersion}\n{plugin.Configuration.ShowInfo}";
        if (report == countsReport && key == countsKey)
            return;
        countsReport = report;
        countsKey = key;
        var open = Visible(report).Where(f => !plugin.Configuration.Ignored.Contains(f.Key)).ToList();
        visibleCount = Visible(report).Count();
        topGroups = open.GroupBy(f => f.Rule).Select(g => (g.Key, g.Max(f => f.Severity), g.Count()))
            .OrderByDescending(x => x.Item2).ThenByDescending(x => x.Item3).ToList();
    }

    public void Open(Tab tab)
    {
        IsOpen = true;
        forceTab = tab;
    }

    /// <summary>Opens the issues of one mod (from a "new mod" notification).</summary>
    public void ShowMod(string dir)
    {
        var mod = plugin.Scanner.Latest?.Snapshot.Penumbra?.Mods.FirstOrDefault(m => m.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase));
        search = mod?.Name ?? dir;
        onlyRule = null;
        minSeverity = 0;
        areaFilter = 0;
        Open(Tab.Issues);
    }

    private static float S(float px) => px * ImGuiHelpers.GlobalScale;

    private static readonly Vector4 Red = new(1f, 0.47f, 0.47f, 1f);
    private static readonly Vector4 Orange = new(1f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Blue = new(0.40f, 0.78f, 1f, 1f);
    private static readonly Vector4 Green = new(0.45f, 0.90f, 0.55f, 1f);

    private static Vector4 Muted
    {
        get
        {
            var t = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            return t with { W = t.W * 0.68f };
        }
    }

    private static (FontAwesomeIcon Icon, Vector4 Color) Look(Severity s) => s switch
    {
        Severity.Error => (FontAwesomeIcon.TimesCircle, Red),
        Severity.Warning => (FontAwesomeIcon.ExclamationTriangle, Orange),
        Severity.Suggestion => (FontAwesomeIcon.Lightbulb, Blue),
        _ => (FontAwesomeIcon.InfoCircle, Muted),
    };

    private static void Icon(FontAwesomeIcon icon, Vector4 color)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(color, icon.ToIconString());
    }

    private static void Hint(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Muted))
            ImGui.TextWrapped(text);
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered())
        {
            using (ImRaii.Tooltip())
            {
                ImGui.PushTextWrapPos(S(380));
                ImGui.TextUnformatted(text);
                ImGui.PopTextWrapPos();
            }
        }
    }

    private void SetStatus(string text, bool error = false)
    {
        status = text;
        statusIsError = error;
    }

    private ImGuiTabItemFlags TabFlags(Tab t)
    {
        if (forceTab != t)
            return ImGuiTabItemFlags.None;
        return ImGuiTabItemFlags.SetSelected;
    }

    public override void Draw()
    {
        var report = plugin.Scanner.Latest;
        if (report != null)
            RefreshCounts(report);
        DrawToolbar(report);
        ImGui.Separator();

        using var tabs = ImRaii.TabBar("tabs");
        if (!tabs)
            return;
        TabItem(Tab.Overview, T("Overview", "Resumen"), () => DrawOverview(report));
        TabItem(Tab.Issues, report == null ? T("Issues", "Problemas") : $"{T("Issues", "Problemas")} ({visibleCount})###issues", () => DrawIssues(report));
        TabItem(Tab.Organize, report?.Plan is { Moves.Count: > 0 } pl ? $"{T("Organize", "Ordenar")} ({pl.Moves.Count})###organize" : T("Organize", "Ordenar") + "###organize",
                () => DrawOrganize(report));
        TabItem(Tab.Mods, T("Mods", "Mods"), () => DrawMods(report));
        TabItem(Tab.Designs, T("Designs", "Diseños"), () => DrawDesigns(report));
        TabItem(Tab.Guide, T("Good practices", "Buenas prácticas"), DrawGuide);
        TabItem(Tab.Settings, T("Settings", "Ajustes"), DrawSettings);
        forceTab = null;
    }

    private void TabItem(Tab t, string label, Action body)
    {
        var id = label.Contains("###") ? label : $"{label}###{t}";
        using var tab = ImRaii.TabItem(id, TabFlags(t));
        if (!tab)
            return;
        using var child = ImRaii.Child($"##body{t}", Vector2.Zero, false);
        if (child)
            body();
    }

    private void DrawToolbar(Report? report)
    {
        var busy = plugin.Scanner.Busy;
        using (ImRaii.Disabled(busy))
        {
            if (ImGui.Button(busy ? T("Analysing…", "Analizando…") : T("Analyse again", "Volver a analizar")))
                plugin.Scanner.Request(0);
        }
        ImGui.SameLine();
        var auto = plugin.Configuration.AutoAnalyze;
        if (ImGui.Checkbox(T("Automatic", "Automático"), ref auto))
        {
            plugin.Configuration.AutoAnalyze = auto;
            plugin.SaveConfig();
            if (auto && plugin.Scanner.ChangesPending)
                plugin.Scanner.Request(200);
        }
        Tooltip(T("On: analyses again by itself a moment after you install, move or change mods, or edit designs. Off: only when you press “Analyse again” (or /curator scan). Your own actions here (moving, ignoring, settings) always refresh the results.",
                  "Activado: vuelve a analizar solo poco después de instalar, mover o cambiar mods o editar diseños. Desactivado: solo cuando pulsas “Volver a analizar” (o /curator scan). Lo que haces aquí (mover, ignorar, ajustes) siempre actualiza los resultados."));
        ImGui.SameLine();
        using (ImRaii.Disabled(plugin.UndoSteps == 0 || plugin.Moving))
        {
            if (ImGui.Button(plugin.UndoSteps == 0 ? T("Undo move", "Deshacer movimiento")
                                                   : TF("Undo last move ({0})", "Deshacer último movimiento ({0})", plugin.LastUndoSize)))
                plugin.Undo();
        }
        if (plugin.LastDisabledCount > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button(TF("Undo disable ({0})", "Deshacer desactivar ({0})", plugin.LastDisabledCount)))
            {
                var (done, error) = plugin.UndoDisable();
                SetStatus(error == null ? TF("{0} mods enabled again.", "{0} mods activados de nuevo.", done) : error, error != null);
            }
        }
        ImGui.SameLine();
        if (plugin.Hair.Checking || plugin.Hair.Fixing)
        {
            var (done, total) = plugin.Hair.Progress;
            ImGui.ProgressBar(total == 0 ? 0 : (float)done / total, new Vector2(S(190), 0),
                              plugin.Hair.Fixing ? TF("Hair {0}/{1}", "Pelo {0}/{1}", done, total) : TF("Checking hair {0}/{1}", "Comprobando pelo {0}/{1}", done, total));
            ImGui.SameLine();
        }
        if (plugin.Moving)
        {
            var (done, total) = plugin.MoveProgress;
            ImGui.ProgressBar(total == 0 ? 0 : (float)done / total, new Vector2(S(160), 0), TF("Moving {0}/{1}", "Moviendo {0}/{1}", done, total));
            ImGui.SameLine();
        }
        if (report != null)
        {
            var s = report.Snapshot;
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Muted, TF("Last analysis: {0:HH:mm:ss}", "Último análisis: {0:HH:mm:ss}", s.Time));
            Tooltip(TF("Reading Penumbra/Glamourer in the game thread: {0:0} ms. Files and rules in the background: {1:0} ms.",
                       "Lectura de Penumbra/Glamourer en el hilo del juego: {0:0} ms. Archivos y reglas en segundo plano: {1:0} ms.",
                       s.GatherTime.TotalMilliseconds, (s.Duration - s.GatherTime).TotalMilliseconds));
        }
        if (!plugin.Configuration.AutoAnalyze && plugin.Scanner.ChangesPending)
            ImGui.TextColored(Orange, T("Penumbra or Glamourer changed since the last analysis.", "Penumbra o Glamourer han cambiado desde el último análisis."));
        if (plugin.Scanner.LastError is { } e)
            ImGui.TextColored(Red, TF("Error: {0}", "Error: {0}", e));
        if (status.Length > 0)
        {
            ImGui.TextColored(statusIsError ? Red : Green, status);
            ImGui.SameLine();
            if (ImGui.SmallButton("×##status"))
                status = string.Empty;
        }
    }

    private IEnumerable<Finding> Visible(Report report) =>
        report.Findings.Where(f => (showIgnored || !plugin.Configuration.Ignored.Contains(f.Key))
                                   && (plugin.Configuration.ShowInfo || f.Severity > Severity.Info));

    // ================================================================== overview

    private void DrawOverview(Report? report)
    {
        if (report == null)
        {
            if (plugin.Scanner.Busy)
                ImGui.TextWrapped(T("Reading Penumbra and Glamourer…", "Leyendo Penumbra y Glamourer…"));
            else
                ImGui.TextWrapped(T("No analysis yet. Press “Analyse again”.", "Aún no hay análisis. Pulsa “Volver a analizar”."));
            return;
        }
        var s = report.Snapshot;

        ImGui.TextUnformatted(T("Plugins", "Plugins"));
        PluginLine("Penumbra", s.Penumbra?.Version);
        PluginLine("Glamourer", s.Glamourer?.Version);
        Hint(T("Mod Curator only reads them by itself. It changes something only when you apply it from a preview: moving or renaming mods in Penumbra's list, disabling mods that do nothing, or converting pre-Dawntrail hair textures (originals saved). All of it can be undone.",
               "Mod Curator por sí solo solo los lee. Solo cambia algo cuando lo aplicas desde una vista previa: mover o renombrar mods en la lista de Penumbra, desactivar mods que no hacen nada o convertir texturas de pelo pre-Dawntrail (con copia de los originales). Todo se puede deshacer."));
        ImGui.Spacing();

        ImGui.TextUnformatted(T("Tidiness", "Orden"));
        foreach (var area in Enum.GetValues<Area>())
        {
            if (area != Area.Designs && s.Penumbra == null || area == Area.Designs && s.Glamourer == null)
                continue;
            var score = report.Scores.GetValueOrDefault(area, 100);
            var color = score >= 85 ? Green : score >= 60 ? Orange : Red;
            using (ImRaii.PushColor(ImGuiCol.PlotHistogram, color))
                ImGui.ProgressBar(score / 100f, new Vector2(S(220), 0), $"{score}%");
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Finding.AreaName(area));
        }
        Hint(T("100% = nothing to fix. Errors weigh most, suggestions little and information nothing; ignored items don't count.",
               "100% = nada que arreglar. Los errores pesan más, las sugerencias poco y la información nada; lo ignorado no cuenta."));
        ImGui.Spacing();

        if (s.Penumbra is { } p)
        {
            var folders = p.Mods.Select(m => m.Folder).Where(f => f.Length > 0).Distinct().Count();
            ImGui.TextUnformatted(TF("{0} mods in {1} folders ({2} in the root) · {3} collections · {4} mods enabled somewhere",
                                     "{0} mods en {1} carpetas ({2} en la raíz) · {3} colecciones · {4} mods activados en alguna",
                                     p.Mods.Count, folders, p.Mods.Count(m => m.Folder.Length == 0), p.Collections.Count, report.EnabledSomewhere.Count));
            if (s.PlayerRace != null)
                ImGui.TextUnformatted(TF("Your character now: {0} ({1}) · collection: {2}", "Tu personaje ahora: {0} ({1}) · colección: {2}",
                                         GamePaths.RaceName(s.PlayerRace), s.PlayerRace,
                                         p.Collections.FirstOrDefault(c => c.Id == p.PlayerEffective)?.Name ?? "—"));
        }
        if (s.Glamourer is { } g)
            ImGui.TextUnformatted(TF("{0} designs ({1} in the root) · {2} automation sets", "{0} diseños ({1} en la raíz) · {2} sets de automatización",
                                     g.Designs.Count, g.Designs.Count(d => d.Folder.Length == 0), g.Automation?.Count.ToString() ?? "?"));
        ImGui.Spacing();
        ImGui.Separator();

        var groups = topGroups;
        if (groups.Count == 0)
        {
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextUnformatted(T("Everything looks tidy.", "Todo parece ordenado."));
            return;
        }
        ImGui.TextUnformatted(T("What to look at first", "Qué mirar primero"));
        foreach (var (rule, sev, count) in groups.Take(10))
        {
            var (icon, color) = Look(sev);
            Icon(icon, color);
            ImGui.SameLine();
            if (ImGui.Selectable($"{Rules.Describe(rule).Title}  ({count})##{rule}"))
            {
                onlyRule = rule;
                search = string.Empty;
                minSeverity = 0;
                areaFilter = 0;
                forceTab = Tab.Issues;
            }
            Tooltip(Rules.Describe(rule).About);
        }
    }

    private static void PluginLine(string name, (int, int)? version)
    {
        if (version is { } v)
        {
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextUnformatted($"{name} (API {v.Item1}.{v.Item2})");
        }
        else
        {
            Icon(FontAwesomeIcon.MinusCircle, Muted);
            ImGui.SameLine();
            ImGui.TextColored(Muted, TF("{0}: not loaded", "{0}: no está cargado", name));
        }
    }
}
