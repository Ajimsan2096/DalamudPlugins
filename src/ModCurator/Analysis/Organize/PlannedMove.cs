using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;

namespace ModCurator.Analysis;

/// <summary>One move the organizer proposes.</summary>
public sealed class PlannedMove
{
    public required ModEntry Mod { get; init; }
    public required string To { get; init; }
    public required string Reason { get; init; }
    /// <summary>The target folder does not exist yet; Penumbra creates it on the move.</summary>
    public bool NewFolder { get; init; }
    /// <summary>Another mod already has (or would get) the same path, so Penumbra may refuse the move.</summary>
    public bool Clash { get; set; }
    public string ToPath => $"{To}/{Mod.Leaf}";
}
