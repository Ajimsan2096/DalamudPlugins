using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// Follows how the game goes from the moment the window is first opened: each second while someone looks, and now and then the rest of
/// the time, so that the report tells what grew and when.
/// </summary>
internal sealed class PerfMonitor : IDisposable
{
    private const int MaxSamples = 600, MaxMinutes = 360, MaxStalls = 60;
    private const double Stall = 150;

    /// <summary>A frame that took very long, and what was going on.</summary>
    public sealed record Slow(DateTime Utc, double Took, double Ours, double Collecting, string Doing);

    private readonly Workspace workspace;
    private readonly object gate = new();
    private readonly CancellationTokenSource stop = new();
    private readonly List<PerfSample> samples = new(), minutes = new();
    private readonly Queue<Slow> stalls = new();
    private Task? loop;
    private long watched;

    private long frameAt;
    private int frames;
    private double worst, oursBefore, pauseBefore;
    private long history, ofLayers, ofPainting, ofBody;
    private int layers;
    private long heldAt;

    public string? Card { get; private set; }
    public long CardMemory { get; private set; }

    public PerfMonitor(Workspace workspace) => this.workspace = workspace;

    /// <summary>Called while the window is open.</summary>
    public void Start()
    {
        if (loop != null)
            return;
        var device = Plugin.PluginInterface.UiBuilder.DeviceHandle;
        Plugin.Framework.Update += Frame;
        loop = Task.Run(() => Follow(device));
    }

    /// <summary>Called while its numbers are on screen.</summary>
    public void Watch() => Volatile.Write(ref watched, Environment.TickCount64);

    private static double Ours => Perf.Milliseconds(Job.Window) + Perf.Milliseconds(Job.Tick);

    private void Frame(IFramework _)
    {
        var now = Stopwatch.GetTimestamp();
        var (ours, pause) = (Ours, GC.GetTotalPauseDuration().TotalMilliseconds);
        if (frameAt != 0)
        {
            var took = Stopwatch.GetElapsedTime(frameAt, now).TotalMilliseconds;
            lock (gate)
            {
                frames++;
                worst = Math.Max(worst, took);
                if (took > Stall)
                {
                    stalls.Enqueue(new Slow(DateTime.UtcNow, took, ours - oursBefore, pause - pauseBefore, string.Join(", ", Perf.Running)));
                    if (stalls.Count > MaxStalls)
                        stalls.Dequeue();
                }
            }
        }
        (frameAt, oursBefore, pauseBefore) = (now, ours, pause);
        if (Environment.TickCount64 - heldAt < 1000)
            return;
        heldAt = Environment.TickCount64;
        Volatile.Write(ref history, workspace.Editor.HistoryBytes);
        layers = workspace.Layers.Count;
        (ofLayers, ofPainting, ofBody) = workspace.Held();
    }

