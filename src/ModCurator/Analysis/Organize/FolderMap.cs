using System;
using System.Collections.Generic;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>What the user's own folders are used for, learnt from the mods inside them.</summary>
public sealed class FolderMap
{
    /// <summary>Every folder that exists now (and its parents).</summary>
    public readonly HashSet<string> Existing = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Folder → scheme key of the content most of its mods have (≥ 60 %, at least 2 mods).</summary>
    public readonly Dictionary<string, string> FolderKey = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Scheme key → the user's folder with most mods of that type.</summary>
    public readonly Dictionary<string, string> Home = new(StringComparer.Ordinal);
    /// <summary>"key|race" → the user's folder with most mods of that type and race.</summary>
    public readonly Dictionary<string, string> RaceHome = new(StringComparer.Ordinal);
    /// <summary>"key|M" / "key|F" → the user's folder with most mods of that type for that gender.</summary>
    public readonly Dictionary<string, string> GenderHome = new(StringComparer.Ordinal);
    /// <summary>Folder → gender most of its mods are for (≥ 80 %, at least 2 mods), learnt from their files.</summary>
    public readonly Dictionary<string, char> LearntGender = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gender a folder is for: from its name (or a parent's), else learnt from its mods. Null when unisex or unknown.</summary>
    public char? GenderOf(string folder) =>
        Genders.OfFolder(folder) ?? (LearntGender.TryGetValue(folder, out var g) ? g : null);

    /// <summary>Full paths of every mod now ("Folder/Name"), to detect name clashes.</summary>
    public readonly HashSet<string> Paths = new(StringComparer.OrdinalIgnoreCase);
}
