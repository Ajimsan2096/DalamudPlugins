using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>
/// How heavy is what you share with sync plugins (Player Sync, Lightless: the successors of Mare). They send others
/// the modded files your character uses right now, and warn about (or hide) people above a VRAM or triangle limit.
/// This measures the same thing from Penumbra's resource tree: every modded file on your character, its size, the
/// texture memory it takes and the triangles of its models, grouped by mod.
/// </summary>
public sealed class SyncWeight
{

    private readonly Plugin plugin;
    private Task<SyncFiles.Result>? running;

    public SyncWeight(Plugin plugin) => this.plugin = plugin;

    public SyncFiles.Result? Latest { get; private set; }
    public bool Busy => running is { IsCompleted: false };

    /// <summary>Sync plugins installed and loaded (by name), for the header.</summary>
    public static List<string> SyncPlugins()
    {
        try
        {
            return Plugin.PluginInterface.InstalledPlugins
                .Where(p => p.IsLoaded && IsSync(p.InternalName + " " + p.Name))
                .Select(p => p.Name).Distinct().ToList();
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    private static bool IsSync(string name)
    {
        var n = name.ToLowerInvariant();
        return n.Contains("lightless") || n.Contains("playersync") || n.Contains("player sync") || n.Contains("psync")
               || n.Contains("mare") && n.Contains("sync");
    }

    /// <summary>
    /// Starts a measurement: asks Penumbra (on this thread, the framework's) which files your character uses, then reads
    /// their headers in the background. False when one is already running or Penumbra/your character isn't there.
    /// </summary>
    public bool Start(out string? error)
    {
        error = null;
        if (Busy)
            return false;
        Dictionary<string, HashSet<string>>? paths;
        string modDir;
        try
        {
            if (Plugin.ObjectTable.LocalPlayer == null)
            {
                error = T("Your character is not loaded.", "Tu personaje no está cargado.");
                return false;
            }
            paths = plugin.Penumbra.ResourcePaths(0);
            modDir = plugin.Penumbra.ModDirectory();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra.GetGameObjectResourcePaths failed");
            error = T("Penumbra is not available (or too old to list the files your character uses).",
                      "Penumbra no está disponible (o es demasiado antiguo para listar los archivos que usa tu personaje).");
            return false;
        }
        if (paths == null)
        {
            error = T("Penumbra did not list the files of your character.", "Penumbra no listó los archivos de tu personaje.");
            return false;
        }
        var names = plugin.Scanner.Latest?.Snapshot.Penumbra?.Mods.ToDictionary(m => m.Dir, m => m.Name, StringComparer.OrdinalIgnoreCase)
                    ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = paths.Keys.ToList();
        running = Task.Run(() => SyncFiles.Measure(files, modDir, names));
        running.ContinueWith(t => Latest = t.IsCompletedSuccessfully ? t.Result : new SyncFiles.Result { When = DateTime.Now, Error = t.Exception?.InnerException?.Message });
        return true;
    }

}
