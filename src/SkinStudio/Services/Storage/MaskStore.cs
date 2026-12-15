using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// The eraser and brush masks of the layers, one <c>{id}.mask</c> file per layer in the plugin's folder (kept out of
/// the settings file, which they would make huge). Only masks that changed since they were written are written again.
/// </summary>
internal sealed class MaskStore
{
    private readonly string folder;
    /// <summary>The mask (and its revision) last written or read for each layer.</summary>
    private readonly Dictionary<Guid, (LayerMask? Mask, int Revision)> written = new();

    public MaskStore(string folder) => this.folder = folder;

    private string FileOf(Guid id) => Path.Combine(folder, $"{id:N}.mask");

    /// <summary>Writes the masks that changed, and removes the file of a layer whose mask was cleared.</summary>
    public void Save(IEnumerable<Layer> layers)
    {
        foreach (var l in layers)
        {
            var m = l.Mask;
            if (written.TryGetValue(l.Id, out var w) && ReferenceEquals(w.Mask, m) && (m == null || w.Revision == m.Revision))
                continue;
            try
            {
                if (m == null || m.IsFull)
                {
                    if (File.Exists(FileOf(l.Id)))
                        File.Delete(FileOf(l.Id));
                }
                else
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(FileOf(l.Id), m.ToBytes());
                }
                written[l.Id] = (m, m?.Revision ?? 0);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, $"Skin Studio: could not save the mask of {l.Name}");
            }
        }
    }

    /// <summary>Gives a layer without a mask the one saved for it, if any.</summary>
    public void Load(Layer layer)
    {
        try
        {
            var file = FileOf(layer.Id);
            if (layer.Mask != null || !File.Exists(file))
                return;
            layer.Mask = LayerMask.FromBytes(File.ReadAllBytes(file));
            written[layer.Id] = (layer.Mask, layer.Mask.Revision);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Skin Studio: could not read the mask of {layer.Name}");
        }
    }

    /// <summary>Removes the files of layers that no longer exist.</summary>
    public void RemoveOrphans(IEnumerable<Layer> layers)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            var ids = layers.Select(l => l.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(folder, "*.mask"))
                if (!ids.Contains(Path.GetFileNameWithoutExtension(file)))
                    File.Delete(file);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Skin Studio: could not tidy the masks folder");
        }
    }
}
