using System.Collections.Generic;
using ModCurator.Data;

namespace ModCurator.Analysis;

public sealed class OrganizePlan
{
    public List<PlannedMove> Moves { get; } = new();
    /// <summary>Mods whose content is not clear enough to place; they stay where they are.</summary>
    public List<ModEntry> Unclear { get; } = new();
    public int Kept;
    public FolderMap Map = new();
}
