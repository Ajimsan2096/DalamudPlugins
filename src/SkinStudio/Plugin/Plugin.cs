using DalamudPlugins.Shared.Security;
using DalamudPlugins.Shared.Theme;
using System;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DalamudPlugins.Shared.Changelog;
using SkinStudio.Core;
using SkinStudio.Ipc;
using SkinStudio.Services;
using SkinStudio.Tutorial;
using SkinStudio.Windows;

namespace SkinStudio;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/bodystudio";
    private const string ShortCommand = "/skin";
    private static readonly string[] OldCommands = { "/skinstudio" };

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] private static IPluginLog DalamudLog { get; set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] internal static INotificationManager Notifications { get; private set; } = null!;

    /// <summary>Every line goes through the redactor: people paste this log in public.</summary>
    internal static SafeLog Log { get; } = new(() => DalamudLog);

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
        PluginTheme.Use(Configuration.Theme);
        Penumbra = new PenumbraIpc(PluginInterface);
        Glamourer = new GlamourerIpc(PluginInterface);
        if (PluginInterface.AssemblyLocation.DirectoryName is { } here)
            HarfBuzzFile.Folder = here;
        Workspace = new Workspace(this);
        Exporter = new ModExporter(this);
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);
        Tutorial = new TutorialService(this, mainWindow);
        changelogWindow = new ChangelogWindow("Body Studio", typeof(Plugin).Assembly, "SkinStudio.Changelog.json",
                                              () => Text.Code(Text.Language), mainWindow.OpenMain, () => Windows.Ui.Accent);
        windows.AddWindow(changelogWindow);
        if (changelogWindow.ShowIfUpdated(Configuration.LastChangelogVersion, usedBefore: saved != null, before: "0.12.1") is { } seen)
        {
            Configuration.LastChangelogVersion = seen;
            SaveConfig();
        }

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Body Studio: tattoos and normal maps on your character's skin. /bodystudio tour: the guided tour · save: save as mod · preview [on|off]: live preview · settings: the settings · changelog: what's new · perf: what the game and the plugin are using · report: copy a report for problems.",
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
        Closing.Each(Workspace.Dispose,
                     () =>
                     {
                         if (Volatile.Read(ref saveAt) != 0)
                             WriteConfig();
                     },
                     Glamourer.Dispose,
                     Penumbra.Dispose,
                     mainWindow.Dispose,
                     windows.RemoveAllWindows);
    }

    internal void ShowChangelog() => changelogWindow.ShowRecent();

    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(700);
    private long saveAt;

    public void SaveConfig()
    {
        ApplyLanguage();
        Volatile.Write(ref saveAt, (DateTime.UtcNow + SaveDelay).Ticks);
    }

    private void WriteConfig()
    {
        Volatile.Write(ref saveAt, 0);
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
        using var time = Perf.Time(Job.Window);
        if (Volatile.Read(ref saveAt) is var at and not 0 && DateTime.UtcNow.Ticks >= at && !ImGui.IsAnyMouseDown())
            WriteConfig();
        using var colours = PluginTheme.Push();
        using var shape = Windows.Ui.Shape();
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
                if (Exporter.Blocker is { } blocker)
                    Notify(blocker, true);
                else
                    _ = Exporter.Save();
                break;
            case "report":
                Windows.MainWindow.CopyReport(this);
                break;
            case "perf":
            case "performance":
                mainWindow.OpenPerformance();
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
                Workspace.SetLivePreview(arg == "preview" ? !Configuration.LivePreview : arg == "preview on");
                Notify(Configuration.LivePreview ? Text.T("Live preview on.", "Vista previa activada.") : Text.T("Live preview off.", "Vista previa desactivada."), false);
                break;
            default:
                mainWindow.Toggle();
                break;
        }
    }
}
