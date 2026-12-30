using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <param name="Mod">For layers kept without saving, the mod they were last saved in.</param>
public sealed record SavedProject(string Folder, string Name, string Author, DateTime Saved, int Layers, string Mod = "");

public sealed record LoadedProject(List<Layer> Layers, SavedBody? Body);

public static class ProjectFile
{
    public const string Folder = "skinstudio";
    public const string File = "project.json";
    /// <summary>2: the body it was made on is saved too, and pictures are always next to it.</summary>
    public const int Version = 2;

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
            string name = folder, author = string.Empty, mod = string.Empty;
            var layers = 0;
            try
            {
                var meta = Path.Combine(dir, "meta.json");
                if (System.IO.File.Exists(meta))
                {
                    var m = JObject.Parse(System.IO.File.ReadAllText(meta));
                    name = m["Name"]?.ToString() is { Length: > 0 } n ? n : folder;
                    author = m["Author"]?.ToString() ?? string.Empty;
                    mod = m["SavedIn"]?.ToString() ?? string.Empty;
                }
                layers = (JObject.Parse(System.IO.File.ReadAllText(project))["Layers"] as JArray)?.Count ?? 0;
            }
            catch
            {
            }
            result.Add(new SavedProject(folder, name, author, System.IO.File.GetLastWriteTime(project), layers, mod));
        }
        return result.OrderByDescending(p => p.Saved).ToList();
    }

    /// <summary>
    /// Reads the layers of a saved mod. It may come from anyone: pictures are only taken from the project's own folder.
    /// </summary>
    public static LoadedProject Load(string modDir)
    {
        var dir = Path.GetFullPath(Path.Combine(modDir, Folder));
        var json = JObject.Parse(System.IO.File.ReadAllText(Path.Combine(dir, File)));
        if (json["Version"]?.Value<int>() is > Version)
            throw new InvalidDataException(Text.T("it was saved with a newer version of Body Studio: update the plugin to open it.",
                                                  "se guardó con una versión más nueva de Body Studio: actualiza el plugin para abrirlo."));
        var layers = json["Layers"]?.ToObject<List<Layer?>>(Reader)?.OfType<Layer>().ToList() ?? throw new InvalidDataException("project.json has no layers");
        var ids = new HashSet<Guid>();
        foreach (var l in layers)
        {
            LayerCheck.Repair(l);
            l.ImagePath = PictureIn(dir, l.ImagePath);
            var mask = Path.Combine(dir, MaskName(l.Id));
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
        return new LoadedProject(layers, BodyOf(json["Body"]));
    }

    private static JsonSerializer Reader =>
        JsonSerializer.Create(new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace, NullValueHandling = NullValueHandling.Ignore });

    /// <summary>The body the project was made on. Without a usable one, its layers find their place by their textures.</summary>
    private static SavedBody? BodyOf(JToken? json)
    {
        try
        {
            var body = json?.ToObject<SavedBody>(Reader);
            body?.Skins.RemoveAll(s => s == null);
            return body;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The name of a file without its folders, whichever system wrote the path. Empty when it has none.</summary>
    public static string PictureName(string path)
    {
        var name = path[(path.LastIndexOfAny(new[] { '/', '\\', ':' }) + 1)..];
        return SafePath.IsName(name) ? name : string.Empty;
    }

    public static string MaskName(Guid layer) => $"{layer:N}.mask";

    /// <summary>
    /// Where a picture of a project is: always inside the project's own folder. The project can be somebody else's mod,
    /// and its pictures are opened right away: a path to another place would read files of this computer, and one to a
    /// server ("\\server\picture.png") would send it the user's Windows credentials. Of such a path only its file name counts.
    /// </summary>
    private static string PictureIn(string dir, string path)
    {
        if (path.Length == 0)
            return path;
        return SafePath.Resolve(dir, path) ?? SafePath.Resolve(dir, PictureName(path)) ?? string.Empty;
    }
}
