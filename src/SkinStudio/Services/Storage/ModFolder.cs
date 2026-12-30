using DalamudPlugins.Shared.Security;
using System.IO;
using System.Linq;

namespace SkinStudio.Services;

internal static class ModFolder
{
    public const string DefaultName = "Body Studio";
    public const string NewProjectName = "My skin";

    public static string DisplayName(string typed) => string.IsNullOrWhiteSpace(typed) ? DefaultName : typed.Trim();

    public static string CleanName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        // "CON", "NUL"... are devices for Windows, not folders.
        return clean.Length == 0 ? DefaultName : SafePath.IsName(clean) ? clean : "_" + clean;
    }

    /// <summary>
    /// Where the file that replaces a game file goes, inside the mod's folder. The names of the textures come from the
    /// materials of the mods that are worn, so any other place, or any other kind of file, is refused.
    /// </summary>
    public static string FileFor(string modDir, string gamePath) =>
        Path.GetExtension(gamePath).ToLowerInvariant() is ".tex" or ".mtrl" or ".mdl" && SafePath.Resolve(modDir, gamePath) is { } file
            ? file
            : throw new InvalidDataException($"not a file of the game: {gamePath}");

    public static string For(string root, string name, out bool existing)
    {
        var clean = CleanName(name);
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? clean : $"{clean} ({n})";
            var dir = Path.Combine(root, candidate);
            existing = File.Exists(Path.Combine(dir, ProjectFile.Folder, ProjectFile.File));
            if (existing || !Directory.Exists(dir))
                return candidate;
        }
    }

    public static string FreeName(string root, string baseName)
    {
        if (root.Length == 0)
            return baseName;
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? baseName : $"{baseName} {n}";
            if (!Directory.Exists(Path.Combine(root, CleanName(name))))
                return name;
        }
    }
}
