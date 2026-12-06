using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Data;

namespace ModCurator.Fixes;

/// <summary>One Endwalker hair mask and its normal map, as the mod uses them.</summary>
public sealed class HairPair
{
    public required ModEntry Mod { get; init; }
    public required string MaskLocal { get; init; }
    public required string MaskFull { get; init; }
    public string? NormalLocal { get; init; }
    public string? NormalFull { get; init; }
    /// <summary>Share of the mask that takes the hair colour, <see cref="HairChecks.Failed"/>, or null when not checked yet.</summary>
    public double? Lit => HairChecks.Get(MaskFull);
    public bool NeedsFix => Lit is { } l && l >= 0 && l < HairMath.DawntrailShare;
}
