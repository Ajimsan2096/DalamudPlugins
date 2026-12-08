using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using ModCurator.Analysis;
using ModCurator.Data;
using Newtonsoft.Json.Linq;

namespace ModCurator;

/// <summary>
/// Builds a <see cref="Report"/>: asks Penumbra and Glamourer for their state on the framework thread (their IPC is
/// not thread-safe), then reads the json files and runs the rules on a background thread. Changes in either plugin
/// schedule a new scan, grouped so a burst of changes runs only one.
/// </summary>
public sealed class Scanner : IDisposable
{
    private const int DebounceMs = 1500;

    private readonly Plugin plugin;
    private readonly DiskReader disk = new();
    private readonly string penumbraConfigDir;
    private readonly string glamourerConfigDir;
    private readonly string cacheFile;
    private readonly List<FileSystemWatcher> watchers = new();
    private readonly ConcurrentQueue<string> newMods = new();

    /// <summary>
    /// Set when no design read from Glamourer's files had a mod association: the next scans ask Glamourer for every
    /// design instead (its API serialises the live design, associations included).
    /// </summary>
    private volatile bool designsFromIpc;
    private bool loggedDesignKeys;
    /// <summary>What Glamourer answered for each design, with the time its file had then (only with designsFromIpc).</summary>
    private readonly Dictionary<Guid, (DateTime Written, JObject Json)> ipcDesigns = new();

    private long dueAt;          // Environment.TickCount64 of the next scan; 0 = none
    private int running;         // 1 while a scan runs
    private volatile Report? latest;

    public Report? Latest => latest;
    public bool Busy => running == 1 || Interlocked.Read(ref dueAt) != 0;
    public string? LastError { get; private set; }

    /// <summary>A scan finished; the report and the mods installed since the previous one.</summary>
    public event Action<Report, IReadOnlyList<string>>? Completed;

    public Scanner(Plugin plugin)
    {
        this.plugin = plugin;
        var configs = Plugin.PluginInterface.ConfigDirectory.Parent?.FullName ?? string.Empty;
        penumbraConfigDir = Path.Combine(configs, "Penumbra");
        glamourerConfigDir = Path.Combine(configs, "Glamourer");
        cacheFile = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "mod-cache.json.gz");

