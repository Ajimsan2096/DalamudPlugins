using System;
using System.Collections.Generic;

namespace ModCurator.Data;

public sealed class PenumbraState
{
    public (int, int) Version;
    public string ModDirectory = string.Empty;
    public List<ModEntry> Mods = new();
    public List<CollectionEntry> Collections = new();
    public Guid? Yourself, Default, Interface, Current, PlayerEffective;
    /// <summary>Penumbra's collection files could be read (inheritance and assignments known).</summary>
    public bool CollectionFilesRead;
    /// <summary>Raw text of active_collections.json, to check whether a collection is assigned to anybody.</summary>
    public string ActiveCollectionsText = string.Empty;
}
