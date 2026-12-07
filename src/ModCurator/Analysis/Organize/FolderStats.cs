using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;

namespace ModCurator.Analysis;

/// <summary>What one folder of Penumbra's mod list holds.</summary>
public sealed class FolderStat
{
    /// <summary>Full folder path ("" for the root).</summary>
    public string Path = string.Empty;
    /// <summary>Mods directly inside.</summary>
    public int Direct;
    /// <summary>Mods inside, subfolders included.</summary>
    public int Total;
    /// <summary>Subfolders directly inside.</summary>
    public int Subfolders;
    /// <summary>Size on disk of every mod inside, subfolders included.</summary>
    public long Bytes;
    /// <summary>Types of the mods directly inside, most common first.</summary>
    public List<(string Type, int Count)> Types = new();
    /// <summary>Open findings about the folder or a mod directly inside it.</summary>
    public int Issues;

    public int Depth => Path.Length == 0 ? 0 : Path.Count(c => c == '/') + 1;
    public string Leaf => Path.LastIndexOf('/') is var i and >= 0 ? Path[(i + 1)..] : Path;
}

public static class FolderStats
{
    /// <summary>One entry per folder (and the root), sorted like a tree.</summary>
    public static List<FolderStat> Build(PenumbraState p, Report? report, ICollection<string> ignored)
    {
        var map = new Dictionary<string, FolderStat>(StringComparer.OrdinalIgnoreCase);
        FolderStat Get(string path)
        {
            if (!map.TryGetValue(path, out var s))
            {
                map[path] = s = new FolderStat { Path = path };
                if (path.Length > 0)
                    Get(path.LastIndexOf('/') is var i and > 0 ? path[..i] : string.Empty).Subfolders++;
            }
            return s;
        }

        Get(string.Empty);
        var types = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in p.Mods)
        {
            var own = Get(m.Folder);
            own.Direct++;
            var type = Splitter.TypeName(m.Files) ?? GamePaths.KindName(m.Files.Kind);
            if (!types.TryGetValue(m.Folder, out var t))
                types[m.Folder] = t = new Dictionary<string, int>(StringComparer.Ordinal);
            t[type] = t.GetValueOrDefault(type) + 1;
            // The mod counts in its folder and in every folder above it.
            for (var path = m.Folder; ; path = path.LastIndexOf('/') is var i and > 0 ? path[..i] : string.Empty)
            {
                var s = Get(path);
                s.Total++;
                s.Bytes += m.Files.Bytes;
                if (path.Length == 0)
                    break;
            }
        }
        foreach (var (folder, t) in types)
            map[folder].Types = t.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Select(x => (x.Key, x.Value)).ToList();

        if (report != null)
            foreach (var f in report.Findings.Where(f => !ignored.Contains(f.Key)))
            {
                var folder = f.Mod?.Folder ?? (f.Rule.StartsWith("folder.", StringComparison.Ordinal) ? f.Item : null);
                if (folder != null && map.TryGetValue(folder, out var s))
                    s.Issues++;
            }

        return map.Values.OrderBy(s => s.Path.Replace('/', '\u0001'), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"1.2 GB", "340 MB", "12 KB".</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B",
    };
}
