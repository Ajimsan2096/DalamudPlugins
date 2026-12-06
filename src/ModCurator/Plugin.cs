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
    public PenumbraIpc Penumbra { get; }
    public GlamourerIpc Glamourer { get; }
    public Scanner Scanner { get; }

    private readonly WindowSystem windows = new("ModCurator");
    private readonly MainWindow mainWindow;
    private IDtrBarEntry? dtr;

    /// <summary>Moves done with "Move", newest batch last, so they can be undone: (dir, name, old path, new path).</summary>
    private readonly List<List<(string Dir, string Name, string From, string To)>> undo = new();

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Text.Spanish = Configuration.Spanish;
        Penumbra = new PenumbraIpc(PluginInterface);
        Glamourer = new GlamourerIpc(PluginInterface);
        Scanner = new Scanner(this);
        Scanner.Completed += OnScanCompleted;

        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Mod Curator (Penumbra & Glamourer organisation). Add: scan | settings | guide.",
        });
        CommandManager.AddHandler(LongCommand, new CommandInfo(OnCommand) { ShowInHelp = false });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        ClientState.Login += OnLogin;
    }

    public void Dispose()
    {
        ClientState.Login -= OnLogin;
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

    private void OnLogin() => Scanner.Request(5000);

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

    /// <summary>Moves mods in Penumbra's list (one undo step). Returns how many moved and the first error.</summary>
    public (int Moved, string? Error) MoveMods(IEnumerable<(ModEntry Mod, string To)> moves)
    {
        var batch = new List<(string, string, string, string)>();
        string? error = null;
        foreach (var (mod, to) in moves)
        {
            if (to.Equals(mod.Path, StringComparison.Ordinal))
                continue;
            int ec;
            try
            {
                ec = Penumbra.SetModPath(mod.Dir, mod.Name, to);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "SetModPath failed");
                error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                break;
            }
            if (ec == 0)
                batch.Add((mod.Dir, mod.Name, mod.Path, to));
            else
                error ??= ec switch
                {
                    3 => TF("{0}: the mod no longer exists.", "{0}: el mod ya no existe.", mod.Name),
                    12 => TF("{0}: Penumbra could not move it to {1} (is there another mod with that name there?).",
                             "{0}: Penumbra no pudo moverlo a {1} (¿hay otro mod con ese nombre ahí?).", mod.Name, to),
                    _ => TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", mod.Name, ec),
                };
        }
        if (batch.Count > 0)
            undo.Add(batch);
        Scanner.Request(300);
        return (batch.Count, error);
    }

    public int UndoSteps => undo.Count;
    public int LastUndoSize => undo.Count > 0 ? undo[^1].Count : 0;

    public (int Moved, string? Error) Undo()
    {
        if (undo.Count == 0)
            return (0, null);
        var batch = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        var moved = 0;
        string? error = null;
        foreach (var (dir, name, from, _) in batch)
        {
            try
            {
                if (Penumbra.SetModPath(dir, name, from) == 0)
                    moved++;
                else
                    error ??= TF("{0} could not be moved back.", "{0} no se pudo devolver a su sitio.", name);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "SetModPath (undo) failed");
                error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                break;
            }
        }
        Scanner.Request(300);
        return (moved, error);
    }

    public void Ignore(Finding f, bool ignore)
    {
        if (ignore)
            Configuration.Ignored.Add(f.Key);
        else
            Configuration.Ignored.Remove(f.Key);
        SaveConfig();
        Scanner.Request(200);
    }

    // ------------------------------------------------------------------ live feedback

    private void OnScanCompleted(Report report, IReadOnlyList<string> added)
    {
        UpdateDtr(report);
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
