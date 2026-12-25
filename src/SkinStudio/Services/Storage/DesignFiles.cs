using System;
using System.Collections.Generic;
using System.IO;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>Writes the pictures of a <see cref="Design"/> to a folder of their own.</summary>
internal static class DesignFiles
{
    /// <summary>
    /// Returns the folder and how many pictures went in. The folder is always a new one, so nothing of the user's is
    /// replaced, and it isn't made when there is nothing to write.
    /// </summary>
    public static (string Folder, int Count) Write(string parent, string name, IEnumerable<DesignPicture> pictures, Func<DesignPicture, string> nameOf)
    {
        var folder = Free(parent, ModFolder.CleanName(name), string.Empty, Directory.Exists);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var picture in pictures)
            {
                Directory.CreateDirectory(folder);
                var file = Free(folder, ModFolder.CleanName(nameOf(picture)), ".png", used.Contains);
                used.Add(file);
                PngWriter.Write(file, picture.Image);
            }
        }
        catch
        {
            foreach (var file in used)
                File.Delete(file);
            if (used.Count > 0)
                Directory.Delete(folder);
            throw;
        }
        return (folder, used.Count);
    }

    private static string Free(string parent, string name, string extension, Func<string, bool> taken)
    {
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(parent, (n == 1 ? name : $"{name} ({n})") + extension);
            if (!taken(path))
                return path;
        }
    }
}
