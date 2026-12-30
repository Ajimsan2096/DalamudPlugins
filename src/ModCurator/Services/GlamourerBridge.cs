using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Data;
using ModCurator.Fixes;
using ModCurator.Ipc;
using Newtonsoft.Json.Linq;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>
/// Applies changes to Glamourer designs. Names and mod associations go live through Glamourer's IPC when the
/// installed Glamourer offers UpdateDesign. Folders (and everything else when it doesn't) need Glamourer closed:
/// the bridge disables it for a moment (/xldisableplugintemp, which also resets on a game restart), backs up and
/// edits the design files, and enables it again; Glamourer then reads the new folders. Every step goes to the undo
/// history.
/// </summary>
public sealed class GlamourerBridge : IDisposable
{
    private const string InternalName = "Glamourer";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(25);

    private enum Stage
    {
        Idle,
        Closing,
        Applying,
        Reopening,
    }

    private readonly Plugin plugin;
    private readonly string glamourerDir;
    private readonly string backupRoot;
    private Stage stage = Stage.Idle;
    private DateTime stageSince;
    private List<DesignEdit> pending = new();
    private ChangeKind pendingKind;
    private bool pendingUndo;
    private bool closedByUs;
    private int lastDone;
    private string? lastError;

    /// <summary>A batch finished: designs changed and the first error, if any.</summary>
    public event Action<int, string?>? Finished;

    /// <summary>An automation change finished: the design now in the set, and the error, if any.</summary>
    public event Action<Guid, string?>? AutomationFinished;

    /// <summary>The automation row being changed (instead of design files), or null.</summary>
    private (int Set, string Name, int Row, Guid Design)? automation;

