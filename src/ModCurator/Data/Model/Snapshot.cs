using System;
using System.Collections.Generic;

namespace ModCurator.Data;

/// <summary>Everything read in one scan. Built once, then only read.</summary>
public sealed class Snapshot
{
    public DateTime Time = DateTime.Now;
    public PenumbraState? Penumbra;
    public GlamourerState? Glamourer;
    /// <summary>Race codes of the characters the user plays (logged in at least once while the plugin was on, or added by hand).</summary>
    public HashSet<string> PlayedRaces = new();
    public string? PlayerRace;
    public TimeSpan Duration;
    /// <summary>Time spent on the framework thread asking Penumbra and Glamourer.</summary>
    public TimeSpan GatherTime;
}
