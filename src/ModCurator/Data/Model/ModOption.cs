using System;
using System.Collections.Generic;

namespace ModCurator.Data;

/// <summary>One option of an option group (or one container of a combining group): the game paths it replaces.</summary>
public sealed class ModOption
{
    public string Name = string.Empty;
    public readonly HashSet<string> Paths = new(StringComparer.Ordinal);
    public readonly HashSet<string> Manipulations = new(StringComparer.OrdinalIgnoreCase);
}
