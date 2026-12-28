using System;
using System.Threading;
using System.Threading.Tasks;

namespace SkinStudio.Core;

/// <summary>
/// Painting leaves behind pictures of up to 64 MB. On a computer with much memory .NET lets gigabytes of them pile up before it looks,
/// and the game, or the whole computer, runs out. After a good amount it is asked to look, in the background.
/// </summary>
public static class Garbage
{
    private const long Enough = 384L << 20;
    private const long Apart = 8000;

    private static readonly object gate = new();
    private static long allocated, at;
    private static int collections = -1;
    private static int asked;

    /// <summary>How many times it was asked to.</summary>
    public static int Asked => Volatile.Read(ref asked);

    /// <summary>Called when something big ends, from any thread.</summary>
    /// <param name="now">Without waiting for there to be much.</param>
    public static void Tidy(bool now = false)
    {
        lock (gate)
        {
            var total = GC.GetTotalAllocatedBytes();
            var count = GC.CollectionCount(2);
            if (count != collections)
            {
                (collections, allocated) = (count, collections < 0 ? 0 : total);
                if (allocated > 0 && !now)
                    return;
            }
            if (!now && (total - allocated < Enough || Environment.TickCount64 - at < Apart))
                return;
            (allocated, at) = (total, Environment.TickCount64);
            asked++;
        }
        Task.Run(() => GC.Collect(2, GCCollectionMode.Forced, false));
    }
}
