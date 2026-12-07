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
    /// <summary>Equipment and accessory slots the design applies (weapons included).</summary>
    public int GearSlots;
    /// <summary>Appearance (customize) values the design applies.</summary>
    public int CustomizeValues;
    /// <summary>The appearance it applies is only the hair (style, colours, highlights).</summary>
    public bool HairOnly;
    /// <summary>Race code (c0801…) of the character the design was made on (stored even when race is not applied); else null.</summary>
    public string? RaceCode;
    /// <summary>The design applies race and gender (so it really is for <see cref="RaceCode"/>, not only made on it).</summary>
    public bool RaceApplied;

    public string Leaf => Path.LastIndexOf('/') is var i and >= 0 ? Path[(i + 1)..] : Path;

    public string Folder => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : string.Empty;
}
