using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace SkinStudio.Core;

/// <summary>What the plugin spends its time on. The first two are done on the game's thread, and the game waits for them.</summary>
public enum Job { Window, Tick, Draft, Final, Preview, View3D, Upload, Text, Strokes, Save, Reading }

/// <summary>Adds up what each kind of work takes, from any thread. It costs next to nothing, so it is always on.</summary>
public static class Perf
{
    public static readonly Job[] Jobs = Enum.GetValues<Job>();

    private static readonly long[] spent = new long[Jobs.Length], longest = new long[Jobs.Length];
    private static readonly int[] times = new int[Jobs.Length], active = new int[Jobs.Length];
    private static long wrote, briefly, uploaded;
    private static int redraws;

    public readonly struct Scope(Job job) : IDisposable
    {
        private readonly long from = Stopwatch.GetTimestamp();

        public void Dispose()
        {
            var took = Stopwatch.GetTimestamp() - from;
            var i = (int)job;
            Interlocked.Decrement(ref active[i]);
            Interlocked.Add(ref spent[i], took);
            Interlocked.Increment(ref times[i]);
            for (var most = Volatile.Read(ref longest[i]); took > most; most = Volatile.Read(ref longest[i]))
                if (Interlocked.CompareExchange(ref longest[i], took, most) == most)
                    break;
        }
    }

    public static Scope Time(Job job)
    {
        Interlocked.Increment(ref active[(int)job]);
        return new Scope(job);
    }

    /// <param name="brief">For the live preview, whose files last until the next change.</param>
    public static void Wrote(long bytes, bool brief = false) => Interlocked.Add(ref brief ? ref briefly : ref wrote, bytes);
    public static void Uploaded(long bytes) => Interlocked.Add(ref uploaded, bytes);
    public static void Redrew() => Interlocked.Increment(ref redraws);

    public static long WrittenBytes => Volatile.Read(ref wrote);
    public static long BriefBytes => Volatile.Read(ref briefly);
    public static long UploadedBytes => Volatile.Read(ref uploaded);
    public static int Redraws => Volatile.Read(ref redraws);

    public static double Milliseconds(Job job) => Stopwatch.GetElapsedTime(0, Volatile.Read(ref spent[(int)job])).TotalMilliseconds;
    public static double Longest(Job job) => Stopwatch.GetElapsedTime(0, Volatile.Read(ref longest[(int)job])).TotalMilliseconds;
    public static int Times(Job job) => Volatile.Read(ref times[(int)job]);

    /// <summary>What is being done right now, away from the game's thread.</summary>
    public static IEnumerable<Job> Running => Jobs.Where(j => j > Job.Tick && Volatile.Read(ref active[(int)j]) > 0);
}

/// <summary>How the game and the computer were for a moment. What couldn't be measured is null.</summary>
public sealed record PerfSample
{
    public DateTime Utc { get; init; }
    public double Fps { get; init; }
    /// <summary>The longest frame, in milliseconds.</summary>
    public double Worst { get; init; }
    /// <summary>What the plugin takes of each frame, in milliseconds.</summary>
    public double PerFrame { get; init; }
    /// <summary>For each <see cref="Job"/>, how much of the time it was being done.</summary>
    public required double[] Busy { get; init; }
    public double? CpuGame { get; init; }
    public double? CpuAll { get; init; }
    public double? GpuGame { get; init; }
    public double? GpuAll { get; init; }
    /// <summary>In bytes, like all that follow.</summary>
    public long Ram { get; init; }
    public long? RamFree { get; init; }
    public long? RamTotal { get; init; }
    public long Net { get; init; }
    public long NetKept { get; init; }
    public double GcPause { get; init; }
    public long? Vram { get; init; }
    public long? VramBudget { get; init; }
    /// <summary>The pictures of the undo history.</summary>
    public long History { get; init; }
    /// <summary>The pictures of the layers, of the painting and of the body that was read.</summary>
    public (long Layers, long Painting, long Body) Pictures { get; init; }
    /// <summary>What the plugin has, of all the memory of <see cref="Net"/>.</summary>
    public long Ours => History + Pictures.Layers + Pictures.Painting + Pictures.Body;
    public long Written { get; init; }
    public int Redraws { get; init; }
    public int Layers { get; init; }
}

public enum PerfTrouble { VideoMemory, Memory, Window, Gpu, Cpu, Pauses }

public static class PerfVerdict
{
    /// <summary>What is slowing the game down, the worst first.</summary>
    public static List<PerfTrouble> Of(IReadOnlyList<PerfSample> last)
    {
        var found = new List<PerfTrouble>();
        if (last.Count == 0)
            return found;
        var now = last[^1];
        if (now is { Vram: { } vram, VramBudget: { } budget and > 0 } && vram > budget * 0.95)
            found.Add(PerfTrouble.VideoMemory);
        if (now is { RamFree: { } free, RamTotal: { } total } && free < Math.Max(total * 0.07, 800L << 20))
            found.Add(PerfTrouble.Memory);
        if (last.Average(s => s.PerFrame) > 5)
            found.Add(PerfTrouble.Window);
        if (last.Average(s => s.GpuAll ?? 0) > 95)
            found.Add(PerfTrouble.Gpu);
        if (last.Average(s => s.CpuAll ?? 0) > 90)
            found.Add(PerfTrouble.Cpu);
        if (last.Average(s => s.GcPause) > 40)
            found.Add(PerfTrouble.Pauses);
        return found;
    }

    /// <summary>The use of the busiest part of the graphics card, from Windows' counters: that of a program, and that of all.</summary>
    /// <param name="counters">Named like "pid_1234_luid_0x0_0xD1B2_phys_0_eng_0_engtype_3D".</param>
    public static (double Own, double All) Gpu(IEnumerable<(string Name, double Value)> counters, int pid)
    {
        var own = new Dictionary<string, double>();
        var all = new Dictionary<string, double>();
        var mine = $"pid_{pid}_";
        foreach (var (name, value) in counters)
        {
            var at = name.IndexOf("luid", StringComparison.Ordinal);
            if (at < 0)
                continue;
            var engine = name[at..];
            all[engine] = all.GetValueOrDefault(engine) + value;
            if (name.StartsWith(mine, StringComparison.Ordinal))
                own[engine] = own.GetValueOrDefault(engine) + value;
        }
        return (Math.Min(100, own.Values.DefaultIfEmpty().Max()), Math.Min(100, all.Values.DefaultIfEmpty().Max()));
    }
}
