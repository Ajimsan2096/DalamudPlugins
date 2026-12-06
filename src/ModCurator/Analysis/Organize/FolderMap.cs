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
    /// <summary>Full paths of every mod now ("Folder/Name"), to detect name clashes.</summary>
    public readonly HashSet<string> Paths = new(StringComparer.OrdinalIgnoreCase);
}
