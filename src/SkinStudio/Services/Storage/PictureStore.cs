using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

internal sealed class PictureStore
{
    public const int MaxSide = 4096;

    private static readonly SemaphoreSlim Opening = new(3);

    private readonly Dictionary<string, Task<RgbaImage>> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<Layer> loaded;
    private readonly Func<bool> stopped;

    public PictureStore(Action<Layer> loaded, Func<bool> stopped)
    {
        this.loaded = loaded;
        this.stopped = stopped;
    }

    public async Task<bool> Load(Layer layer, bool notify = true)
    {
        var path = layer.ImagePath;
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
                        cache.Remove(path);
                throw;
            }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (stopped() || !string.Equals(layer.ImagePath, path, StringComparison.OrdinalIgnoreCase))
                    return;
                layer.Image = img;
                layer.ImageError = null;
                // A painting is only of its layer, and the first stroke makes another picture: this one would be kept for nothing.
                if (layer.Painted)
                    lock (cache)
                        cache.Remove(path);
                loaded(layer);
            });
            return true;
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, $"Body Studio: could not open the picture of the layer {layer.Id} ({Path.GetExtension(path)})");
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

    /// <summary>A few at a time: a big project would otherwise take several times its size, in memory and in the graphics card, while it opens.</summary>
    private static Task<RgbaImage> Open(string path) => Task.Run(async () =>
    {
        await Opening.WaitAsync().ConfigureAwait(false);
        try
        {
            var img = await ImageLoader.Load(path).ConfigureAwait(false);
            while (img.Width > MaxSide || img.Height > MaxSide)
            {
                var (px, w, h) = TexWriter.Downsample(img.Pixels, img.Width, img.Height);
                img = new RgbaImage { Width = w, Height = h, Pixels = px };
            }
            return img;
        }
        finally
        {
            Opening.Release();
        }
    });

    public async Task LoadAll(IReadOnlyList<Layer> layers)
    {
        var results = await Task.WhenAll(layers.Select(l => Load(l, false)));
        var failed = layers.Where((_, i) => !results[i]).Select(l => Path.GetFileName(l.ImagePath)).ToList();
        if (failed.Count > 0 && !stopped())
            Plugin.Notify(Text.TF("{0} picture(s) of your project could not be opened: {1}. Select the layer and choose its picture again.",
                                  "No se pudieron abrir {0} imagen(es) de tu proyecto: {1}. Selecciona la capa y vuelve a elegir su imagen.",
                                  failed.Count, string.Join(", ", failed.Take(5))), true);
    }

    public void Ensure(IEnumerable<Layer> layers)
    {
        foreach (var l in layers.Where(l => l.Image == null && l.ImageError == null && l.ImagePath.Length > 0).ToList())
            _ = Load(l, false);
    }

    public void Trim(IEnumerable<Layer> layers)
    {
        var used = layers.Select(l => l.ImagePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (cache)
            foreach (var key in cache.Keys.Where(k => !used.Contains(k)).ToList())
                cache.Remove(key);
    }

    public Task<bool> Reload(Layer layer)
    {
        lock (cache)
            cache.Remove(layer.ImagePath);
        layer.ImageError = null;
        return Load(layer);
    }
}
