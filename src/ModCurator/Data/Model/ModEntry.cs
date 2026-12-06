using System.Collections.Generic;
using ModCurator.Ipc;

namespace ModCurator.Data;

public sealed class ModEntry
{
    public string Dir = string.Empty;
    public string Name = string.Empty;
    /// <summary>Full path in Penumbra's mod list, "Folder/Sub/Name".</summary>
    public string Path = string.Empty;
    public ModFiles Files = new();

    public string Folder => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : string.Empty;
    public string Leaf => Path.LastIndexOf('/') is var i and >= 0 ? Path[(i + 1)..] : Path;
}
