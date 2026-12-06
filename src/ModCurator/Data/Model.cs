using System;
using System.Collections.Generic;
using ModCurator.Ipc;

namespace ModCurator.Data;

/// <summary>One option of an option group (or one container of a combining group): the game paths it replaces.</summary>
public sealed class ModOption
{
    public string Name = string.Empty;
    public readonly HashSet<string> Paths = new(StringComparer.Ordinal);
    public readonly HashSet<string> Manipulations = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ModGroup
{
    public string Name = string.Empty;
    /// <summary>Single, Multi, Imc or Combining.</summary>
    public string Type = "Single";
    public readonly List<ModOption> Options = new();
    /// <summary>Combining groups only: one container per combination of options.</summary>
    public readonly List<ModOption> Containers = new();
}

/// <summary>What a mod contains on disk (meta.json, default_mod.json and group_*.json).</summary>
public sealed class ModFiles
{
    public bool MetaFound;
    public int GroupFiles;
    /// <summary>Problems found while reading the mod's json files (for the diagnostics).</summary>
    public readonly List<string> ReadNotes = new();
    public string Name = string.Empty;
    public string Author = string.Empty;
    public string Version = string.Empty;
    public readonly ModOption Default = new() { Name = "Default" };
    public readonly List<ModGroup> Groups = new();

    /// <summary>Every game path the mod can touch, whatever options are chosen.</summary>
    public readonly HashSet<string> AllPaths = new(StringComparer.Ordinal);
    /// <summary>Every kind of metadata change (Rsp, Eqp, Imc, ...) in any option.</summary>
    public readonly HashSet<string> AllManipulations = new(StringComparer.OrdinalIgnoreCase);

    public ContentKind Kind = ContentKind.Unknown;
    /// <summary>Kinds that make up at least 15 % of the files, largest first.</summary>
    public readonly List<ContentKind> Kinds = new();
    /// <summary>Equipment pieces the mod changes (head, body, hands, legs, feet), from any file that names its piece.</summary>
    public readonly HashSet<ContentKind> GearSlots = new();
    /// <summary>Accessory pieces the mod changes (Earrings, Necklace, Bracelets, Ring).</summary>
    public readonly HashSet<string> AccessorySlots = new(StringComparer.Ordinal);
    /// <summary>Number of equipment and accessory pieces: 2 or more is a set / outfit.</summary>
    public int Pieces => GearSlots.Count + AccessorySlots.Count;
    /// <summary>Race codes of race-specific parts (hair, face, body, tail, ears).</summary>
    public readonly HashSet<string> Races = new(StringComparer.Ordinal);
    public bool LegacyHair;
    public bool LegacyGear;
    /// <summary>Animations, effects or sounds used by emotes.</summary>
    public bool Emote;
    /// <summary>Every replaced game path with the mod file (relative to the mod folder) that replaces it, in every option.</summary>
    public readonly List<(string Game, string Local)> FileMap = new();
    /// <summary>Endwalker-named hair textures (game path, local file) that a Dawntrail conversion would touch.</summary>
    public readonly List<(string Game, string Local)> LegacyHairFiles = new();
    /// <summary>Hash of the actual bytes of every file, computed only for mods that look like copies of another (null until then).</summary>
    public string? ContentHash;
    public long ContentStamp;
    /// <summary>Fingerprint of the replaced game paths and the sizes of the files that replace them, to spot copies of the same mod.</summary>
    public string Fingerprint = string.Empty;

    public bool IsEmpty => AllPaths.Count == 0 && AllManipulations.Count == 0 && Groups.TrueForAll(g => g.Type == "Imc" || g.Options.Count == 0);
}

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

public sealed class ModAssociation
{
    public string Name = string.Empty;
    public string Directory = string.Empty;
    public bool Remove;
    public bool Inherit;
    public Dictionary<string, List<string>> Settings = new(StringComparer.OrdinalIgnoreCase);
}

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

public sealed class AutomationSet
{
    public string Name = string.Empty;
    public bool Enabled;
    public List<Guid> Designs = new();
}

public sealed class GlamourerState
{
    public (int, int) Version;
    public List<DesignEntry> Designs = new();
    /// <summary>Null when automation.json could not be read.</summary>
    public List<AutomationSet>? Automation;
}

/// <summary>Everything read in one scan. Built once, then only read.</summary>
public sealed class Snapshot
{
    public DateTime Time = DateTime.Now;
    public PenumbraState? Penumbra;
    public GlamourerState? Glamourer;
    /// <summary>Race codes of the characters the user plays (logged in at least once while the plugin was on, or added by hand).</summary>
    public HashSet<string> PlayedRaces = new();
    public string? PlayerRace;
    public TimeSpan Duration;
    /// <summary>Time spent on the framework thread asking Penumbra and Glamourer.</summary>
    public TimeSpan GatherTime;
}
