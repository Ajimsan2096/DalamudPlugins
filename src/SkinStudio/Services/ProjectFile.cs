using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>A Skin Studio mod found in Penumbra's mod folder: one that keeps its project, so it can be opened again.</summary>
public sealed record SavedProject(string Folder, string Name, string Author, DateTime Saved, int Layers);

/// <summary>
/// Reads the project a saved mod keeps (<c>skinstudio/project.json</c>, copies of the pictures and the masks of the
/// eraser), so a tattoo can be changed and saved again later, on this computer or another.
/// </summary>
public static class ProjectFile
{
    public const string Folder = "skinstudio";
    public const string File = "project.json";

    /// <summary>The Skin Studio mods in Penumbra's mod folder, the last saved first.</summary>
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
                // listed anyway: opening it says what is wrong
            }
            result.Add(new SavedProject(folder, name, author, System.IO.File.GetLastWriteTime(project), layers));
        }
        return result.OrderByDescending(p => p.Saved).ToList();
    }

    /// <summary>
    /// The layers of a saved mod, with their pictures' paths made full (they are kept beside the project) and their
    /// masks read. The pictures themselves are opened afterwards, like those of any layer.
    /// </summary>
    public static List<Layer> Load(string modDir)
    {
        var dir = Path.Combine(modDir, Folder);
        var json = JObject.Parse(System.IO.File.ReadAllText(Path.Combine(dir, File)));
        var layers = json["Layers"]?.ToObject<List<Layer>>(JsonSerializer.Create(new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace }))
                     ?? throw new InvalidDataException("project.json has no layers");
        foreach (var l in layers)
        {
            if (l.ImagePath.Length > 0 && !Path.IsPathRooted(l.ImagePath))
                l.ImagePath = Path.GetFullPath(Path.Combine(dir, l.ImagePath));
            var mask = Path.Combine(dir, $"{l.Id:N}.mask");
            if (System.IO.File.Exists(mask))
            {
                try
                {
                    l.Mask = LayerMask.FromBytes(System.IO.File.ReadAllBytes(mask));
                }
                catch
                {
                    // a damaged mask: the whole picture shows
                }
            }
        }
        return layers;
    }
}
