using System;
using System.Collections.Generic;

namespace ModCurator.Data;

public sealed class AutomationSet
{
    public string Name = string.Empty;
    public bool Enabled;
    public List<Guid> Designs = new();
}