    private async Task Follow(nint device)
    {
        try
        {
            using var probe = new SystemProbe(device);
            (Card, CardMemory) = (probe.Card, probe.CardMemory);
            var before = Perf.Jobs.Select(Perf.Milliseconds).ToArray();
            var (at, pause, ours) = (Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration(), Ours);
            while (!stop.IsCancellationRequested)
            {
                // Looks each second whether someone is looking, not to be late.
                for (var i = 0; i < 5; i++)
                {
                    await Task.Delay(1000, stop.Token).ConfigureAwait(false);
                    if (Environment.TickCount64 - Volatile.Read(ref watched) < 3000)
                        break;
                }
                var now = Stopwatch.GetTimestamp();
                var took = Stopwatch.GetElapsedTime(at, now).TotalMilliseconds;
                var spent = Perf.Jobs.Select(Perf.Milliseconds).ToArray();
                var (paused, mine) = (GC.GetTotalPauseDuration(), Ours);
                int shown;
                double longest;
                lock (gate)
                    (shown, longest, frames, worst) = (frames, worst, 0, 0);
                var (cpuGame, cpuAll) = probe.Cpu();
                var (gpuGame, gpuAll) = probe.Gpu();
                var (ram, free, total) = probe.Memory();
                var (vram, budget) = probe.VideoMemory();
                Add(new PerfSample
                {
                    Utc = DateTime.UtcNow, Fps = shown * 1000 / took, Worst = longest, PerFrame = shown == 0 ? 0 : (mine - ours) / shown,
                    Busy = spent.Select((s, i) => (s - before[i]) / took * 100).ToArray(),
                    CpuGame = cpuGame, CpuAll = cpuAll, GpuGame = gpuGame, GpuAll = gpuAll, Ram = ram, RamFree = free, RamTotal = total,
                    Net = GC.GetTotalMemory(false), NetKept = GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes, GcPause = (paused - pause).TotalMilliseconds / took * 1000,
                    Vram = vram, VramBudget = budget, History = Volatile.Read(ref history), Pictures = (ofLayers, ofPainting, ofBody), Layers = layers, Written = Perf.WrittenBytes + Perf.BriefBytes, Redraws = Perf.Redraws,
                });
                (at, before, pause, ours) = (now, spent, paused, mine);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: the performance could not be followed");
        }
    }

    private void Add(PerfSample s)
    {
        lock (gate)
        {
            samples.Add(s);
            if (samples.Count > MaxSamples)
                samples.RemoveAt(0);
            if (minutes.Count > 0 && s.Utc - minutes[^1].Utc < TimeSpan.FromSeconds(60))
                return;
            minutes.Add(s);
            if (minutes.Count > MaxMinutes)
                minutes.RemoveAt(1);
        }
    }

    public IReadOnlyList<PerfSample> Last(TimeSpan time)
    {
        var from = DateTime.UtcNow - time;
        lock (gate)
            return samples.Where(s => s.Utc >= from).ToList();
    }

    public PerfSample? First
    {
        get
        {
            lock (gate)
                return minutes.Count > 0 ? minutes[0] : null;
        }
    }

    public IReadOnlyList<Slow> Stalls
    {
        get
        {
            lock (gate)
                return stalls.ToList();
        }
    }

    /// <summary>For the report: a line a minute since the window was opened, and the frames that took longest.</summary>
    public IEnumerable<string> Describe()
    {
        List<PerfSample> all;
        List<PerfSample> last;
        lock (gate)
            (all, last) = (minutes.ToList(), samples.TakeLast(5).ToList());
        yield return $"graphics card: {Card ?? "unknown"} · {Mb(CardMemory)} MB";
        yield return $"trouble now: {(PerfVerdict.Of(last) is { Count: > 0 } found ? string.Join(", ", found) : "none")} · written {Mb(Perf.WrittenBytes)} MB, and {Mb(Perf.BriefBytes)} MB of live preview · sent to the card {Mb(Perf.UploadedBytes)} MB · redraws {Perf.Redraws} · clean-ups asked for {Garbage.Asked}, done {GC.CollectionCount(2)}";
        foreach (var j in Perf.Jobs)
            if (Perf.Times(j) > 0)
                yield return N($"  {j}: {Perf.Times(j)} times · {Perf.Milliseconds(j) / 1000:F1} s in all · {Perf.Milliseconds(j) / Perf.Times(j):F2} ms each · longest {Perf.Longest(j):F0} ms");
        yield return "time | fps, longest frame ms, plugin ms per frame | CPU game/all % | GPU game/all % | RAM game, free MB | .NET used/kept MB, pauses ms/s | VRAM game/allowed MB | ours MB: history+layers+painting+body, number of layers, written MB, redraws | busiest jobs %";
        foreach (var s in all.Concat(last))
            yield return N($"{s.Utc:HH:mm:ss} | {s.Fps:F0}, {s.Worst:F0}, {s.PerFrame:F2} | {P(s.CpuGame)}/{P(s.CpuAll)} | {P(s.GpuGame)}/{P(s.GpuAll)} | {Mb(s.Ram)}, {Mb(s.RamFree)} | {Mb(s.Net)}/{Mb(s.NetKept)}, {s.GcPause:F1} | {Mb(s.Vram)}/{Mb(s.VramBudget)} | {Mb(s.History)}+{Mb(s.Pictures.Layers)}+{Mb(s.Pictures.Painting)}+{Mb(s.Pictures.Body)}, {s.Layers}, {Mb(s.Written)}, {s.Redraws} | ") +
                         string.Join(" ", Perf.Jobs.Where(j => s.Busy[(int)j] >= 1).OrderByDescending(j => s.Busy[(int)j]).Take(4).Select(j => N($"{j} {s.Busy[(int)j]:F0}")));
        foreach (var s in Stalls)
            yield return N($"stall {s.Utc:HH:mm:ss}: {s.Took:F0} ms · plugin {s.Ours:F0} · .NET clean-up {s.Collecting:F0} · doing: {(s.Doing.Length > 0 ? s.Doing : "nothing")}");

        static string N(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
        static string P(double? v) => v?.ToString("F0", CultureInfo.InvariantCulture) ?? "?";
        static string Mb(long? v) => v is { } b ? (b >> 20).ToString(CultureInfo.InvariantCulture) : "?";
    }

    public void Dispose()
    {
        if (loop == null)
            return;
        Plugin.Framework.Update -= Frame;
        stop.Cancel();
        loop.Wait(TimeSpan.FromSeconds(3));
    }
}