        plugin.Penumbra.Changed += OnChanged;
        plugin.Penumbra.ModAdded += OnModAdded;
        plugin.Glamourer.Changed += OnChanged;
        // Only the files that hold designs and automation; Glamourer also saves other state (e.g. actors) very often.
        Watch(glamourerConfigDir, true, path =>
            path.Contains($"{Path.DirectorySeparatorChar}designs{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("automation.json", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("sort_order.json", StringComparison.OrdinalIgnoreCase));
        Watch(penumbraConfigDir, true, path =>
            path.Contains($"{Path.DirectorySeparatorChar}collections{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("active_collections.json", StringComparison.OrdinalIgnoreCase));
        Plugin.Framework.Update += OnUpdate;
        // The first analysis always runs, even with automatic analysis off: with the saved mod cache it only reads
        // the mods that changed since the last session, so the results are back a few seconds after starting.
        Request(3000);
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        plugin.Penumbra.Changed -= OnChanged;
        plugin.Penumbra.ModAdded -= OnModAdded;
        plugin.Glamourer.Changed -= OnChanged;
        foreach (var w in watchers)
            w.Dispose();
    }

    private void Watch(string dir, bool subdirs, Func<string, bool> relevant)
    {
        try
        {
            if (!Directory.Exists(dir))
                return;
            var w = new FileSystemWatcher(dir, "*.json") { IncludeSubdirectories = subdirs, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
            FileSystemEventHandler h = (_, e) =>
            {
                if (relevant(e.FullPath))
                    RequestAuto();
            };
            w.Changed += h;
            w.Created += h;
            w.Deleted += h;
            w.Renamed += (_, e) =>
            {
                if (relevant(e.FullPath))
                    RequestAuto();
            };
            w.EnableRaisingEvents = true;
            watchers.Add(w);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"Could not watch {dir}");
        }
    }

    private void OnChanged() => RequestAuto();

    private void OnModAdded(string dir) => newMods.Enqueue(dir);

    /// <summary>Penumbra or Glamourer changed while automatic analysis was off.</summary>
    public bool ChangesPending { get; private set; }

    /// <summary>A change happened: analyse again if automatic analysis is on, otherwise just remember it.</summary>
    public void RequestAuto(int delayMs = DebounceMs)
    {
        if (plugin.Configuration.AutoAnalyze)
            Request(delayMs);
        else
            ChangesPending = true;
    }

    /// <summary>Schedules a scan in <paramref name="delayMs"/> ms (later calls push it back, so bursts run one scan).</summary>
    public void Request(int delayMs = DebounceMs) => Interlocked.Exchange(ref dueAt, Environment.TickCount64 + delayMs);

    private void OnUpdate(IFramework framework)
    {
        var due = Interlocked.Read(ref dueAt);
        if (due == 0 || Environment.TickCount64 < due || Interlocked.CompareExchange(ref running, 1, 0) != 0)
            return;
        Interlocked.Exchange(ref dueAt, 0);
        ChangesPending = false;

        var sw = Stopwatch.StartNew();
        Snapshot snap;
        try
        {
            snap = Gather();
            snap.GatherTime = sw.Elapsed;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Mod Curator: reading Penumbra/Glamourer failed");
            LastError = ex.Message;
            Interlocked.Exchange(ref running, 0);
            return;
        }

        var added = new List<string>();
        while (newMods.TryDequeue(out var d))
            added.Add(d);
        var cfg = plugin.Configuration.CopyForAnalysis();
        Task.Run(() =>
        {
            try
            {
                ReadFiles(snap);
                var report = Analyzer.Run(snap, cfg);
                snap.Duration = sw.Elapsed;
                latest = report;
                LastError = null;
                if (snap.Penumbra is { ModDirectory.Length: > 0 } pen)
                    disk.SaveCache(pen.ModDirectory);
                Plugin.Framework.RunOnFrameworkThread(() => Completed?.Invoke(report, added));
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Mod Curator: analysis failed");
                LastError = ex.Message;
            }
            finally
            {
                Interlocked.Exchange(ref running, 0);
            }
        });
    }

    // ------------------------------------------------------------------ framework thread

    private Snapshot Gather()
    {
        var snap = new Snapshot();
        TrackPlayer(snap);

        if (plugin.Penumbra.Version() is { } pv)
        {
            var p = new PenumbraState { Version = pv, ModDirectory = plugin.Penumbra.ModDirectory() };
            foreach (var (dir, name) in plugin.Penumbra.ModList())
                p.Mods.Add(new ModEntry { Dir = dir, Name = name, Path = plugin.Penumbra.ModPath(dir, name) ?? name });
            p.Mods.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
            foreach (var (id, name) in plugin.Penumbra.Collections())
                p.Collections.Add(new CollectionEntry { Id = id, Name = name, Settings = plugin.Penumbra.Settings(id) });
            p.Yourself = plugin.Penumbra.Assigned(Ipc.PenumbraIpc.CollectionYourself)?.Id;
            p.Default = plugin.Penumbra.Assigned(Ipc.PenumbraIpc.CollectionDefault)?.Id;
            p.Interface = plugin.Penumbra.Assigned(Ipc.PenumbraIpc.CollectionInterface)?.Id;
            p.Current = plugin.Penumbra.Assigned(Ipc.PenumbraIpc.CollectionCurrent)?.Id;
            if (Plugin.ObjectTable.LocalPlayer != null)
                p.PlayerEffective = plugin.Penumbra.ForObject(0)?.Id;
            snap.Penumbra = p;
        }

        if (plugin.Glamourer.Version() is { } gv)
        {
            var g = new GlamourerState { Version = gv };
            foreach (var (id, (name, path)) in plugin.Glamourer.Designs())
            {
                var d = new DesignEntry { Id = id, Name = name, Path = path };
                // The design files are read later, off this thread; only designs without a file are asked for here.
                // When the files can't be trusted (designsFromIpc), Glamourer is asked only for designs whose file
                // changed since the last scan: the others reuse what it answered then.
                var file = new FileInfo(DiskReader.DesignFile(glamourerConfigDir, id));
                if (designsFromIpc && file.Exists && ipcDesigns.TryGetValue(id, out var known) && known.Written == file.LastWriteTimeUtc)
                    DiskReader.ParseDesign(known.Json, d);
                else if ((designsFromIpc || !file.Exists) && plugin.Glamourer.Design(id) is { } j)
                {
                    DiskReader.ParseDesign(j, d);
                    if (file.Exists)
                        ipcDesigns[id] = (file.LastWriteTimeUtc, j);
                }
                g.Designs.Add(d);
            }
            if (ipcDesigns.Count > g.Designs.Count)
                foreach (var gone in ipcDesigns.Keys.Except(g.Designs.Select(d => d.Id)).ToList())
                    ipcDesigns.Remove(gone);
            g.Designs.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
            snap.Glamourer = g;
        }
        return snap;
    }

    private void TrackPlayer(Snapshot snap)
    {
        var cfg = plugin.Configuration;
        if (Plugin.ObjectTable.LocalPlayer is { } me)
        {
            var c = me.Customize;
            var code = GamePaths.RaceCode(c[(int)CustomizeIndex.Race], c[(int)CustomizeIndex.Tribe], c[(int)CustomizeIndex.Gender]);
            snap.PlayerRace = code;
            if (code != null && cfg.TrackPlayedRaces)
            {
                var name = me.Name.TextValue;
                if (!cfg.PlayedRaces.TryGetValue(code, out var names))
                {
                    cfg.PlayedRaces[code] = name;
                    plugin.SaveConfig();
                }
                else if (!names.Split(", ").Contains(name))
                {
                    cfg.PlayedRaces[code] = names.Length == 0 ? name : $"{names}, {name}";
                    plugin.SaveConfig();
                }
            }
        }
        snap.PlayedRaces = cfg.PlayedRaces.Keys.ToHashSet();
    }

    // ------------------------------------------------------------------ background

    private void ReadFiles(Snapshot snap)
    {
        if (snap.Penumbra is { } p)
        {
            // Mods are independent and the cache is thread-safe: read them in parallel (only changed mods hit the disk).
            // The first scan of the session starts from the cache saved by the previous one.
            if (p.ModDirectory.Length > 0)
                disk.LoadCache(cacheFile, p.ModDirectory);
            if (p.ModDirectory.Length > 0)
                Parallel.ForEach(p.Mods, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
                                 m => m.Files = disk.ReadMod(p.ModDirectory, m.Dir));
            disk.ForgetMissing(p.Mods.Select(m => m.Dir));
            // Mods with the same paths and file sizes might be copies: compare their bytes (only these few are read).
            if (p.ModDirectory.Length > 0)
                foreach (var m in p.Mods.Where(m => m.Files.Fingerprint.Length > 0).GroupBy(m => m.Files.Fingerprint).Where(g => g.Count() > 1).SelectMany(g => g))
                    if (DiskReader.ComputeContentHash(p.ModDirectory, m.Dir, m.Files))
                        disk.MarkDirty();
            p.CollectionFilesRead = disk.ReadCollectionFiles(penumbraConfigDir, p);
        }
        if (snap.Glamourer is { } g)
        {
            var fromFiles = 0;
            JObject? sample = null;
            foreach (var d in g.Designs.Where(d => !d.DataRead))
                if (DiskReader.ReadDesignFile(glamourerConfigDir, d.Id) is JObject j)
                {
                    DiskReader.ParseDesign(j, d);
                    fromFiles++;
                    sample ??= j;
                }
            // Every design without a single mod association is suspicious (most people link mods to designs): ask
            // Glamourer itself from the next scan on, and say in the log what the files looked like.
            if (fromFiles > 0 && !designsFromIpc && g.Designs.Count >= 5 && g.Designs.All(d => d.Mods.Count == 0))
            {
                designsFromIpc = true;
                if (!loggedDesignKeys && sample != null)
                {
                    loggedDesignKeys = true;
                    Plugin.Log.Information($"Mod Curator: no mod associations in {fromFiles} design files ({glamourerConfigDir}); asking Glamourer directly. Keys of one file: {string.Join(", ", sample.Properties().Select(p => p.Name))}");
                }
                Request(500);
            }
            g.Automation = DiskReader.ReadAutomation(glamourerConfigDir);
        }
    }
}
