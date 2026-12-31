using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>
/// Saves a design as an .mcdf to share: puts it on your character (as “Try it on”, so “Back to my look” still works),
/// redraws it, waits until it has fully loaded, asks Penumbra, Glamourer and Customize+ what it is wearing and writes
/// the file in the background.
/// </summary>
public sealed unsafe class McdfExport : IDisposable
{
    private const int Player = 0;

    /// <summary>Penumbra lists what is drawn; these are loaded aside, so they are noted while the character loads.</summary>
    private static readonly string[] NotedTypes = { ".avfx", ".atex", ".sklb", ".eid", ".phyb", ".skp", ".shpk", ".kdb" };

    private enum Stage
    {
        Idle,
        /// <summary>The design was applied; Glamourer and Penumbra set its mods.</summary>
        Wearing,
        /// <summary>Redrawn: waiting for models and files.</summary>
        Loading,
        Writing,
    }

    private readonly Plugin plugin;
    private readonly ConcurrentDictionary<string, string> noted = new(StringComparer.OrdinalIgnoreCase);
    private Stage stage = Stage.Idle;
    private DateTime stageSince;
    private DateTime? loadedSince;
    private volatile nint character;
    private DesignEntry? design;
    private string file = string.Empty;
    private int rejected;
    private Task<McdfFile.Result>? writing;
    private CancellationTokenSource? cancel;
    private volatile float progress;

    public McdfExport(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += Tick;
    }

    public bool Busy => stage != Stage.Idle;
    /// <summary>Your character is being dressed: nothing else may change its look.</summary>
    public bool Dressing => stage is Stage.Wearing or Stage.Loading;
    public Guid? Design => design?.Id;
    public float Progress => stage == Stage.Writing ? progress : 0;

    /// <summary>An export ended: the text for the user and whether it is an error.</summary>
    public event Action<string, bool>? Finished;

    public void Dispose()
    {
        Plugin.Framework.Update -= Tick;
        StopNoting();
        cancel?.Cancel();
        try
        {
            writing?.Wait(3000);
        }
        catch (AggregateException)
        {
            // cancelled: the unfinished file is already deleted
        }
    }

    /// <summary>Starts: changes your character to the design. Returns an error, or null.</summary>
    public string? Start(DesignEntry d, string path)
    {
        if (Busy)
            return T("Another design is being saved.", "Ya se está guardando otro diseño.");
        if (!Wardrobe.HasCharacter)
            return T("Your character is not loaded.", "Tu personaje no está cargado.");
        if (Plugin.ClientState.IsGPosing)
            return T("Leave group pose first.", "Sal antes de la pose de grupo.");
        if (plugin.Penumbra.Version() == null)
            return T("Penumbra is not available.", "Penumbra no está disponible.");
        if (plugin.Wardrobe.Try(d.Id) is { } error)
            return error;
        design = d;
        file = path;
        rejected = 0;
        progress = 0;
        SetStage(Stage.Wearing);
        return null;
    }

    public void Stop()
    {
        if (stage == Stage.Writing)
            cancel?.Cancel();
        else if (Busy)
            End(T("Export stopped.", "Exportación parada."), true);
    }

    private void SetStage(Stage s)
    {
        stage = s;
        stageSince = DateTime.UtcNow;
    }

    private void Tick(IFramework framework)
    {
        if (stage == Stage.Idle)
            return;
        try
        {
            Step();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Mod Curator could not export a design");
            End(TF("The design could not be saved: {0}", "No se pudo guardar el diseño: {0}", ex.Message), true);
        }
    }

    private void Step()
    {
        var elapsed = (DateTime.UtcNow - stageSince).TotalSeconds;
        switch (stage)
        {
            case Stage.Wearing:
                if (elapsed < 0.5)
                    break;
                // Redrawn from scratch, so every file is asked for again and can be noted.
                character = Plugin.ObjectTable[Player]?.Address ?? 0;
                noted.Clear();
                plugin.Penumbra.PathResolved += Note;
                loadedSince = null;
                plugin.Penumbra.RedrawObject(Player);
                SetStage(Stage.Loading);
                break;
            case Stage.Loading:
                if (elapsed > 30)
                {
                    End(T("Your character did not finish loading, so the design was not saved. Try again where it can be seen.",
                          "Tu personaje no terminó de cargar, así que no se guardó el diseño. Prueba otra vez donde se te vea."), true);
                    break;
                }
                // The redraw takes a moment to start: until then the old model still counts as loaded.
                if (elapsed < 1 || !IsLoaded())
                {
                    loadedSince = null;
                    break;
                }
                loadedSince ??= DateTime.UtcNow;
                if ((DateTime.UtcNow - loadedSince.Value).TotalSeconds >= Math.Clamp(plugin.Configuration.ThumbnailDelay, 0.5f, 10f))
                    Gather();
                break;
            case Stage.Writing:
                if (writing is { IsCompleted: true } task)
                    Written(task);
                break;
        }
    }

