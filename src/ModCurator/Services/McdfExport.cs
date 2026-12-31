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
/// the file in the background. A whole folder goes one design after another, and your look comes back at the end.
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

    // A folder: its designs one by one.
    private bool batch;
    private bool stopped;
    private readonly Queue<DesignEntry> queue = new();
    private string folder = string.Empty;
    private int total;
    private int done;
    private int saved;
    private int incomplete;
    private readonly List<string> failures = new();

    public McdfExport(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += Tick;
    }

    public bool Busy => stage != Stage.Idle;
    /// <summary>Your character is being dressed (or will be, with a folder): nothing else may change its look.</summary>
    public bool Dressing => batch || stage is Stage.Wearing or Stage.Loading;
    public Guid? Design => design?.Id;
    public float Progress => batch ? (done + ItemProgress) / Math.Max(1, total) : ItemProgress;
    private float ItemProgress => stage == Stage.Writing ? progress : 0;
    /// <summary>The design being saved (1…) and how many there are, while saving a folder.</summary>
    public (int Number, int Total)? Batch => batch ? (Math.Min(done + 1, total), total) : null;

    /// <summary>An export ended: the text for the user and whether it is an error.</summary>
    public event Action<string, bool>? Finished;

    public void Dispose()
    {
        Plugin.Framework.Update -= Tick;
        StopNoting();
        cancel?.Cancel();
        // Unloaded in the middle of a folder: put your look back, as the end would have.
        if (batch)
            plugin.Wardrobe.EndTry();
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
    public string? Start(DesignEntry d, string path) => CannotStart() ?? Dress(d, path);

    /// <summary>
    /// Saves these designs in a folder, one by one, each from the look you have now, which is put back at the end.
    /// Files already there are kept. Returns an error, or null.
    /// </summary>
    public string? StartAll(IReadOnlyCollection<DesignEntry> designs, string target)
    {
        if (CannotStart() is { } error)
            return error;
        if (designs.Count == 0)
            return T("There are no designs to save.", "No hay diseños que guardar.");
        queue.Clear();
        foreach (var d in designs)
            queue.Enqueue(d);
        failures.Clear();
        (batch, stopped, folder, total, done, saved, incomplete) = (true, false, target, designs.Count, 0, 0, 0);
        Next();
        return null;
    }

    private string? CannotStart()
    {
        if (Busy)
            return T("Another design is being saved.", "Ya se está guardando otro diseño.");
        if (!Wardrobe.HasCharacter)
            return T("Your character is not loaded.", "Tu personaje no está cargado.");
        if (Plugin.ClientState.IsGPosing)
            return T("Leave group pose first.", "Sal antes de la pose de grupo.");
        if (plugin.Penumbra.Version() == null)
            return T("Penumbra is not available.", "Penumbra no está disponible.");
        return null;
    }

    private string? Dress(DesignEntry d, string path)
    {
        if (plugin.Wardrobe.Try(d.Id) is { } error)
            return error;
        design = d;
        file = path;
        rejected = 0;
        progress = 0;
        SetStage(Stage.Wearing);
        return null;
    }

    /// <summary>The next design of the folder (one that can't be put on is noted and skipped), or the end.</summary>
    private void Next()
    {
        while (!stopped && queue.Count > 0)
        {
            if (CannotStart() is { } blocked)
            {
                failures.Add(blocked);
                break;
            }
            var d = queue.Dequeue();
            var error = plugin.Wardrobe.BackToSaved() ?? Dress(d, McdfFile.FreePath(folder, d.Name));
            if (error == null)
                return;
            failures.Add($"{d.Name}: {error}");
            done++;
        }
        EndBatch();
    }

    private void EndBatch()
    {
        batch = false;
        queue.Clear();
        var back = plugin.Wardrobe.EndTry();
        var text = TF("{0} of {1} designs saved as .mcdf in “{2}”.", "{0} de {1} diseños guardados como .mcdf en “{2}”.", saved, total, Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));
        if (stopped)
            text = T("Export stopped.", "Exportación parada.") + " " + text;
        text += " " + (back ?? T("Your previous look is back.", "Vuelves a tener tu aspecto de antes."));
        if (incomplete > 0)
            text += " " + TF("In {0} of them some files were left out (missing, or outside your mod folder).",
                             "En {0} de ellos se quedaron fuera algunos archivos (no existen, o están fuera de tu carpeta de mods).", incomplete);
        if (failures.Count > 0)
            text += "\n" + string.Join("\n", failures.Take(4)) + (failures.Count > 4 ? "\n…" : string.Empty);
        Finished?.Invoke(text, back != null || failures.Count > 0);
    }

    public void Stop()
    {
        stopped = true;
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
        {
            incomplete++;
            text += " " + TF("{0} files were left out (missing, or outside your mod folder), so something may not look right.",
                             "{0} archivos se quedaron fuera (no existen, o están fuera de tu carpeta de mods), así que algo puede no verse bien.", left);
        }
        End(text, false);
    }

    private void End(string text, bool error)
    {
        StopNoting();
        noted.Clear();
        cancel?.Dispose();
        cancel = null;
        writing = null;
        var name = design?.Name ?? string.Empty;
        design = null;
        stage = Stage.Idle;
        if (batch)
        {
            done++;
            if (!error)
                saved++;
            else if (!stopped)
                failures.Add($"{name}: {text}");
            Next();
            return;
        }
        Finished?.Invoke(text, error);
    }
}
