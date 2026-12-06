using System.Collections.Generic;

namespace ModCurator.Data;

public sealed class GlamourerState
{
    public (int, int) Version;
    public List<DesignEntry> Designs = new();
    /// <summary>Null when automation.json could not be read.</summary>
    public List<AutomationSet>? Automation;
}
