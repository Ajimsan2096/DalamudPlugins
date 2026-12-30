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
    private readonly Dictionary<Guid, Seen> written = new();

    public PaintStore(string folder) => this.folder = folder;

    /// <summary>How many pictures are being kept in memory, to know whether they changed.</summary>
    internal int Remembered => written.Count;

    public string FileOf(Guid id) => Path.Combine(folder, $"{id:N}.tex");

    /// <summary>Points each painted layer to its own file, written afterwards by <see cref="Save"/>.</summary>
    public void Name(IEnumerable<Layer> layers)
    {
        foreach (var l in layers)
            if (l.Painted && l.Image != null)
                l.ImagePath = FileOf(l.Id);
    }

    /// <param name="onlyNew">Only those that have no file yet: without it, a layer would be lost if the game crashed.</param>
    public void Save(IEnumerable<Layer> layers, bool onlyNew = false)
    {
        var painted = layers.Where(l => l.Painted && l.Image != null).ToList();
        // What is noted here holds the whole picture: a deleted layer's would stay in memory.
        var ids = painted.Select(l => l.Id).ToHashSet();
        foreach (var id in written.Keys.Where(id => !ids.Contains(id)).ToList())
            written.Remove(id);
        foreach (var l in painted)
        {
            var now = Seen.Now(l.Image!.Pixels);
            if (written.TryGetValue(l.Id, out var w) && now.Same(w) || onlyNew && File.Exists(FileOf(l.Id)))
                continue;
            try
            {
                Directory.CreateDirectory(folder);
                TexWriter.Write(FileOf(l.Id), l.Image!, copies: false);
                written[l.Id] = now;
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, $"Body Studio: could not save the painting of the layer {l.Id}");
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
