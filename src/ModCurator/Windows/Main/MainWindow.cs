using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.ImGuiNotification;
using ModCurator.Analysis;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

public sealed partial class MainWindow : Window
{
    /// <summary>
    /// The sections of the window. Stored as int in the configuration, so the values are fixed: never reuse or change
    /// one (2 was the old "Organize" section, now part of Folders).
    /// </summary>
    public enum Tab
    {
        Home = 0,
        Issues = 1,
        Folders = 3,
        Mods = 4,
        Designs = 5,
        Guide = 6,
        Settings = 7,
        Collections = 8,
        Tools = 9,
        Wardrobe = 10,
        Automation = 11,
    }

    private readonly Plugin plugin;
    private Tab current;
    private Tab? forceTab;
    /// <summary>Sub-tab to select inside the section on the next frame (its id), or null.</summary>
    private string? forceSub;
    /// <summary>Sub-tab asked for by <see cref="Go"/>, picked up at the start of the next frame.</summary>
    private string? pendingSub;

    // Issues filters
    private string search = string.Empty;
    private int minSeverity; // index into Severity, 0 = Info
    private int areaFilter;  // 0 = all, 1.. = Area + 1
    private bool showIgnored;
    private string? onlyRule;

    public MainWindow(Plugin plugin) : base("Mod Curator###ModCuratorMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(680, 420), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(1040, 700);
        current = plugin.Configuration.LastSection == 2 ? Tab.Folders // the old Organize section
            : Enum.IsDefined(typeof(Tab), plugin.Configuration.LastSection) ? (Tab)plugin.Configuration.LastSection : Tab.Home;
        SizeCondition = ImGuiCond.FirstUseEver;
        plugin.MovesFinished += OnMovesFinished;
        plugin.Hair.Finished += (text, error) => SetStatus(text, error);
        plugin.Studio.Finished += (done, error) =>
            SetStatus(error != null ? TF("{0} pictures taken. {1}", "{0} fotos hechas. {1}", done, error)
                                    : TF("{0} pictures taken.", "{0} fotos hechas.", done), error != null);
        plugin.Thumbnails.Finished += (done, error) =>
            SetStatus(error != null ? TF("{0} pictures taken. {1}", "{0} fotos hechas. {1}", done, error)
                                    : TF("{0} pictures taken.", "{0} fotos hechas.", done), error != null);
        plugin.Mcdf.Finished += SetStatus;
        plugin.Designs.AutomationFinished += OnAutomationFinished;
        plugin.Designs.Finished += (done, error) =>
            SetStatus(error != null ? TF("Glamourer: {0} designs changed. {1}", "Glamourer: {0} diseños cambiados. {1}", done, error)
                                    : TF("Glamourer: {0} designs changed.", "Glamourer: {0} diseños cambiados.", done), error != null);
    }

    private void OnMovesFinished(int moved, string? error)
    {
        var (kind, undo) = plugin.LastMoves;
        var done = (kind == ChangeKind.Rename, undo) switch
        {
            (true, true) => TF("{0} renames undone.", "{0} renombrados deshechos.", moved),
            (true, false) => TF("{0} mods renamed.", "{0} mods renombrados.", moved),
            (false, true) => TF("{0} moves undone.", "{0} movimientos deshechos.", moved),
            _ => TF("{0} mods moved.", "{0} mods movidos.", moved),
        };
        SetStatus(error != null ? $"{done} {error}" : done, error != null);
    }

    // Counters for the tab label and the overview, rebuilt only when the report or the ignored list changes.
    private Report? countsReport;
    private string countsKey = string.Empty;
    private int visibleCount;
    private List<(string Rule, Severity Sev, int Count)> topGroups = new();
    /// <summary>Open issues of each section and the worst of them.</summary>
    private Dictionary<Tab, (int Count, Severity Max)> sectionIssues = new();
    /// <summary>
    /// Reminders (findings of severity Info) of each section: things to keep in mind, not problems (a mod that is not
    /// enabled anywhere may be on purpose). They don't count as issues anywhere.
    /// </summary>
    private Dictionary<Tab, int> sectionReminders = new();
    private int reminderCount;

