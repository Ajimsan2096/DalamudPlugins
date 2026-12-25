using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DalamudPlugins.Shared.Security;
using Newtonsoft.Json;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>Writes a project next to its pictures and masks, so it opens the same anywhere (<see cref="ProjectFile"/>).</summary>
internal static class ProjectWriter
{
    /// <summary>
    /// Writes the layers in <paramref name="modDir"/> and returns those whose picture could not be kept. Files no layer
    /// uses any more are removed last; <paramref name="inUse"/> are the pictures that must stay all the same.
    /// </summary>
    public static List<Layer> Write(string modDir, IEnumerable<Layer> project, SavedBody? body, IEnumerable<string>? inUse = null)
    {
        var dir = Path.GetFullPath(Path.Combine(modDir, ProjectFile.Folder));
        Directory.CreateDirectory(dir);
        var layers = project.Select(l => l.Snapshot()).ToList();
        var missing = new List<Layer>();
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ProjectFile.File };
        foreach (var l in layers)
        {
            if (l.Mask is { IsFull: false } mask)
            {
                AtomicFile.WriteAllBytes(Path.Combine(dir, ProjectFile.MaskName(l.Id)), mask.ToBytes());
                keep.Add(ProjectFile.MaskName(l.Id));
            }
            if (l.ImagePath.Length == 0 && l.Image == null)
                continue;
            if (Picture(l, dir) is { } name)
                l.ImagePath = name;
            else
            {
                // Only its name: the path says where the user's own files are.
                missing.Add(l);
                l.ImagePath = ProjectFile.PictureName(l.ImagePath);
            }
            keep.Add(l.ImagePath);
        }
        AtomicFile.WriteAllText(Path.Combine(dir, ProjectFile.File),
                                JsonConvert.SerializeObject(new { ProjectFile.Version, Body = body, Layers = layers }, Formatting.Indented));
        Tidy(dir, keep, inUse);
        return missing;
    }

    /// <summary>Puts a layer's picture in the folder and returns its name there, or null when there is none to put.</summary>
    private static string? Picture(Layer l, string dir)
    {
        try
        {
            if (!(l.Painted && l.Image != null) && File.Exists(l.ImagePath))
            {
                var copy = $"{l.Id:N}{Path.GetExtension(l.ImagePath)}";
                var target = Path.Combine(dir, copy);
                if (!string.Equals(Path.GetFullPath(l.ImagePath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    Copy(l.ImagePath, target);
                return copy;
            }
            if (l.Image == null)
                return null;
            // Painted here, or its file is gone but the picture is still open.
            var name = $"{l.Id:N}.tex";
            TexWriter.Write(Path.Combine(dir, name), l.Image);
            return name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagLog.Warning(ex, $"Body Studio: could not keep the picture of the layer {l.Id} with the project");
            return null;
        }
    }

    private static void Copy(string from, string to) => AtomicFile.Write(to, s =>
    {
        using var picture = File.OpenRead(from);
        picture.CopyTo(s);
    });

    private static void Tidy(string dir, HashSet<string> keep, IEnumerable<string>? inUse)
    {
        try
        {
            var stay = (inUse ?? Array.Empty<string>()).Where(p => p.Length > 0).Select(p => Path.GetFullPath(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(dir))
                if (!keep.Contains(Path.GetFileName(f)) && !stay.Contains(f))
                    File.Delete(f);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the project folder");
        }
    }
}
