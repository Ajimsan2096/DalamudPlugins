using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;

namespace SkinStudio.Services;

/// <summary>
/// The mods the edited project is saved in, among those that are on. The skin is read as it is under them: taking their
/// painted textures for clean skin would paint the layers again on every save.
/// </summary>
internal sealed class OwnMods
{
    private readonly string root;

    /// <summary>Every mod saved with Body Studio that is on.</summary>
    public IReadOnlyList<SavedMod> Saved { get; }

    public IReadOnlySet<string> Folders { get; }

    private OwnMods(string root, IReadOnlyList<SavedMod> saved, IReadOnlySet<string> folders) => (this.root, Saved, Folders) = (root, saved, folders);

    public static OwnMods Find(string root, IEnumerable<string> on, ProjectIdentity project)
    {
        var saved = on.Select(f => Read(root, f)).OfType<SavedMod>().ToList();
        return new OwnMods(root, saved, saved.Where(project.Replaces).Select(m => m.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    public bool Holds(string file) => Owner(file) is { } folder && Folders.Contains(folder);

    /// <summary>The mod a file belongs to: its folder right under Penumbra's.</summary>
    public string? Owner(string file)
    {
        if (root.Length == 0 || !Path.IsPathRooted(file))
            return null;
        try
        {
            var inside = Path.GetRelativePath(root, file);
            if (inside.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(inside))
                return null;
            var end = inside.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
            return end > 0 ? inside[..end] : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static SavedMod? Read(string root, string folder)
    {
        if (root.Length == 0)
            return null;
        var file = Path.Combine(root, folder, ProjectFile.Folder, ProjectFile.File);
        if (!File.Exists(file))
            return null;
        var ids = new HashSet<Guid>();
        try
        {
            foreach (var l in JObject.Parse(File.ReadAllText(file))["Layers"] as JArray ?? new JArray())
                if (Guid.TryParse((l as JObject)?["Id"]?.ToString(), out var id))
                    ids.Add(id);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            DiagLog.Debug(ex, $"Body Studio: could not read which layers are in {folder}");
        }
        return new SavedMod(folder, ids);
    }
}