    private void RefreshCounts(Report report)
    {
        var key = $"{plugin.IgnoreVersion}\n{plugin.Configuration.ShowInfo}";
        if (report == countsReport && key == countsKey)
            return;
        countsReport = report;
        countsKey = key;
        var all = Visible(report).Where(f => !plugin.Configuration.Ignored.Contains(f.Key)).ToList();
        var open = all.Where(f => f.Severity > Severity.Info).ToList();
        visibleCount = Visible(report).Count(f => f.Severity > Severity.Info);
        reminderCount = all.Count - open.Count;
        sectionReminders = all.Where(f => f.Severity == Severity.Info).GroupBy(f => SectionOf(f.Rule)).ToDictionary(g => g.Key, g => g.Count());
        topGroups = open.GroupBy(f => f.Rule).Select(g => (g.Key, g.Max(f => f.Severity), g.Count()))
            .OrderByDescending(x => x.Item2).ThenByDescending(x => x.Item3).ToList();
        sectionIssues = open.GroupBy(f => SectionOf(f.Rule)).ToDictionary(g => g.Key, g => (g.Count(), g.Max(f => f.Severity)));
    }

    /// <summary>The section on screen.</summary>
    internal Tab CurrentTab => current;

    /// <summary>True once there is an analysis to show (sections have their content).</summary>
    internal bool SectionReady => plugin.Scanner.Latest != null;

    /// <summary>Opens the window at a section and sub-tab for a step of a guided tour.</summary>
    internal void ShowForTour(Tab tab, string? sub)
    {
        IsOpen = true;
        Go(tab, sub);
    }

    /// <summary>Guided tour checks: something typed in the mod filter, an issue unfolded.</summary>
    internal bool TourModFilterUsed => modFilter.Length > 0;
    internal bool TourFindingOpen => openFindings.Count > 0;

    public void Open(Tab tab)
    {
        IsOpen = true;
        forceTab = tab;
    }

    /// <summary>Goes to a section, and to one of its sub-tabs if given.</summary>
    private void Go(Tab tab, string? sub = null)
    {
        forceTab = tab;
        pendingSub = sub;
    }

    /// <summary>Opens the issues of a section, filtered by a search text and/or a rule.</summary>
    private void ShowIssues(Tab section, string? text = null, string? rule = null)
    {
        search = text ?? string.Empty;
        onlyRule = rule;
        minSeverity = 0;
        areaFilter = 0;
        Go(section, IssuesSub);
    }

    /// <summary>The section where the issues of a rule are shown and fixed.</summary>
    private static Tab SectionOf(string rule) => rule switch
    {
        "mod.legacyhair" => Tab.Tools,
        "mod.root" or "mod.misfiled" => Tab.Folders,
        _ when rule.StartsWith("folder.", StringComparison.Ordinal) => Tab.Folders,
        _ when rule.StartsWith("mod.", StringComparison.Ordinal) => Tab.Mods,
        _ when rule.StartsWith("coll.", StringComparison.Ordinal) => Tab.Collections,
        _ when rule.StartsWith("auto.", StringComparison.Ordinal) => Tab.Automation,
        _ => Tab.Designs,
    };

    /// <summary>Opens the issues of one mod (from a "new mod" notification).</summary>
    public void ShowMod(string dir)
    {
        var mod = plugin.Scanner.Latest?.Snapshot.Penumbra?.Mods.FirstOrDefault(m => m.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase));
        IsOpen = true;
        ShowIssues(Tab.Mods, mod?.Name ?? dir);
    }


    private static (FontAwesomeIcon Icon, Vector4 Color) Look(Severity s) => s switch
    {
        Severity.Error => (FontAwesomeIcon.TimesCircle, Red),
        Severity.Warning => (FontAwesomeIcon.ExclamationTriangle, Orange),
        Severity.Suggestion => (FontAwesomeIcon.Lightbulb, Blue),
        _ => (FontAwesomeIcon.Bell, Muted),
    };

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

    /// <summary>Shows the result of an action as a Dalamud notification (it does not move the window's content).</summary>
    private static void SetStatus(string text, bool error = false)
    {
        Plugin.Notifications.AddNotification(new Notification
        {
            Title = "Mod Curator",
            Content = text,
            Type = error ? NotificationType.Error : NotificationType.Success,
            InitialDuration = TimeSpan.FromSeconds(error ? 10 : 5),
        });
    }

    private IEnumerable<Finding> Visible(Report report) =>
        report.Findings.Where(f => (showIgnored || !plugin.Configuration.Ignored.Contains(f.Key))
                                   && (plugin.Configuration.ShowInfo || f.Severity > Severity.Info));
}
