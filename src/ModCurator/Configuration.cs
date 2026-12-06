using System.Collections.Generic;
using Dalamud.Configuration;

namespace ModCurator;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Spanish { get; set; } = true;

    /// <summary>Add a race subfolder (e.g. "Hair/Viera M") for race-specific mods.</summary>
    public bool RaceSubfolders { get; set; }

    /// <summary>Folder for mods you keep but don't use. Mods inside it are not reported as unused or misplaced.</summary>
    public string ArchiveFolder { get; set; } = "_Archive";

    /// <summary>Custom names for the suggested folders (scheme key → folder path).</summary>
    public Dictionary<string, string> FolderNames { get; set; } = new();

    /// <summary>Keys of findings the user chose to ignore.</summary>
    public HashSet<string> Ignored { get; set; } = new();

    /// <summary>Race codes the user plays (cXXXX → character names).</summary>
    public Dictionary<string, string> PlayedRaces { get; set; } = new();

    /// <summary>Add the race of each character you log in with to <see cref="PlayedRaces"/>.</summary>
    public bool TrackPlayedRaces { get; set; } = true;

    /// <summary>Suggest the user's own folders for each type of content (learnt from what is inside them) before the default layout.</summary>
    public bool UseOwnFolders { get; set; } = true;

    /// <summary>Last scope picked in the Organize tab (see OrganizeScope).</summary>
    public int OrganizeScope { get; set; } = 1;

    /// <summary>Analyse again by itself when Penumbra or Glamourer change. Off: only when the user asks.</summary>
    public bool AutoAnalyze { get; set; } = true;

    public bool NotifyNewMods { get; set; } = true;
    public bool ShowDtr { get; set; } = true;
    public bool ShowInfo { get; set; } = true;
    public int BigFolderSize { get; set; } = 60;

    /// <summary>Shine of converted hair: 0 Soft, 1 Matte, 2 Natural (see the guide, part A4).</summary>
    public int HairShine { get; set; }

    /// <summary>Original textures saved before each hair conversion, so it can be undone.</summary>
    public List<HairBackup> HairBackups { get; set; } = new();
}

public sealed class HairBackup
{
    public System.DateTime Time { get; set; }
    public string Dir { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Folder (under the plugin's config folder) holding the original files.</summary>
    public string Folder { get; set; } = string.Empty;
    /// <summary>Mod files that were replaced, relative to the mod folder ('/' separators).</summary>
    public List<string> Files { get; set; } = new();
}

public static class ConfigurationExtensions
{
    /// <summary>Copy of the settings the analysis reads, so the background scan never sees a collection being edited.</summary>
    public static Configuration CopyForAnalysis(this Configuration c) => new()
    {
        Spanish = c.Spanish,
        RaceSubfolders = c.RaceSubfolders,
        ArchiveFolder = c.ArchiveFolder.Trim().Trim('/'),
        FolderNames = new(c.FolderNames),
        Ignored = new(c.Ignored),
        PlayedRaces = new(c.PlayedRaces),
        BigFolderSize = c.BigFolderSize,
        UseOwnFolders = c.UseOwnFolders,
    };
}
