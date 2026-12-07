using System;
using System.Collections.Generic;

namespace ModCurator.Data;

/// <summary>
/// Glamourer design folders linked to a Penumbra collection: the pictures of the designs inside are taken with that
/// collection's mods. A link covers the folder and its subfolders; a link on a subfolder wins over its parent's.
/// </summary>
public static class CollectionLinks
{
    /// <summary>The linked folder that holds <paramref name="folder"/> (itself or the closest parent) and its collection.</summary>
    public static (string Folder, Guid Collection)? For(string folder, IReadOnlyDictionary<string, Guid> links)
    {
        if (links.Count == 0)
            return null;
        var path = Clean(folder);
        if (path.Length == 0)
            return null;
        while (true)
        {
            foreach (var (linked, id) in links)
                if (string.Equals(Clean(linked), path, StringComparison.OrdinalIgnoreCase))
                    return (linked, id);
            var cut = path.LastIndexOf('/');
            if (cut < 0)
                return null;
            path = path[..cut];
        }
    }

    /// <summary>True when <paramref name="folder"/> is <paramref name="parent"/> or inside it.</summary>
    public static bool IsInside(string folder, string parent)
    {
        folder = Clean(folder);
        parent = Clean(parent);
        return parent.Length == 0
            || folder.Equals(parent, StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A folder name made from a collection name: no slashes, no spaces at the ends.</summary>
    public static string FolderName(string collection)
    {
        var name = collection.Replace('/', '-').Replace('\\', '-').Trim();
        return name.Length == 0 ? "Collection" : name;
    }

    private static string Clean(string folder) => folder.Trim().Trim('/');
}
