using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Fixes;
using ModCurator.Ipc;
using ModCurator.Windows;
using static ModCurator.Text;

namespace ModCurator;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/curator";
    private const string LongCommand = "/modcurator";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;

    public Configuration Configuration { get; }
    public string Version { get; } = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "?";
    public PenumbraIpc Penumbra { get; }
    public GlamourerIpc Glamourer { get; }
    public Scanner Scanner { get; }
    public HairFixer Hair { get; }

    private readonly WindowSystem windows = new("ModCurator");
    private readonly MainWindow mainWindow;
    private readonly PreviewWindow previewWindow = new();
    private IDtrBarEntry? dtr;

    /// <summary>Moves done by Mod Curator, newest batch last, so they can be undone: (dir, name, old path, new path).</summary>
    private readonly List<List<(string Dir, string Name, string From, string To)>> undo = new();

    /// <summary>Moves in progress. They run a few per frame so a big reorganisation never freezes the game.</summary>
    private sealed class MoveJob
    {
        public required List<(string Dir, string Name, string From, string To)> Items;
        public required bool IsUndo;
        public int Next;
        public int Moved;
        public string? Error;
        public readonly List<(string, string, string, string)> Done = new();
    }

    private MoveJob? job;

    /// <summary>A batch of moves finished: how many moved and the first error, if any.</summary>
    public event Action<int, string?>? MovesFinished;

    public bool Moving => job != null;
    public (int Done, int Total) MoveProgress => job is { } j ? (j.Next, j.Items.Count) : (0, 0);

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Text.Spanish = Configuration.Spanish;
        Penumbra = new PenumbraIpc(PluginInterface);
        Glamourer = new GlamourerIpc(PluginInterface);
        Hair = new HairFixer(this);
        Scanner = new Scanner(this);
        Scanner.Completed += OnScanCompleted;

        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);
        windows.AddWindow(previewWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Mod Curator (Penumbra & Glamourer organisation). Add: scan | settings | guide.",
        });
        CommandManager.AddHandler(LongCommand, new CommandInfo(OnCommand) { ShowInHelp = false });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        ClientState.Login += OnLogin;
        Framework.Update += ProcessMoves;
    }

    public void Dispose()
    {
        ClientState.Login -= OnLogin;
        Framework.Update -= ProcessMoves;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(LongCommand);
        Scanner.Completed -= OnScanCompleted;
        Scanner.Dispose();
        Penumbra.Dispose();
        Glamourer.Dispose();
        dtr?.Remove();
        windows.RemoveAllWindows();
    }

    public void SaveConfig()
    {
        Text.Spanish = Configuration.Spanish;
        PluginInterface.SavePluginConfig(Configuration);
    }

    private void ToggleMain() => mainWindow.Toggle();
    private void OpenSettings() => mainWindow.Open(MainWindow.Tab.Settings);

    private void OnLogin() => Scanner.RequestAuto(5000);

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "scan":
                Scanner.Request(0);
                mainWindow.IsOpen = true;
                break;
            case "settings" or "config":
                mainWindow.Open(MainWindow.Tab.Settings);
                break;
            case "guide":
                mainWindow.Open(MainWindow.Tab.Guide);
                break;
            default:
                mainWindow.Toggle();
                break;
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Queues moves in Penumbra's list (one undo step). Returns false if another batch is still running.</summary>
    public bool StartMoves(IEnumerable<(ModEntry Mod, string To)> moves)
    {
        if (job != null)
            return false;
        var items = moves.Where(x => !x.To.Equals(x.Mod.Path, StringComparison.Ordinal))
            .Select(x => (x.Mod.Dir, x.Mod.Name, x.Mod.Path, x.To)).ToList();
        if (items.Count == 0)
            return false;
        job = new MoveJob { Items = items, IsUndo = false };
        return true;
    }

    public int UndoSteps => undo.Count;
    public int LastUndoSize => undo.Count > 0 ? undo[^1].Count : 0;

    public bool Undo()
    {
        if (job != null || undo.Count == 0)
            return false;
        var batch = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        job = new MoveJob { Items = batch.Select(b => (b.Dir, b.Name, b.To, b.From)).Reverse().ToList(), IsUndo = true };
        return true;
    }

    private void ProcessMoves(IFramework framework)
    {
        if (job is not { } j)
            return;
        var start = Environment.TickCount64;
        // A few moves per frame and at most ~4 ms, so even hundreds of moves keep the game smooth.
        while (j.Next < j.Items.Count && Environment.TickCount64 - start < 4)
        {
            var (dir, name, from, to) = j.Items[j.Next++];
            int ec;
            try
            {
                ec = Penumbra.SetModPath(dir, name, to);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "SetModPath failed");
                j.Error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                j.Next = j.Items.Count;
                break;
            }
            if (ec == 0)
            {
                j.Moved++;
                j.Done.Add((dir, name, from, to));
            }
            else
            {
                j.Error ??= ec switch
                {
                    3 => TF("{0}: the mod no longer exists.", "{0}: el mod ya no existe.", name),
                    12 => TF("{0}: Penumbra could not move it to {1} (is there another mod with that name there?).",
                             "{0}: Penumbra no pudo moverlo a {1} (¿hay otro mod con ese nombre ahí?).", name, to),
                    _ => TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", name, ec),
                };
            }
        }
        if (j.Next < j.Items.Count)
            return;
        job = null;
        if (!j.IsUndo && j.Done.Count > 0)
            undo.Add(j.Done);
        Scanner.Request(300);
        MovesFinished?.Invoke(j.Moved, j.Error);
    }

    /// <summary>Shows every change of an action in the preview window before anything happens.</summary>
    public void ShowPreview(PreviewRequest request) => previewWindow.Show(request);

    /// <summary>Last batch of mods disabled by Mod Curator (collection, dir, name), so it can be undone.</summary>
    private List<(Guid Collection, string Dir, string Name)> lastDisabled = new();
    public int LastDisabledCount => lastDisabled.Count;

    /// <summary>Disables mods in collections. Returns how many changed and the first error.</summary>
    public (int Done, string? Error) Disable(IReadOnlyList<(Guid Collection, string Dir, string Name)> items) => SetEnabled(items, false, true);

    public (int Done, string? Error) UndoDisable()
    {
        var items = lastDisabled;
        lastDisabled = new();
        return SetEnabled(items, true, false);
    }

    private (int Done, string? Error) SetEnabled(IReadOnlyList<(Guid Collection, string Dir, string Name)> items, bool enabled, bool remember)
    {
        var done = new List<(Guid, string, string)>();
        string? error = null;
        foreach (var (coll, dir, name) in items)
        {
            try
            {
                var ec = Penumbra.SetEnabled(coll, dir, name, enabled);
                if (ec is 0 or 1)
                    done.Add((coll, dir, name));
                else
                    error ??= TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", name, ec);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "TrySetMod failed");
                error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                break;
            }
        }
        if (remember)
            lastDisabled = done;
        Scanner.Request(300);
        return (done.Count, error);
    }

    /// <summary>Changes every time the ignored list changes, so windows know when to refilter.</summary>
    public int IgnoreVersion { get; private set; }

    public void Ignore(string key, bool ignore)
    {
        if (ignore)
            Configuration.Ignored.Add(key);
        else
            Configuration.Ignored.Remove(key);
        IgnoreVersion++;
        SaveConfig();
        Scanner.Request(200);
    }

    public void ClearIgnored()
    {
        Configuration.Ignored.Clear();
        IgnoreVersion++;
        SaveConfig();
        Scanner.Request(200);
    }

    // ------------------------------------------------------------------ live feedback

    private void OnScanCompleted(Report report, IReadOnlyList<string> added)
    {
        UpdateDtr(report);
        Hair.CheckPending(report);
        if (!Configuration.NotifyNewMods || added.Count == 0)
            return;
        foreach (var dir in added.Distinct(StringComparer.OrdinalIgnoreCase).Take(5))
        {
            var items = report.Findings.Where(f => f.Mod?.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase) == true
                                                   && f.Severity >= Severity.Suggestion && !Configuration.Ignored.Contains(f.Key)).ToList();
            if (items.Count == 0)
                continue;
            var mod = items[0].Mod!;
            var lines = items.Select(f => "• " + Rules.Describe(f.Rule).Title + (f.MoveTo != null && f.Rule == "mod.root" ? $" → {f.MoveTo}" : string.Empty));
            var n = Notifications.AddNotification(new Notification
            {
                Title = TF("New mod: {0}", "Mod nuevo: {0}", mod.Name),
                Content = string.Join("\n", lines) + "\n" + T("Click to review it in Mod Curator.", "Haz clic para revisarlo en Mod Curator."),
                Type = items.Any(f => f.Severity >= Severity.Warning) ? NotificationType.Warning : NotificationType.Info,
                InitialDuration = TimeSpan.FromSeconds(12),
            });
            n.Click += _ => mainWindow.ShowMod(dir);
        }
    }

    public void UpdateDtr(Report? report = null)
    {
        report ??= Scanner.Latest;
        if (!Configuration.ShowDtr || report == null)
        {
            dtr?.Remove();
            dtr = null;
            return;
        }
        var open = report.Findings.Where(f => !Configuration.Ignored.Contains(f.Key)).ToList();
        var problems = open.Count(f => f.Severity >= Severity.Warning);
        var score = report.Scores.Count > 0 ? (int)report.Scores.Values.Average() : 100;
        dtr ??= DtrBar.Get("Mod Curator");
        dtr.Text = new SeStringBuilder().AddText(problems > 0 ? $"Curator {score}% · {problems}" : $"Curator {score}%").Build();
        dtr.Tooltip = new SeStringBuilder().AddText(TF("Mod Curator: tidiness {0}%, {1} warnings/problems, {2} suggestions. Click to open.",
                                                       "Mod Curator: orden {0}%, {1} avisos/problemas, {2} sugerencias. Clic para abrir.",
                                                       score, problems, open.Count(f => f.Severity == Severity.Suggestion))).Build();
        dtr.OnClick = _ => mainWindow.Toggle();
        dtr.Shown = true;
    }
}
