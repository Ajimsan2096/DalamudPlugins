using System.Collections.Generic;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Analysis;

/// <summary>One problem found, with why it matters and how to fix it.</summary>
public sealed class Finding
{
    /// <summary>Stable key (rule + item) used to remember which findings the user ignored.</summary>
    public required string Key { get; init; }
    public required string Rule { get; init; }
    public required Severity Severity { get; init; }
    public required Area Area { get; init; }
    /// <summary>The thing the finding is about (mod, design, collection or folder name).</summary>
    public required string Item { get; init; }
    public required string Detail { get; init; }
    public required string Fix { get; init; }

    public ModEntry? Mod { get; init; }
    public DesignEntry? Design { get; init; }
    public CollectionEntry? Collection { get; init; }
    /// <summary>For mods: full path the mod can be moved to with one click ("Folder/Name").</summary>
    public string? MoveTo { get; init; }
    /// <summary>For mod.name: the clean name to rename the mod to in Penumbra's list.</summary>
    public string? RenameTo { get; init; }
    /// <summary>For folder.big: the moves that split the folder into subfolders.</summary>
    public List<PlannedMove>? Split { get; init; }
    /// <summary>For mod.legacyhair: the masks (with their normal maps) that need the Dawntrail conversion.</summary>
    public List<Fixes.HairPair>? Hair { get; init; }
    /// <summary>For designs: the folder the design can be moved to ("" = root), or null.</summary>
    public string? DesignFolder { get; init; }
    /// <summary>For design.brokenmod: the association to remove.</summary>
    public ModAssociation? Association { get; init; }

    public static string SeverityName(Severity s) => s switch
    {
        Severity.Error => T("Problem", "Problema"),
        Severity.Warning => T("Warning", "Aviso"),
        Severity.Suggestion => T("Suggestion", "Sugerencia"),
        _ => T("Reminder", "Recordatorio"),
    };

    public static string AreaName(Area a) => a switch
    {
        Area.Mods => T("Penumbra mods", "Mods de Penumbra"),
        Area.Collections => T("Penumbra collections", "Colecciones de Penumbra"),
        _ => T("Glamourer", "Glamourer"),
    };
}