    public GlamourerBridge(Plugin plugin)
    {
        this.plugin = plugin;
        var configs = Plugin.PluginInterface.ConfigDirectory.Parent?.FullName ?? string.Empty;
        glamourerDir = Path.Combine(configs, "Glamourer");
        backupRoot = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "glamourer-backups");
    }

    public bool Busy => stage != Stage.Idle;

    /// <summary>
    /// Mod Curator is unloading in the middle of a batch: if it closed Glamourer, open it again so the user is not left
    /// without it until the next game restart. Files not written yet stay as they were.
    /// </summary>
    public void Dispose()
    {
        if (stage != Stage.Idle && closedByUs && IsLoaded() == false)
            Run($"/xlenableplugintemp \"{InternalName}\"");
        stage = Stage.Idle;
        pending = new();
    }

    /// <summary>What the bridge is doing, for the toolbar; null when idle.</summary>
    public string? Status => stage switch
    {
        Stage.Closing => (DateTime.Now - stageSince) > Timeout
            ? T("Waiting for Glamourer to close: disable it in /xlplugins and the changes are applied at once.",
                "Esperando a que Glamourer se cierre: desactívalo en /xlplugins y los cambios se aplican al momento.")
            : T("Closing Glamourer for a moment…", "Cerrando Glamourer un momento…"),
        Stage.Applying => T("Changing the design files…", "Cambiando los archivos de los diseños…"),
        Stage.Reopening => (DateTime.Now - stageSince) > Timeout
            ? T("Enable Glamourer again in /xlplugins (Mod Curator could not do it).", "Vuelve a activar Glamourer en /xlplugins (Mod Curator no pudo hacerlo).")
            : T("Opening Glamourer again…", "Volviendo a abrir Glamourer…"),
        _ => null,
    };

    private static bool? IsLoaded()
    {
        try
        {
            return Plugin.PluginInterface.InstalledPlugins.FirstOrDefault(p => p.InternalName == InternalName)?.IsLoaded;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts a batch. Returns false when another one is running or there is nothing to do. Batches without folder
    /// changes go live when Glamourer can update designs; the rest close Glamourer for a moment.
    /// </summary>
    public bool Start(List<DesignEdit> edits, ChangeKind kind, bool isUndo = false)
    {
        if (Busy || edits.Count == 0)
            return false;
        automation = null;
        pending = edits;
        pendingKind = kind;
        pendingUndo = isUndo;
        if (IsLoaded() == true && edits.All(e => e.OnlyLiveChanges) && plugin.Glamourer.CanUpdate)
        {
            var (done, error) = ApplyLive(edits);
            Finish(done, error);
            return true;
        }
        Close();
        return true;
    }

    /// <summary>
    /// Makes a row of a Glamourer automation set apply a design. Glamourer has no IPC for automation, so it is closed
    /// for a moment, automation.json is backed up and changed, and Glamourer is opened again. False when busy.
    /// </summary>
    public bool StartAutomation(int setIndex, string setName, int row, Guid design)
    {
        if (Busy)
            return false;
        pending = new();
        pendingUndo = false;
        automation = (setIndex, setName, row, design);
        Close();
        return true;
    }

    private void Close()
    {
        if (IsLoaded() == true)
        {
            closedByUs = true;
            if (!Run($"/xldisableplugintemp \"{InternalName}\""))
                lastError = T("Mod Curator could not close Glamourer: disable it in /xlplugins and the changes are applied at once.",
                              "Mod Curator no pudo cerrar Glamourer: desactívalo en /xlplugins y los cambios se aplican al momento.");
            SetStage(Stage.Closing);
        }
        else
        {
            closedByUs = false;
            SetStage(Stage.Applying);
        }
    }

    /// <summary>The user can stop waiting: before anything changed (closing) or after (Glamourer not opening again).</summary>
    public bool CanCancel => stage is Stage.Closing or Stage.Reopening;

    /// <summary>
    /// Closing: gives up before anything is changed (and opens Glamourer again if it already closed). Reopening: the
    /// files are already changed; stops waiting for Glamourer to load and records the step.
    /// </summary>
    public void Cancel()
    {
        if (stage == Stage.Reopening)
        {
            Finish(lastDone, lastError);
            return;
        }
        if (stage != Stage.Closing)
            return;
        if (closedByUs && IsLoaded() == false)
            Run($"/xlenableplugintemp \"{InternalName}\"");
        pending = new();
        automation = null;
        lastError = null;
        stage = Stage.Idle;
    }

    private void SetStage(Stage s)
    {
        stage = s;
        stageSince = DateTime.Now;
    }

    private static bool Run(string command)
    {
        try
        {
            return Plugin.CommandManager.ProcessCommand(command);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Mod Curator could not run {command}");
            return false;
        }
    }

    /// <summary>Called every frame.</summary>
    public void Tick()
    {
        switch (stage)
        {
            case Stage.Closing:
                // Give Glamourer a moment after it unloads, so its last saves are on disk before the files are edited.
                if (IsLoaded() == false && (DateTime.Now - stageSince).TotalMilliseconds > 300)
                    SetStage(Stage.Applying);
                break;
            case Stage.Applying:
                if ((DateTime.Now - stageSince).TotalMilliseconds < 700)
                    break;
                var backup = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                (lastDone, var error) = ApplyFiles(backup);
                lastError ??= error;
                if (closedByUs)
                {
                    Run($"/xlenableplugintemp \"{InternalName}\"");
                    SetStage(Stage.Reopening);
                }
                else
                {
                    Finish(lastDone, lastError);
                }
                break;
            case Stage.Reopening:
                if (IsLoaded() == true)
                    Finish(lastDone, lastError);
                break;
        }
    }

    private (int Done, string? Error) ApplyFiles(string backup)
    {
        if (automation is { } a)
        {
            try
            {
                var error = AutomationFile.SetDesign(glamourerDir, backup, a.Set, a.Name, a.Row, a.Design);
                if (error == null)
                    Plugin.Log.Information("Mod Curator changed one of Glamourer's automation sets (the file was copied first).");
                return (error == null ? 1 : 0, error);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Mod Curator could not change Glamourer's automation");
                return (0, ex.Message);
            }
        }
        try
        {
            var (done, error) = DesignFiles.Apply(glamourerDir, backup, pending);
            Plugin.Log.Information($"Mod Curator changed {done} Glamourer designs (their files were copied first).");
            return (done, error);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Mod Curator could not change Glamourer's design files");
            return (0, ex.Message);
        }
    }

    private (int Done, string? Error) ApplyLive(List<DesignEdit> edits)
    {
        var done = 0;
        string? error = null;
        foreach (var e in edits)
        {
            try
            {
                var json = DiskReader.ReadDesignFile(glamourerDir, e.Id) ?? plugin.Glamourer.Design(e.Id);
                if (json == null)
                {
                    error ??= T("A design no longer exists.", "Un diseño ya no existe.");
                    continue;
                }
                if (!DesignFiles.Modify(json, e))
                {
                    e.Applied = true;
                    continue;
                }
                var flags = e.Name != null && (e.RemoveMods.Count > 0 || e.AddMods.Count > 0)
                    ? GlamourerIpc.OnlyMetadata & GlamourerIpc.OnlyMods
                    : e.Name != null ? GlamourerIpc.OnlyMetadata : GlamourerIpc.OnlyMods;
                var ec = plugin.Glamourer.Update(e.Id, json.ToString(), flags);
                if (ec == 0)
                {
                    e.Applied = true;
                    done++;
                }
                else
                    error ??= TF("Glamourer answered error {0}.", "Glamourer respondió el error {0}.", ec);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Glamourer.UpdateDesign failed");
                error ??= T("Glamourer is not available.", "Glamourer no está disponible.");
            }
        }
        return (done, error);
    }

    private void Finish(int done, string? error)
    {
        if (automation is { } a)
        {
            automation = null;
            stage = Stage.Idle;
            lastError = null;
            plugin.Scanner.Request(800);
            AutomationFinished?.Invoke(a.Design, done > 0 ? error : error ?? T("Nothing changed.", "No cambió nada."));
            return;
        }
        // Only what really changed is recorded; an undo keeps in the history the designs it could not change back.
        if (!pendingUndo)
            plugin.History.Push(pendingKind, DesignHistory.Items(pending.Where(e => e.Applied).ToList(), pendingKind));
        else if (pending.Any(e => e.Applied) && plugin.History.Pop(pendingKind) is { } step)
        {
            var failed = pending.Where(e => !e.Applied).Select(e => e.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            plugin.History.Push(pendingKind, step.Items.Where(i => failed.Contains(i.Dir)).ToList());
        }
        else if (error == null)
            plugin.History.Pop(pendingKind);
        pending = new();
        stage = Stage.Idle;
        lastError = null;
        plugin.Scanner.Request(800);
        Finished?.Invoke(done, error);
    }
}
