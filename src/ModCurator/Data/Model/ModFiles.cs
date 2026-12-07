using System;
using System.Collections.Generic;

namespace ModCurator.Data;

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
    /// <summary>Hairstyle numbers the mod changes ("h0101"…).</summary>
    public readonly SortedSet<string> Hairstyles = new(StringComparer.Ordinal);
    /// <summary>'M' or 'F' when the mod is for one gender (from its files, else its name), null for unisex or unknown.</summary>
    public char? Gender;
    /// <summary>Distinct equipment and accessory models it changes; many of them is a refit or texture pack.</summary>
    public int Items;
    /// <summary>It ships face models (a sculpt), not only face textures.</summary>
    public bool FaceModels;
    public bool LegacyHair;
    public bool LegacyGear;
    /// <summary>Animations, effects or sounds used by emotes.</summary>
    public bool Emote;
    /// <summary>Every replaced game path with the mod file (relative to the mod folder) that replaces it, in every option.</summary>
    public readonly List<(string Game, string Local)> FileMap = new();
    /// <summary>Endwalker-named hair textures (game path, local file) that a Dawntrail conversion would touch.</summary>
    public readonly List<(string Game, string Local)> LegacyHairFiles = new();
    /// <summary>Hash of the actual bytes of every file, computed only for mods that look like copies of another (null until then).</summary>
    /// <summary>Size on disk of the files the mod uses (each file once).</summary>
    public long Bytes;
    public string? ContentHash;
    public long ContentStamp;
    /// <summary>Fingerprint of the replaced game paths and the sizes of the files that replace them, to spot copies of the same mod.</summary>
    public string Fingerprint = string.Empty;

    public bool IsEmpty => AllPaths.Count == 0 && AllManipulations.Count == 0 && Groups.TrueForAll(g => g.Type == "Imc" || g.Options.Count == 0);
}
