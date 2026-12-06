using System;
using System.Collections.Generic;

namespace ModCurator.Data;

public sealed class ModAssociation
{
    public string Name = string.Empty;
    public string Directory = string.Empty;
    public bool Remove;
    public bool Inherit;
    public Dictionary<string, List<string>> Settings = new(StringComparer.OrdinalIgnoreCase);
}
