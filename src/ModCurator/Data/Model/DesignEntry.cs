using System;
using System.Collections.Generic;

namespace ModCurator.Data;

public sealed class DesignEntry
{
    public Guid Id;
    public string Name = string.Empty;
    /// <summary>Full path in Glamourer's design list, "Folder/Sub/Name".</summary>
    public string Path = string.Empty;
    public bool DataRead;
    public List<ModAssociation> Mods = new();
    /// <summary>Advanced customization parameters that apply hair colours.</summary>
    public List<string> AdvancedHairParameters = new();
    public List<string> Tags = new();

    public string Folder => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : string.Empty;
}
