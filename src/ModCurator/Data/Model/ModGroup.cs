using System.Collections.Generic;

namespace ModCurator.Data;

public sealed class ModGroup
{
    public string Name = string.Empty;
    /// <summary>Single, Multi, Imc or Combining.</summary>
    public string Type = "Single";
    public readonly List<ModOption> Options = new();
    /// <summary>Combining groups only: one container per combination of options.</summary>
    public readonly List<ModOption> Containers = new();
}
