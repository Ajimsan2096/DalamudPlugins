using System;
using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DalamudPlugins.Shared.Changelog;
using SkinStudio.Ipc;
using SkinStudio.Services;
using SkinStudio.Tutorial;
using SkinStudio.Windows;

namespace SkinStudio;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/bodystudio";
    private const string ShortCommand = "/skin";
    /// <summary>The command from when the plugin was called Skin Studio, still working.</summary>
    private static readonly string[] OldCommands = { "/skinstudio" };

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;

    public Configuration Configuration { get; }
    public PenumbraIpc Penumbra { get; }
    public GlamourerIpc Glamourer { get; }
    internal Workspace Workspace { get; }
    internal ModExporter Exporter { get; }
    internal TutorialService Tutorial { get; }

    private readonly WindowSystem windows = new("SkinStudio");
    private readonly MainWindow mainWindow;
    private readonly ChangelogWindow changelogWindow;

    public Plugin()
    {
        var saved = PluginInterface.GetPluginConfig() as Configuration;
        Configuration = saved ?? new Configuration();
        ApplyLanguage();
        Penumbra = new PenumbraIpc(PluginInterface);
        Glamourer = new GlamourerIpc(PluginInterface);
        Workspace = new Workspace(this);
        Exporter = new ModExporter(this);
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);
        Tutorial = new TutorialService(this, mainWindow);
        changelogWindow = new ChangelogWindow("Body Studio", typeof(Plugin).Assembly, "SkinStudio.Changelog.json",
                                              () => Text.Code(Text.Language), mainWindow.OpenMain, Windows.Ui.Accent);
        windows.AddWindow(changelogWindow);
        // After an update: what changed since the version last seen (all the skipped updates together). 0.12.1 was
        // the last version without a changelog.
        if (changelogWindow.ShowIfUpdated(Configuration.LastChangelogVersion, usedBefore: saved != null, before: "0.12.1") is { } seen)
        {
            Configuration.LastChangelogVersion = seen;
            SaveConfig();
        }

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Body Studio: tattoos and normal maps on your character's skin. /bodystudio tour: the guided tour · save: save as mod · preview [on|off]: live preview · settings: the settings · changelog: what's new · report: copy a report for problems.",
        });
        CommandManager.AddHandler(ShortCommand, new CommandInfo(OnCommand) { ShowInHelp = false });
        foreach (var old in OldCommands)
            CommandManager.AddHandler(old, new CommandInfo(OnCommand) { ShowInHelp = false });
        PluginInterface.UiBuilder.Draw += DrawUi;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.OpenMain;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.OpenSettings;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= DrawUi;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.OpenMain;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.OpenSettings;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);
        foreach (var old in OldCommands)
            CommandManager.RemoveHandler(old);
        Workspace.Dispose();
        Glamourer.Dispose();
        Penumbra.Dispose();
        mainWindow.Dispose();
        windows.RemoveAllWindows();
    }

    /// <summary>Shows the latest versions' changes (Settings › Help, /bodystudio changelog).</summary>
    internal void ShowChangelog() => changelogWindow.ShowRecent();

    public void SaveConfig()
    {
        ApplyLanguage();
        PluginInterface.SavePluginConfig(Configuration);
    }

    private void ApplyLanguage()
    {
        var code = Configuration.Language.Length > 0 ? Configuration.Language : PluginInterface.UiLanguage;
        Text.Language = Text.FromCode(code);
        Windows.Ui.ReduceMotion = Configuration.ReduceMotion;
    }

    internal static void Notify(string text, bool error) =>
        Notifications.AddNotification(new Notification
        {
            Title = "Body Studio",
            Content = text,
            Type = error ? NotificationType.Warning : NotificationType.Success,
        });

    private void DrawUi()
    {
        windows.Draw();
        Tutorial.Draw();
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "tour":
                Tutorial.Start();
                break;
            case "save":
                if (Workspace.Scan == null)
                    Notify(Text.T("Read your body first: open /bodystudio.", "Primero lee tu cuerpo: abre /bodystudio."), true);
                else
                    _ = Exporter.Save();
                break;
            case "report":
                Windows.MainWindow.CopyReport(this);
                break;
            case "changelog":
            case "news":
            case "whatsnew":
                ShowChangelog();
                break;
            case "settings":
            case "config":
                mainWindow.OpenSettings();
                break;
            case "preview":
            case "preview on":
            case "preview off":
                var arg = args.Trim().ToLowerInvariant();
                Configuration.LivePreview = arg == "preview" ? !Configuration.LivePreview : arg == "preview on";
                SaveConfig();
                if (Configuration.LivePreview)
                    Workspace.Painter.MarkDirty();
                else
                    Workspace.Preview.Stop();
                Notify(Configuration.LivePreview ? Text.T("Live preview on.", "Vista previa activada.") : Text.T("Live preview off.", "Vista previa desactivada."), false);
                break;
            default:
                mainWindow.Toggle();
                break;
        }
    }
}
