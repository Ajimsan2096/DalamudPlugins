using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>
/// Opens the pictures of the layers, shared by every layer and undo step that uses the same file. Huge pictures are
/// halved on load. Results are handed to layers on the framework thread.
/// </summary>
internal sealed class PictureStore
{
    /// <summary>Largest side of a layer's picture: bigger ones are halved on load (a 8K picture is 256 MB in memory).</summary>
    public const int MaxSide = 4096;

    /// <summary>Pictures by file, loaded or loading (two layers asking for the same file share one load).</summary>
    private readonly Dictionary<string, Task<RgbaImage>> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<Layer> loaded;
    private readonly Func<bool> stopped;

    /// <param name="loaded">Called on the framework thread once a layer got its picture.</param>
    /// <param name="stopped">True once the plugin is unloading: nothing is handed out any more.</param>
    public PictureStore(Action<Layer> loaded, Func<bool> stopped)
    {
        this.loaded = loaded;
        this.stopped = stopped;
    }

    /// <summary>
    /// Opens a layer's picture. True when it was opened. A picture changed again while this one was loading is left to
    /// its own load.
    /// </summary>
    public async Task<bool> Load(Layer layer, bool notify = true)
    {
        var path = layer.ImagePath;
        // Layers with no picture (material layers, painted layers) have nothing to open.
        if (string.IsNullOrEmpty(path))
            return true;
        try
        {
            Task<RgbaImage>? load;
            lock (cache)
                if (!cache.TryGetValue(path, out load))
                    cache[path] = load = Open(path);
            RgbaImage img;
            try
            {
                img = await load;
            }
            catch
            {
                lock (cache)
                    if (cache.TryGetValue(path, out var l) && l == load)
                        cache.Remove(path); // tried again next time
                throw;
            }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (stopped() || !string.Equals(layer.ImagePath, path, StringComparison.OrdinalIgnoreCase))
                    return;
                layer.Image = img;
                layer.ImageError = null;
                loaded(layer);
            });
            return true;
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, $"Body Studio: could not open {path}");
            var message = ex is FileNotFoundException or DirectoryNotFoundException
                ? Text.T("The file is no longer there.", "El archivo ya no está ahí.")
                : ex.Message;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (string.Equals(layer.ImagePath, path, StringComparison.OrdinalIgnoreCase))
                    layer.ImageError = message;
            });
            if (notify && !stopped())
                Plugin.Notify(Text.TF("Could not open {0}: {1}", "No se pudo abrir {0}: {1}", Path.GetFileName(path), message), true);
            return false;
        }
    }

    private static async Task<RgbaImage> Open(string path)
    {
        var img = await ImageLoader.Load(path);
        while (img.Width > MaxSide || img.Height > MaxSide)
        {
            var (px, w, h) = TexWriter.Downsample(img.Pixels, img.Width, img.Height);
            img = new RgbaImage { Width = w, Height = h, Pixels = px };
        }
        return img;
    }

    /// <summary>Opens the pictures of many layers; one message for all those that could not be opened.</summary>
    public async Task LoadAll(IReadOnlyList<Layer> layers)
    {
        var results = await Task.WhenAll(layers.Select(l => Load(l, false)));
        var failed = layers.Where((_, i) => !results[i]).Select(l => Path.GetFileName(l.ImagePath)).ToList();
        if (failed.Count > 0 && !stopped())
            Plugin.Notify(Text.TF("{0} picture(s) of your project could not be opened: {1}. Select the layer and choose its picture again.",
                                  "No se pudieron abrir {0} imagen(es) de tu proyecto: {1}. Selecciona la capa y vuelve a elegir su imagen.",
                                  failed.Count, string.Join(", ", failed.Take(5))), true);
    }

    /// <summary>Layers whose picture is not there yet get it (from the cache, at once).</summary>
    public void Ensure(IEnumerable<Layer> layers)
    {
        foreach (var l in layers.Where(l => l.Image == null && l.ImageError == null && l.ImagePath.Length > 0).ToList())
            _ = Load(l, false);
    }

    /// <summary>Forgets cached pictures no layer uses (undo steps that need one read it again).</summary>
    public void Trim(IEnumerable<Layer> layers)
    {
        var used = layers.Select(l => l.ImagePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (cache)
            foreach (var key in cache.Keys.Where(k => !used.Contains(k)).ToList())
                cache.Remove(key);
    }

    /// <summary>Opens a picture again from disk (after it was edited in another program, or found again).</summary>
    public Task<bool> Reload(Layer layer)
    {
        lock (cache)
            cache.Remove(layer.ImagePath);
        layer.ImageError = null;
        return Load(layer);
    }
}
