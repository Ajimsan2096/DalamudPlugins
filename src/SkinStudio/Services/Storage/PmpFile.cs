using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using DalamudPlugins.Shared.Security;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// Packs a saved mod to share it. The layers and their pictures go in only when asked for, and then without guides and
/// hidden layers: those are the author's own notes, and nobody sees them in the mod.
/// </summary>
internal static class PmpFile
{
    public static void Write(string modDir, string pmp, bool withLayers) => AtomicFile.Write(pmp, pack =>
    {
        modDir = Path.GetFullPath(modDir);
        using var zip = new ZipArchive(pack, ZipArchiveMode.Create, true);
        var project = Path.Combine(modDir, ProjectFile.Folder) + Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories))
            if (!file.StartsWith(project, StringComparison.OrdinalIgnoreCase))
                zip.CreateEntryFromFile(file, Path.GetRelativePath(modDir, file).Replace('\\', '/'), CompressionLevel.Optimal);
        if (withLayers)
            AddLayers(zip, project);
    });

    private static void AddLayers(ZipArchive zip, string project)
    {
        var json = JObject.Parse(File.ReadAllText(project + ProjectFile.File));
        var shown = new JArray();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in json["Layers"] as JArray ?? new JArray())
        {
            if (token.ToObject<Layer>() is not { Visible: true, IsGuide: false } layer)
                continue;
            shown.Add(token.DeepClone());
            files.Add(ProjectFile.MaskName(layer.Id));
            if (ProjectFile.PictureName(layer.ImagePath) is { Length: > 0 } picture)
                files.Add(picture);
        }
        json["Layers"] = shown;
        foreach (var name in files.Where(f => File.Exists(project + f)))
            zip.CreateEntryFromFile(project + name, $"{ProjectFile.Folder}/{name}", CompressionLevel.Optimal);
        using var text = new StreamWriter(zip.CreateEntry($"{ProjectFile.Folder}/{ProjectFile.File}", CompressionLevel.Optimal).Open());
        text.Write(json.ToString(Formatting.Indented));
    }
}
