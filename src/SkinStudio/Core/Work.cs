using System;
using System.Threading;
using System.Threading.Tasks;

namespace SkinStudio.Core;

/// <summary>How many threads background work takes, so the game keeps some to itself.</summary>
public static class Work
{
    private static readonly int QuickThreads = Math.Max(2, Environment.ProcessorCount * 3 / 4);
    private static readonly int CalmThreads = Math.Max(1, Environment.ProcessorCount / 3);

    public static ParallelOptions Quick(CancellationToken ct = default) => new() { MaxDegreeOfParallelism = QuickThreads, CancellationToken = ct };

    public static ParallelOptions Calm(CancellationToken ct = default) => new() { MaxDegreeOfParallelism = CalmThreads, CancellationToken = ct };
}
