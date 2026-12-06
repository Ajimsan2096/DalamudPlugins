using System;
using System.Collections.Generic;
using ModCurator.Ipc;

namespace ModCurator.Data;

public sealed class CollectionEntry
{
    public Guid Id;
    public string Name = string.Empty;
    public Dictionary<string, ModSetting> Settings = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Names or ids of the collections it inherits from (read from Penumbra's collection file).</summary>
    public List<string> Inherits = new();
    /// <summary>Another collection's file mentions this collection (inheritance), whatever the file format.</summary>
    public bool ReferencedByOthers;
}
