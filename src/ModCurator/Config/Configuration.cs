using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace ModCurator;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Kept for older settings files; <see cref="Language"/> is the one used.</summary>
    public bool Spanish { get; set; } = true;

    /// <summary>Interface language code ("en", "es", "de", "fr", "ja"); empty in settings saved before it existed.</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>
    /// The plugin version whose changes were last shown in the What's new window (src/Shared/Changelog); empty for a
    /// new install or someone who used the plugin before the changelog existed.
    /// </summary>
    public string LastChangelogVersion { get; set; } = string.Empty;
    public ThemeSettings Theme { get; set; } = new();

    /// <summary>Sync plugins (Player Sync, Lightless): VRAM above this (MiB) in what you share is flagged as heavy.</summary>
    public int SyncVramLimitMb { get; set; } = 375;

    /// <summary>Sync plugins: triangles above this in what you share are flagged as heavy.</summary>
    public int SyncTriangleLimit { get; set; } = 165000;

    /// <summary>Add a race subfolder (e.g. "Hair/Viera M") for race-specific mods.</summary>
    public bool RaceSubfolders { get; set; }

    /// <summary>Folder for mods you keep but don't use. Mods inside it are not reported as unused or misplaced.</summary>
    public string ArchiveFolder { get; set; } = "_Archive";

    /// <summary>Custom names for the suggested folders (scheme key → folder path).</summary>
    public Dictionary<string, string> FolderNames { get; set; } = new();

    /// <summary>Custom names for the suggested design folders (design type → folder path).</summary>
    public Dictionary<string, string> DesignFolderNames { get; set; } = new();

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
    public bool ShowInfo { get; set; } = true;
    public int BigFolderSize { get; set; } = 60;

    /// <summary>Folders with at least this many mods (and fewer than <see cref="BigFolderSize"/>) are checked for mixed types.</summary>
    public int MixedFolderSize { get; set; } = 8;

    /// <summary>Percentage of a folder one type must reach to count as "all the same type" when splitting (then it splits by race).</summary>
    public int SameTypeShare { get; set; } = 85;

    /// <summary>Shine of converted hair: 0 Soft, 1 Matte, 2 Natural (see the guide, part A4).</summary>
    public int HairShine { get; set; }

    /// <summary>Designs marked with a star in the wardrobe (shown first).</summary>
    public HashSet<Guid> FavoriteDesigns { get; set; } = new();
    /// <summary>Home panels the user folded.</summary>
    public HashSet<string> HomeFolded { get; set; } = new();

    /// <summary>No longer used (the wardrobe and the design list are separate sections now). Kept so old configs load.</summary>
    public bool DesignGallery { get; set; } = true;

    /// <summary>Folder shown in the wardrobe: null = all designs, "" = the root, "★" = favourites, else a folder path.</summary>
    public string? WardrobeFolder { get; set; }

    /// <summary>
    /// Glamourer design folders linked to a Penumbra collection (folder path → collection id). Pictures of the designs in
    /// a linked folder (or its subfolders) are taken with that collection's mods.
    /// </summary>
    public Dictionary<string, Guid> FolderCollections { get; set; } = new();

    /// <summary>Wearing or trying on a design from a linked folder also puts your character on that collection.</summary>
    public bool WearLinkedCollection { get; set; } = true;

    /// <summary>
    /// The wardrobe moved your character to a linked collection: <see cref="CollectionBeforeWear"/> is the individual
    /// assignment it had before (null: none), put back by “Back to game gear” or a design from an unlinked folder.
    /// Saved, so it can still be put back after a restart.
    /// </summary>
    public bool CollectionSwitched { get; set; }
    public Guid? CollectionBeforeWear { get; set; }

    /// <summary>Collection each picture was taken with (design id → collection id; missing = your own collection).</summary>
    public Dictionary<Guid, Guid> PictureCollections { get; set; } = new();

    /// <summary>Folder the last .mcdf was saved in (null: Documents).</summary>
    public string? McdfFolder { get; set; }

    /// <summary>Wardrobe card width (1 = 150 px at 100 % scale).</summary>
    public float CardScale { get; set; } = 1f;

    /// <summary>Take pictures in the game's fitting room dressed by Glamourer (true), or on your own character (false).</summary>
    public bool StudioPictures { get; set; } = true;

    /// <summary>Seconds to wait after applying a design before its picture is taken (gear, mods and textures load).</summary>
    public float ThumbnailDelay { get; set; } = 1.5f;

    /// <summary>Framing of the pictures: 1 = head to feet; more leaves more room around the character.</summary>
    public float ThumbnailZoom { get; set; } = 1f;

    /// <summary>Section of the main window shown last (MainWindow.Tab as int).</summary>
    public int LastSection { get; set; }

    /// <summary>Show one-time tips and the offers to start a guided tour.</summary>
    public bool TipsEnabled { get; set; } = true;

    /// <summary>Tips (and tour offers) already shown and closed.</summary>
    public HashSet<string> SeenTips { get; set; } = new();

    /// <summary>Guided tours finished or skipped (they are not offered again).</summary>
    public HashSet<string> CompletedTours { get; set; } = new();

    /// <summary>Original textures saved before each hair conversion, so it can be undone.</summary>
    public List<HairBackup> HairBackups { get; set; } = new();
}
