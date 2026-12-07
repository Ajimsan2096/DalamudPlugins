using Dalamud.Configuration;

namespace ModCurator;

public static class ConfigurationExtensions
{
    /// <summary>Copy of the settings the analysis reads, so the background scan never sees a collection being edited.</summary>
    public static Configuration CopyForAnalysis(this Configuration c) => new()
    {
        Spanish = c.Spanish,
        Language = c.Language,
        RaceSubfolders = c.RaceSubfolders,
        ArchiveFolder = c.ArchiveFolder.Trim().Trim('/'),
        FolderNames = new(c.FolderNames),
        DesignFolderNames = new(c.DesignFolderNames),
        FolderCollections = new(c.FolderCollections),
        Ignored = new(c.Ignored),
        PlayedRaces = new(c.PlayedRaces),
        BigFolderSize = c.BigFolderSize,
        MixedFolderSize = c.MixedFolderSize,
        SameTypeShare = c.SameTypeShare,
        UseOwnFolders = c.UseOwnFolders,
    };
}
