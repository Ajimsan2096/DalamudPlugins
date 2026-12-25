using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

public sealed record SavedProject(string Folder, string Name, string Author, DateTime Saved, int Layers);

public static class ProjectFile
{
    public const string Folder = "skinstudio";
    public const string File = "project.json";

    public static List<SavedProject> Find(string modRoot)
    {
        var result = new List<SavedProject>();
        if (string.IsNullOrEmpty(modRoot) || !Directory.Exists(modRoot))
            return result;
        foreach (var dir in Directory.EnumerateDirectories(modRoot))
        {
            var project = Path.Combine(dir, Folder, File);
            if (!System.IO.File.Exists(project))
                continue;
            var folder = Path.GetFileName(dir);
            string name = folder, author = string.Empty;
            var layers = 0;
            try
            {
                var meta = Path.Combine(dir, "meta.json");
                if (System.IO.File.Exists(meta))
                {
                    var m = JObject.Parse(System.IO.File.ReadAllText(meta));
                    name = m["Name"]?.ToString() is { Length: > 0 } n ? n : folder;
                    author = m["Author"]?.ToString() ?? string.Empty;
                }
                layers = (JObject.Parse(System.IO.File.ReadAllText(project))["Layers"] as JArray)?.Count ?? 0;
            }
            catch
            {
            }
            result.Add(new SavedProject(folder, name, author, System.IO.File.GetLastWriteTime(project), layers));
        }
        return result.OrderByDescending(p => p.Saved).ToList();
    }

    public static List<Layer> Load(string modDir)
    {
        var dir = Path.Combine(modDir, Folder);
        var json = JObject.Parse(System.IO.File.ReadAllText(Path.Combine(dir, File)));
        var layers = json["Layers"]?.ToObject<List<Layer>>(JsonSerializer.Create(new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace }))
                     ?? throw new InvalidDataException("project.json has no layers");
        layers.RemoveAll(l => l == null);
        var ids = new HashSet<Guid>();
        foreach (var l in layers)
        {
            LayerCheck.Repair(l);
            l.ImagePath = PictureIn(dir, l.ImagePath);
            var mask = Path.Combine(dir, $"{l.Id:N}.mask");
            if (System.IO.File.Exists(mask))
            {
                try
                {
                    l.Mask = LayerMask.FromBytes(System.IO.File.ReadAllBytes(mask));
                }
                catch
                {
                }
            }
            if (!ids.Add(l.Id))
                l.Id = Guid.NewGuid();
        }
        return layers;
    }

    /// <summary>
    /// Where a picture of a project is: always inside the project's own folder. The project can be somebody else's mod,
    /// and its pictures are opened right away: a path to another place would read files of this computer, and one to a
    /// server ("\\server\picture.png") would send it the user's Windows credentials. Of such a path only its file name counts.
    /// </summary>
    private static string PictureIn(string dir, string path)
    {
        if (path.Length == 0)
            return path;
        return SafePath.Resolve(dir, path) ?? SafePath.Resolve(dir, path[(path.LastIndexOfAny(new[] { '/', '\\' }) + 1)..]) ?? string.Empty;
    }
}