    private static bool IsLoaded()
    {
        if (Plugin.ObjectTable[Player] is not { } player || player.Address == 0)
            return false;
        var body = (CharacterBase*)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)player.Address)->DrawObject;
        return body != null && body->HasModelInSlotLoaded == 0 && body->HasModelFilesInSlotLoaded == 0;
    }

    /// <summary>Penumbra resolved a file of a character (it can come from the game's loading thread).</summary>
    private void Note(nint owner, string game, string actual)
    {
        if (owner == 0 || owner != character || !NotedTypes.Contains(Path.GetExtension(game), StringComparer.OrdinalIgnoreCase))
            return;
        // "|collection|path" for files that depend on the collection.
        if (actual.StartsWith('|') && actual.IndexOf('|', 1) is > 0 and var cut)
            actual = actual[(cut + 1)..];
        noted[game] = actual;
    }

    private void StopNoting()
    {
        plugin.Penumbra.PathResolved -= Note;
        character = 0;
    }

    /// <summary>The character is ready: reads what it wears and starts writing.</summary>
    private void Gather()
    {
        StopNoting();
        if (design is not { } d || plugin.Wardrobe.Current != d.Id)
        {
            End(T("Your character changed its look before the design could be saved.", "Tu personaje cambió de aspecto antes de poder guardar el diseño."), true);
            return;
        }
        if (plugin.Penumbra.ResourcePaths(Player) is not { } used)
        {
            End(T("Penumbra did not list the files of your character.", "Penumbra no listó los archivos de tu personaje."), true);
            return;
        }
        if (plugin.Glamourer.StateBase64(Player) is not { Length: > 0 } state)
        {
            End(T("Glamourer could not read your current look.", "Glamourer no pudo leer tu aspecto actual."), true);
            return;
        }
        var look = new McdfFile.Look(d.Name, state, plugin.CustomizePlus.Profile(Player), plugin.Penumbra.PlayerMetaManipulations());
        // Mods, and the temporary ones other plugins (Body Studio…) keep in their own folder.
        var roots = new[] { plugin.Penumbra.ModDirectory(), Plugin.PluginInterface.ConfigDirectory.Parent?.FullName ?? string.Empty };
        var plan = McdfFile.Choose(used.Select(u => new KeyValuePair<string, IEnumerable<string>>(u.Key, u.Value))
                                       .Concat(noted.Select(n => new KeyValuePair<string, IEnumerable<string>>(n.Value, new[] { n.Key }))), roots);
        rejected = plan.Rejected.Count;
        cancel = new CancellationTokenSource();
        var (path, token) = (file, cancel.Token);
        writing = Task.Run(() => McdfFile.Write(path, look, plan, p => progress = p, token), token);
        SetStage(Stage.Writing);
    }

    private void Written(Task<McdfFile.Result> task)
    {
        if (task.IsCanceled || task.Exception?.InnerException is OperationCanceledException)
        {
            End(T("Export stopped.", "Exportación parada."), true);
            return;
        }
        if (task.Exception is { } ex)
        {
            Plugin.Log.Warning(ex, "Mod Curator could not write an .mcdf");
            End(TF("The design could not be saved: {0}", "No se pudo guardar el diseño: {0}", ex.InnerException?.Message ?? ex.Message), true);
            return;
        }
        var r = task.Result;
        var text = TF("“{0}” saved as {1}: {2} mod files, {3}. “Back to my look” puts back what you wore.",
                      "“{0}” guardado como {1}: {2} archivos de mods, {3}. “Volver a mi aspecto” devuelve lo que llevabas.",
                      design?.Name ?? string.Empty, Path.GetFileName(file), r.Files, FolderStats.Size(r.Bytes));
        var left = r.Missing + rejected;
        if (left > 0)
            text += " " + TF("{0} files were left out (missing, or outside your mod folder), so something may not look right.",
                             "{0} archivos se quedaron fuera (no existen, o están fuera de tu carpeta de mods), así que algo puede no verse bien.", left);
        End(text, false);
    }

    private void End(string text, bool error)
    {
        StopNoting();
        noted.Clear();
        cancel?.Dispose();
        cancel = null;
        writing = null;
        design = null;
        stage = Stage.Idle;
        Finished?.Invoke(text, error);
    }
}
