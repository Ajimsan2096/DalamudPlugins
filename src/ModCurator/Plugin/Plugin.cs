using DalamudPlugins.Shared.Security;
using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ModCurator.Data;
using ModCurator.Fixes;
using ModCurator.Ipc;
using ModCurator.Tutorial;
using ModCurator.Windows;

namespace ModCurator;

public sealed partial class Plugin : IDalamudPlugin
{
    private const string Command = "/curator";
    private const string LongCommand = "/modcurator";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] private static IPluginLog DalamudLog { get; set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;

    /// <summary>Every line goes through the redactor: people paste this log in public.</summary>
    internal static SafeLog Log { get; } = new(() => DalamudLog);

    public Configuration Configuration { get; }
    public string Version { get; } = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "?";
    public PenumbraIpc Penumbra { get; }
    public GlamourerIpc Glamourer { get; }
    public CustomizePlusIpc CustomizePlus { get; }
    public Scanner Scanner { get; }
    public HairFixer Hair { get; }
    /// <summary>Changes to Glamourer designs (live, or with Glamourer closed for a moment for folders).</summary>
    public GlamourerBridge Designs { get; }
    /// <summary>Wear, try on and delete designs.</summary>
    public Wardrobe Wardrobe { get; }
    /// <summary>Pictures of your character wearing each design.</summary>
    public Thumbnails Thumbnails { get; }
    /// <summary>EXPERIMENTAL: pictures from the game's fitting room, without touching your character.</summary>
    public Studio Studio { get; }
    /// <summary>Another collection's mods shown for now, for the pictures of designs in a linked folder.</summary>
    public CollectionOverlay Overlay { get; }
    public SyncWeight Sync { get; }
    /// <summary>Saves a design as an .mcdf file to share.</summary>
    public McdfExport Mcdf { get; }
    /// <summary>Guided tours and one-time tips.</summary>
    public TutorialService Tutorial { get; }

    private readonly WindowSystem windows = new("ModCurator");
    private readonly MainWindow mainWindow;
    private readonly PreviewWindow previewWindow;
    private readonly StudioWindow studioWindow;
    private readonly DalamudPlugins.Shared.Changelog.ChangelogWindow changelogWindow;

    /// <summary>Moves, renames and disables done by Mod Curator, saved so they can be undone even after a restart.</summary>
    public ChangeHistory History { get; }

    /// <summary>Moves or renames in progress. They run a few per frame so a big reorganisation never freezes the game.</summary>
    private sealed class MoveJob
    {
        public required List<(string Dir, string Name, string From, string To)> Items;
        public required ChangeKind Kind;
        public required bool IsUndo;
        public int Next;
        public int Moved;
        public string? Error;
        public readonly List<ChangeItem> Done = new();
        /// <summary>For an undo: the history item of each entry of <see cref="Items"/>, to put back the ones that fail.</summary>
        public List<ChangeItem>? Source;
        public readonly List<ChangeItem> Failed = new();
    }

    private MoveJob? job;

    /// <summary>A batch of moves finished: how many moved and the first error, if any.</summary>
    public event Action<int, string?>? MovesFinished;

    public bool Moving => job != null;
    public (int Done, int Total) MoveProgress => job is { } j ? (j.Next, j.Items.Count) : (0, 0);

    public Plugin()
    {
        var usedBefore = PluginInterface.GetPluginConfig() is Configuration;
        if (PluginInterface.GetPluginConfig() is Configuration saved)
        {
            Configuration = saved;
        }
        else
        {
            // First run: the interface language follows Dalamud's when Mod Curator has it, English otherwise.
            var lang = Text.FromCode(PluginInterface.UiLanguage);
            Configuration = new Configuration { Language = Text.Code(lang), Spanish = lang == UiLang.Spanish };
        }
        // Settings from before the language list: Spanish or English, as they were.
        if (Configuration.Language.Length == 0)
            Configuration.Language = Configuration.Spanish ? "es" : "en";
        Text.Language = Text.FromCode(Configuration.Language);
        PluginTheme.Use(Configuration.Theme);
        Penumbra = new PenumbraIpc(PluginInterface);
        Glamourer = new GlamourerIpc(PluginInterface);
        CustomizePlus = new CustomizePlusIpc(PluginInterface);
        History = new ChangeHistory(System.IO.Path.Combine(PluginInterface.ConfigDirectory.FullName, "undo-history.json"));
        Hair = new HairFixer(this);
        Designs = new GlamourerBridge(this);
        Wardrobe = new Wardrobe(this);
        Thumbnails = new Thumbnails(this);
        Overlay = new CollectionOverlay(this);
        Studio = new Studio(this);
        Sync = new SyncWeight(this);
        Mcdf = new McdfExport(this);
        Scanner = new Scanner(this);
        Scanner.Completed += OnScanCompleted;
        Tutorial = new TutorialService(this);
        MovesFinished += (_, _) => Tutorial.ShowTip(TourContent.FirstUndoTip);

        previewWindow = new PreviewWindow(Tutorial);
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);
        windows.AddWindow(previewWindow);
        studioWindow = new StudioWindow(this);
        windows.AddWindow(studioWindow);
        changelogWindow = new DalamudPlugins.Shared.Changelog.ChangelogWindow("Mod Curator", typeof(Plugin).Assembly, "ModCurator.Changelog.json",
                                                                              () => Text.Code(Text.Language), () => mainWindow.IsOpen = true, () => UiKit.Accent);
        windows.AddWindow(changelogWindow);
        // After an update: what changed since the version last seen (all the skipped updates together). 0.13.5 was
        // the last version without a changelog.
        if (changelogWindow.ShowIfUpdated(Configuration.LastChangelogVersion, usedBefore, before: "0.13.5") is { } seen)
        {
            Configuration.LastChangelogVersion = seen;
            SaveConfig();
        }

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Mod Curator (Penumbra & Glamourer organisation). Add: scan | settings | guide | studio | changelog | tour [mods|folders|wardrobe|designs|issues|collections|tools|settings] | tips on|off.",
        });
        CommandManager.AddHandler(LongCommand, new CommandInfo(OnCommand) { ShowInHelp = false });
        PluginInterface.UiBuilder.Draw += Thumbnails.Tick;
        PluginInterface.UiBuilder.Draw += Studio.Tick;
        PluginInterface.UiBuilder.Draw += DrawWindows;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        ClientState.Login += OnLogin;
        Framework.Update += ProcessMoves;
    }

    private void DrawWindows()
    {
        using var colours = PluginTheme.Push();
        windows.Draw();
        Tutorial.Draw();
    }

    public void Dispose()
    {
        ClientState.Login -= OnLogin;
        Framework.Update -= ProcessMoves;
        PluginInterface.UiBuilder.Draw -= DrawWindows;
        PluginInterface.UiBuilder.Draw -= Thumbnails.Tick;
        PluginInterface.UiBuilder.Draw -= Studio.Tick;
        Mcdf.Dispose();
        Studio.Dispose();
        Overlay.Clear();
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMain;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(LongCommand);
        Scanner.Completed -= OnScanCompleted;
        Scanner.Dispose();
        Designs.Dispose();
        Thumbnails.Dispose();
        Penumbra.Dispose();
        Glamourer.Dispose();
        windows.RemoveAllWindows();
    }

    public void SaveConfig()
    {
        Text.Language = Text.FromCode(Configuration.Language);
        Configuration.Spanish = Text.Spanish;
        PluginInterface.SavePluginConfig(Configuration);
    }

    private void ToggleMain() => mainWindow.Toggle();

    /// <summary>What changed in the latest versions (Settings, /curator changelog).</summary>
    public void ShowChangelog() => changelogWindow.ShowRecent();

    /// <summary>The main window (the tutorial opens its sections).</summary>
    internal MainWindow MainWin => mainWindow;

    /// <summary>True while the preview window shows a list of changes.</summary>
    internal bool PreviewOpen => previewWindow.IsOpen;

    /// <summary>Opens the experimental studio with a design.</summary>
    public void OpenStudio(DesignEntry? design, bool save)
    {
        if (design == null)
            studioWindow.IsOpen = true;
        else
            studioWindow.Start(design, save);
    }
    private void OpenSettings() => mainWindow.Open(MainWindow.Tab.Settings);

    private void OnLogin() => Scanner.RequestAuto(5000);

    private void OnCommand(string command, string args)
    {
        var words = args.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0 && words[0] is "tour" or "tutorial")
        {
            var id = words.Length > 1 ? words[1] : TourContent.MainTourId;
            if (!Tutorial.StartTour(id))
                ChatGui.Print(Text.TF("Unknown tour “{0}”. Tours: {1}.", "Visita desconocida “{0}”. Visitas: {1}.", id,
                                      string.Join(", ", TourContent.Tours.Select(t => t.Id))), "Mod Curator");
            return;
        }
        if (words.Length > 0 && words[0] == "tips")
        {
            var on = words.Length < 2 ? !Configuration.TipsEnabled : words[1] is "on" or "1" or "true";
            Tutorial.SetTipsEnabled(on);
            ChatGui.Print(on ? Text.T("Tips turned on.", "Consejos activados.") : Text.T("Tips turned off.", "Consejos desactivados."), "Mod Curator");
            return;
        }
        switch (args.Trim().ToLowerInvariant())
        {
            case "scan":
                Scanner.Request(0);
                mainWindow.IsOpen = true;
                break;
            case "settings" or "config":
                mainWindow.Open(MainWindow.Tab.Settings);
                break;
            case "studio":
                studioWindow.IsOpen = true;
                break;
            case "changelog" or "news" or "whatsnew":
                ShowChangelog();
                break;
            case "guide":
                mainWindow.Open(MainWindow.Tab.Guide);
                break;
            default:
                mainWindow.Toggle();
                break;
        }
    }
}
