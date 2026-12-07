using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>Result of one analysis. Immutable once built.</summary>
public sealed class Report
{
    public required Snapshot Snapshot { get; init; }
    public List<Finding> Findings { get; } = new();
    /// <summary>Suggested folder of each mod (by directory), when its content is clear.</summary>
    public Dictionary<string, string> Suggested { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Mods enabled in at least one collection.</summary>
    public HashSet<string> EnabledSomewhere { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<Area, int> Scores { get; } = new();
    /// <summary>Organizer plan with the default scope, shared with the Organize tab.</summary>
    public OrganizePlan? Plan { get; set; }
    /// <summary>Where each design should go (Glamourer), shared with the Designs tab.</summary>
    public DesignPlan? DesignPlan { get; set; }
}
