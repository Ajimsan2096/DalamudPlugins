using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

internal sealed class PaintStore
{
    private readonly string folder;
    private readonly Dictionary<Guid, RgbaImage> written = new();

    public PaintStore(string folder) => this.folder = folder;

    public string FileOf(Guid id) => Path.Combine(folder, $"{id:N}.tex");

    public void Save(IEnumerable<Layer> layers)
    {
        foreach (var l in layers.Where(l => l.Painted && l.Image != null))
        {
            if (written.TryGetValue(l.Id, out var w) && ReferenceEquals(w, l.Image)
                && string.Equals(l.ImagePath, FileOf(l.Id), StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                Directory.CreateDirectory(folder);
                TexWriter.Write(FileOf(l.Id), l.Image!);
                written[l.Id] = l.Image!;
                l.ImagePath = FileOf(l.Id);
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, $"Body Studio: could not save the painting of {l.Name}");
            }
        }
    }

    public void RemoveOrphans(IEnumerable<Layer> layers)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            var ids = layers.Select(l => l.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(folder, "*.tex"))
                if (!ids.Contains(Path.GetFileNameWithoutExtension(file)))
                    File.Delete(file);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the paintings folder");
        }
    }
}
