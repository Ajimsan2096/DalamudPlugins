using System.Collections.Generic;

namespace ModCurator;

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
