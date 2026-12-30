using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class MaskStore
{
    private readonly string folder;
    private readonly Dictionary<Guid, (LayerMask? Mask, int Revision)> written = new();

    public MaskStore(string folder) => this.folder = folder;

    private string FileOf(Guid id) => Path.Combine(folder, $"{id:N}.mask");

    /// <summary>How many masks are being kept in memory, to know whether they changed.</summary>
    internal int Remembered
    {
        get
        {
            lock (written)
                return written.Count;
        }
    }

    public void Save(IEnumerable<Layer> layers)
    {
        var all = layers.ToList();
        // What is noted here holds the mask: a deleted layer's would stay in memory.
        var ids = all.Select(l => l.Id).ToHashSet();
        lock (written)
            foreach (var id in written.Keys.Where(id => !ids.Contains(id)).ToList())
                written.Remove(id);
        foreach (var l in all)
        {
            var m = l.Mask;
            bool known;
            (LayerMask? Mask, int Revision) w;
            lock (written)
                known = written.TryGetValue(l.Id, out w);
            if (known && ReferenceEquals(w.Mask, m) && (m == null || w.Revision == m.Revision))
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
                    AtomicFile.WriteAllBytes(FileOf(l.Id), m.ToBytes());
                }
                lock (written)
                    written[l.Id] = (m, m?.Revision ?? 0);
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, $"Body Studio: could not save the mask of the layer {l.Id}");
            }
        }
    }

    public void Load(Layer layer)
    {
        try
        {
            var file = FileOf(layer.Id);
            if (layer.Mask != null || !File.Exists(file))
                return;
            layer.Mask = LayerMask.FromBytes(File.ReadAllBytes(file));
            lock (written)
                written[layer.Id] = (layer.Mask, layer.Mask.Revision);
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, $"Body Studio: could not read the mask of the layer {layer.Id}");
        }
    }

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
            DiagLog.Debug(ex, "Body Studio: could not tidy the masks folder");
        }
    }
}
