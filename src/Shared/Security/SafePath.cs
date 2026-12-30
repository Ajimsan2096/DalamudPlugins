using System;
using System.IO;
using System.Linq;

namespace DalamudPlugins.Shared.Security;

/// <summary>
/// Paths written inside files that other people made (a mod's json, a material, a shared project). None of them may
/// lead outside the folder they belong to: "..\..\file", "C:\file" and above all "\\server\share\file", which makes
/// Windows send the user's credentials to that server just by checking whether the file exists. So a path is judged
/// by its text, before anything touches the disk.
/// </summary>
public static class SafePath
{
    private static readonly string[] Devices =
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// The full path of <paramref name="relative"/> inside <paramref name="root"/>, or null when it is not a plain
    /// relative path that stays inside it. Never touches the disk.
    /// </summary>
    public static string? Resolve(string? root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(root) || !IsRelative(relative))
            return null;
        try
        {
            var local = relative!.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var full = Path.GetFullPath(Path.Combine(root, local));
            return IsInside(root, full) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>True for "folder/file.ext": no root, drive, server, "..", stream (":"), wildcard or device name.</summary>
    public static bool IsRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024 || path[0] is '/' or '\\')
            return false;
        if (path.Any(c => c < ' ' || c is ':' or '*' or '?' or '"' or '<' or '>' or '|'))
            return false;
        foreach (var part in path.Split('/', '\\'))
        {
            // "..", "..." and ".. " all mean trouble on Windows; a lone "." is harmless.
            if (part.Length > 1 && part.All(c => c is '.' or ' '))
                return false;
            var stem = part.Split('.')[0].TrimEnd(' ');
            if (Devices.Contains(stem, StringComparer.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    /// <summary>True for a single file or folder name that can be used as it is.</summary>
    public static bool IsName(string? name) => IsRelative(name) && name!.IndexOfAny(new[] { '/', '\\' }) < 0 && name != ".";

    /// <summary>True when <paramref name="full"/> is a path below <paramref name="root"/> (not the root itself).</summary>
    public static bool IsInside(string? root, string? full)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(full) || !Path.IsPathFullyQualified(full))
            return false;
        try
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            var target = Path.GetFullPath(full);
            return target.Length > folder.Length && target.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// True for a path on another computer or a device ("\\server\share", "//server/share", "\\?\..."). Opening one
    /// can send the user's Windows credentials away.
    /// </summary>
    public static bool IsNetworkOrDevice(string? path) =>
        path is { Length: >= 2 } && path[0] is '/' or '\\' && path[1] is '/' or '\\';
}
