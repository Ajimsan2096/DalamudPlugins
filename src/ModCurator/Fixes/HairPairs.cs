using System;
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

/// <summary>Finds the Endwalker hair masks of a mod and pairs each with its normal map.</summary>
public static class HairPairs
{
    public static string Full(string modDirectory, string dir, string local) =>
        Path.Combine(modDirectory, dir, local.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Masks of a mod with their normal maps: same file name with _n instead of _s, or else the only normal of the same game path.</summary>
    public static List<HairPair> Find(string modDirectory, ModEntry m)
    {
        var files = m.Files.LegacyHairFiles;
        var normals = files.Where(x => GamePaths.HairTextureRole(x.Game) == HairRole.Normal).ToList();
        var normalLocals = normals.Select(x => x.Local).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pairs = new List<HairPair>();
        foreach (var mask in files.Where(x => GamePaths.HairTextureRole(x.Game) == HairRole.Mask)
                     .DistinctBy(x => x.Local, StringComparer.OrdinalIgnoreCase))
        {
            string? normal = null;
            if ((mask.Local.EndsWith("_s.tex", StringComparison.OrdinalIgnoreCase) || mask.Local.EndsWith("_m.tex", StringComparison.OrdinalIgnoreCase))
                && mask.Local[..^6] + "_n.tex" is var byName
                && normalLocals.FirstOrDefault(n => n.Equals(byName, StringComparison.OrdinalIgnoreCase)) is { } found)
                normal = found;
            else if (normals.Where(n => GamePaths.HairPairKey(n.Game) == GamePaths.HairPairKey(mask.Game)).Select(n => n.Local)
                         .Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: 1 } one)
                normal = one[0];
            var full = Full(modDirectory, m.Dir, mask.Local);
            if (!HairChecks.Exists(full))
                continue;
            pairs.Add(new HairPair
            {
                Mod = m,
                MaskLocal = mask.Local,
                MaskFull = full,
                NormalLocal = normal,
                NormalFull = normal == null ? null : Full(modDirectory, m.Dir, normal),
            });
        }
        return pairs;
    }
}
