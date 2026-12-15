using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>
/// The project being edited: the body read from your character, the layers, the painted textures (kept up to date
/// in the background a moment after each change) and the live preview on your character.
/// </summary>
internal sealed class Workspace : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly Plugin plugin;
    private readonly string previewDir;

    public BodyScan? Scan { get; private set; }
    public bool Scanning { get; private set; }
    public string? ScanError { get; private set; }

    /// <summary>Painted textures by game path (only those some layer reaches).</summary>
    public IReadOnlyDictionary<string, RgbaImage> Baked => baked;
    private Dictionary<string, RgbaImage> baked = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Goes up each time <see cref="Baked"/> changes.</summary>
    public int Revision { get; private set; }
    public bool Baking => bakeTask is { IsCompleted: false };
    /// <summary>A change is waiting to be painted or being painted.</summary>
    public bool Pending => dirty || Baking;

    /// <summary>Copies for the canvas (at most <see cref="DisplaySize"/> and opaque), made in the background.</summary>
    private Dictionary<string, RgbaImage> bakedDisplay = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RgbaImage> originalDisplay = new(StringComparer.OrdinalIgnoreCase);
    public const int DisplaySize = 2048;
    public string? BakeError { get; private set; }
    /// <summary>Layers of the last painting that landed on no skin at all (placed where the body has no surface).</summary>
    public IReadOnlySet<Guid> OffSkin => offSkin;
    private HashSet<Guid> offSkin = new();

    private bool dirty;
    private DateTime dirtyAt;
    private CancellationTokenSource? bakeCts;
    private Task? bakeTask;

    // live preview
    private Guid? previewCollection;
    private int previewCounter;
    public string? PreviewError { get; private set; }
    public bool PreviewActive => previewCollection != null;

    public Workspace(Plugin plugin)
    {
        this.plugin = plugin;
        previewDir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "preview");
        maskDir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "masks");
        try
        {
            if (Directory.Exists(previewDir))
                Directory.Delete(previewDir, true);
        }
        catch
        {
            // a file still in use from a crash: it is overwritten or cleaned next time
        }
        Plugin.Framework.Update += Tick;
        RemoveOrphanMasks();
        _ = LoadAtStart();
    }

    public void Dispose()
    {
        disposed = true;
        Plugin.Framework.Update -= Tick;
        bakeCts?.Cancel();
        StopPreview();
    }

    private volatile bool disposed;

    /// <summary>The pictures of the saved project; one message for all those that could not be opened.</summary>
    private async Task LoadAtStart()
    {
        var layers = Layers.ToList();
        var results = await Task.WhenAll(layers.Select(l => LoadImage(l, false)));
        var failed = layers.Where((_, i) => !results[i]).Select(l => System.IO.Path.GetFileName(l.ImagePath)).ToList();
        if (failed.Count > 0 && !disposed)
            Plugin.Notify(Text.TF("{0} picture(s) of your project could not be opened: {1}. Select the layer and choose its picture again.",
                                  "No se pudieron abrir {0} imagen(es) de tu proyecto: {1}. Selecciona la capa y vuelve a elegir su imagen.",
                                  failed.Count, string.Join(", ", failed.Take(5))), true);
    }

    public List<Layer> Layers => plugin.Configuration.Layers;

    /// <summary>Something changed: the textures are painted again a moment later.</summary>
    public void MarkDirty()
    {
        dirty = true;
        dirtyAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Something changes continuously (a brush stroke): painted again at most every moment, without waiting for it
    /// to stop.
    /// </summary>
    public void MarkChanged()
    {
        if (dirty)
            return;
        dirty = true;
        dirtyAt = DateTime.UtcNow;
    }

    /// <summary>Layers changed and should be saved (cheap enough to do on every edit that ends).</summary>
    public void Save()
    {
        plugin.SaveConfig();
        SaveMasks();
        TrimPictureCache();
        MarkDirty();
    }

    // ------------------------------------------------------------------ masks (eraser and brush)

    private readonly string maskDir;
    /// <summary>The mask (and its revision) last written for each layer.</summary>
    private readonly Dictionary<Guid, (LayerMask? Mask, int Revision)> writtenMasks = new();

    private string MaskFile(Guid id) => Path.Combine(maskDir, $"{id:N}.mask");

    /// <summary>Writes the masks that changed, and removes the file of a layer whose mask was cleared.</summary>
    public void SaveMasks()
    {
        foreach (var l in Layers)
        {
            var m = l.Mask;
            if (writtenMasks.TryGetValue(l.Id, out var w) && ReferenceEquals(w.Mask, m) && (m == null || w.Revision == m.Revision))
                continue;
            try
            {
                if (m == null || m.IsFull)
                {
                    if (File.Exists(MaskFile(l.Id)))
                        File.Delete(MaskFile(l.Id));
                }
                else
                {
                    Directory.CreateDirectory(maskDir);
                    File.WriteAllBytes(MaskFile(l.Id), m.ToBytes());
                }
                writtenMasks[l.Id] = (m, m?.Revision ?? 0);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, $"Skin Studio: could not save the mask of {l.Name}");
            }
        }
    }

    /// <summary>At start: the mask files of layers that no longer exist go away.</summary>
    private void RemoveOrphanMasks()
    {
        try
        {
            if (!Directory.Exists(maskDir))
                return;
            var ids = Layers.Select(l => l.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(maskDir, "*.mask"))
                if (!ids.Contains(Path.GetFileNameWithoutExtension(file)))
                    File.Delete(file);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Skin Studio: could not tidy the masks folder");
        }
    }

    private void LoadMask(Layer layer)
    {
        try
        {
            var file = MaskFile(layer.Id);
            if (layer.Mask != null || !File.Exists(file))
                return;
            layer.Mask = LayerMask.FromBytes(File.ReadAllBytes(file));
            writtenMasks[layer.Id] = (layer.Mask, layer.Mask.Revision);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Skin Studio: could not read the mask of {layer.Name}");
        }
    }

    // ------------------------------------------------------------------ reading the body

    public void Rescan()
    {
        if (Scanning)
            return;
        Scanning = true;
        ScanError = null;
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            if (!plugin.Penumbra.Available)
                throw new InvalidOperationException(Text.T("Penumbra is not loaded.", "Penumbra no está cargado."));
            if (Plugin.ObjectTable.LocalPlayer == null)
                throw new InvalidOperationException(Text.T("Your character is not loaded.", "Tu personaje no está cargado."));
            var collection = plugin.Penumbra.PlayerCollection() ?? (Guid.Empty, "?");
            return (Files: new GameFiles(plugin.Penumbra.PlayerResources(), p => Plugin.Framework.RunOnFrameworkThread(() => plugin.Penumbra.ResolvePlayer(p)).Result),
                    Collection: collection);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted)
                throw t.Exception!.InnerException!;
            var notes = new List<string>();
            var details = new List<string>();
            var groups = BodyLoader.Load(t.Result.Files, notes, details);
            details.AddRange(groups.Select(g => $"Skin {g.Key}: {string.Join(", ", g.Parts.Select(p => $"{p.Slot} {p.ModelGamePath}"))}"));
            return new BodyScan { Groups = groups, Notes = notes, Details = details, Collection = t.Result.Collection.Item1, CollectionName = t.Result.Collection.Item2 };
        }, TaskScheduler.Default).ContinueWith(t =>
        {
            Plugin.Framework.RunOnFrameworkThread(() =>
            {
                Scanning = false;
                if (t.IsFaulted)
                {
                    ScanError = t.Exception?.InnerException?.Message ?? "?";
                    Plugin.Log.Warning(t.Exception!, "Skin Studio: could not read the body");
                    return;
                }
                var old = Scan;
                Scan = t.Result;
                originalDisplay.Clear();
                bakedDisplay = new(StringComparer.OrdinalIgnoreCase);
                baked = new(StringComparer.OrdinalIgnoreCase);
                Revision++;
                if (Scan.Groups.Count == 0)
                    ScanError = Text.T("No skin was found on your character.", "No se encontró piel en tu personaje.");
                // Layers placed on a skin that changed key (other textures) go to the new skin with the same body
                // parts (the hands layer stays on the hands), else to the first skin.
                var moved = false;
                foreach (var l in Layers.Where(l => l.Mode == PlacementMode.Uv && Scan.Groups.All(g => g.Key != l.GroupKey)))
                {
                    if (Scan.Groups.Count == 0)
                        break;
                    var oldGroup = old?.Groups.FirstOrDefault(g => g.Key == l.GroupKey);
                    var target = oldGroup == null ? null
                        : Scan.Groups.OrderByDescending(g => g.Slots.Intersect(oldGroup.Slots).Count()).FirstOrDefault(g => g.Slots.Intersect(oldGroup.Slots).Any());
                    l.GroupKey = (target ?? Scan.Groups[0]).Key;
                    moved = true;
                }
                if (moved)
                    plugin.SaveConfig();
                if (old != null && previewCollection != null && previewCollection != Scan.Collection)
                    StopPreview();
                MarkDirty();
            });
        }, TaskScheduler.Default);
    }

    public SkinGroup? Group(string key) => Scan?.Groups.FirstOrDefault(g => g.Key == key);

    // ------------------------------------------------------------------ pictures

    /// <summary>Largest side of a layer's picture: bigger ones are halved on load (a 8K picture is 256 MB in memory).</summary>
    public const int MaxPictureSide = 4096;

    /// <summary>Decoded pictures by file, shared by layers using the same file and by undo steps.</summary>
    private readonly Dictionary<string, RgbaImage> pictureCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Opens a layer's picture. True when it was opened. A picture changed again while this one was loading is left to
    /// its own load.
    /// </summary>
    public async Task<bool> LoadImage(Layer layer, bool notify = true)
    {
        var path = layer.ImagePath;
        try
        {
            RgbaImage? img;
            lock (pictureCache)
                pictureCache.TryGetValue(path, out img);
            if (img == null)
            {
                img = await ImageLoader.Load(path);
                while (img.Width > MaxPictureSide || img.Height > MaxPictureSide)
                {
                    var (px, w, h) = TexWriter.Downsample(img.Pixels, img.Width, img.Height);
                    img = new RgbaImage { Width = w, Height = h, Pixels = px };
                }
                lock (pictureCache)
                    pictureCache[path] = img;
            }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (disposed || !string.Equals(layer.ImagePath, path, StringComparison.OrdinalIgnoreCase))
                    return;
                layer.Image = img;
                layer.ImageError = null;
                LoadMask(layer);
                MarkDirty();
            });
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Skin Studio: could not open {path}");
            var message = ex is FileNotFoundException or DirectoryNotFoundException
                ? Text.T("The file is no longer there.", "El archivo ya no está ahí.")
                : ex.Message;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                if (string.Equals(layer.ImagePath, path, StringComparison.OrdinalIgnoreCase))
                    layer.ImageError = message;
            });
            if (notify && !disposed)
                Plugin.Notify(Text.TF("Could not open {0}: {1}", "No se pudo abrir {0}: {1}", Path.GetFileName(path), message), true);
            return false;
        }
    }

    /// <summary>After undo or redo: layers whose picture is not there yet get it (from the cache, at once).</summary>
    public void EnsureImages()
    {
        foreach (var l in Layers.Where(l => l.Image == null && l.ImageError == null && l.ImagePath.Length > 0))
            _ = LoadImage(l, false);
    }

    /// <summary>Forgets cached pictures no layer uses (undo steps that need one read it again).</summary>
    public void TrimPictureCache()
    {
        var used = Layers.Select(l => l.ImagePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (pictureCache)
            foreach (var key in pictureCache.Keys.Where(k => !used.Contains(k)).ToList())
                pictureCache.Remove(key);
    }

    /// <summary>Opens a picture again from disk (after it was edited in another program, or found again).</summary>
    public Task<bool> ReloadImage(Layer layer)
    {
        lock (pictureCache)
            pictureCache.Remove(layer.ImagePath);
        layer.ImageError = null;
        return LoadImage(layer);
    }

    // ------------------------------------------------------------------ painting

    private void Tick(IFramework _)
    {
        if (!dirty || DateTime.UtcNow - dirtyAt < Debounce || Scan == null || Scanning)
            return;
        dirty = false;
        bakeCts?.Cancel();
        var cts = bakeCts = new CancellationTokenSource();
        var scan = Scan;
        var layers = Layers.Select(l => l.Snapshot()).ToList();
        var options = new BakeOptions { GameNormalGreenDown = plugin.Configuration.GameNormalGreenDown };
        var preview = plugin.Configuration.LivePreview;
        var divisor = Math.Clamp(plugin.Configuration.PreviewDivisor, 1, 4);
        var previous = bakeTask ?? Task.CompletedTask;
        bakeTask = previous.ContinueWith(_ => BakeAll(scan, layers, options, preview, divisor, cts.Token), TaskScheduler.Default).Unwrap();
    }

    private async Task BakeAll(BodyScan scan, List<Layer> layers, BakeOptions options, bool preview, int divisor, CancellationToken ct)
    {
        try
        {
            if (ct.IsCancellationRequested)
                return;
            var jobs = TextureJob.Plan(scan.Groups, layers);
            var result = new Dictionary<string, RgbaImage>(StringComparer.OrdinalIgnoreCase);
            var display = new Dictionary<string, RgbaImage>(StringComparer.OrdinalIgnoreCase);
            var reached = new HashSet<Guid>();
            foreach (var job in jobs)
            {
                result[job.Texture.GamePath] = job.Bake(options, ct, reached);
                display[job.Texture.GamePath] = ForDisplay(result[job.Texture.GamePath]);
            }
            ct.ThrowIfCancellationRequested();

            Dictionary<string, string>? files = null;
            if (preview && result.Count > 0)
            {
                Directory.CreateDirectory(previewDir);
                var counter = Interlocked.Increment(ref previewCounter);
                files = new Dictionary<string, string>();
                foreach (var (game, img) in result)
                {
                    var small = img;
                    for (var d = divisor; d > 1 && small.Width > 256; d /= 2)
                    {
                        var (px, w, h) = TexWriter.Downsample(small.Pixels, small.Width, small.Height);
                        small = new RgbaImage { Width = w, Height = h, Pixels = px };
                    }
                    // A new file name each time, so the game loads it again instead of keeping the old one.
                    var file = Path.Combine(previewDir, $"{Path.GetFileNameWithoutExtension(game)}_{counter}.tex");
                    TexWriter.Write(file, small);
                    files[game] = file;
                }
            }
            ct.ThrowIfCancellationRequested();
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                // Unloaded or superseded while writing the files: a preview put back now would stay behind.
                if (disposed || ct.IsCancellationRequested)
                    return;
                baked = result;
                bakedDisplay = display;
                offSkin = jobs.SelectMany(j => j.Layers).Select(l => l.Id).Where(id => !reached.Contains(id)).ToHashSet();
                Revision++;
                BakeError = null;
                if (!plugin.Configuration.LivePreview)
                    return;
                if (files == null || files.Count == 0)
                    StopPreview();
                else
                    ApplyPreview(scan.Collection, files);
            });
            CleanPreviewFiles(files);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Skin Studio: painting failed");
            if (!disposed)
                await Plugin.Framework.RunOnFrameworkThread(() => BakeError = ex.Message);
        }
    }

    /// <summary>What the canvas shows for a texture: the painted copy, or the texture as it is.</summary>
    public RgbaImage Display(SkinTexture tex)
    {
        if (bakedDisplay.TryGetValue(tex.GamePath, out var img))
            return img;
        if (!originalDisplay.TryGetValue(tex.GamePath, out img) || img.Pixels.Length == 0)
            originalDisplay[tex.GamePath] = img = ForDisplay(tex.Image);
        return img;
    }

    /// <summary>Halved until it fits <see cref="DisplaySize"/>, and opaque (the alpha of skin textures is data).</summary>
    public static RgbaImage ForDisplay(RgbaImage src)
    {
        var px = src.Pixels;
        int w = src.Width, h = src.Height;
        while (w > DisplaySize || h > DisplaySize)
            (px, w, h) = TexWriter.Downsample(px, w, h);
        if (ReferenceEquals(px, src.Pixels))
            px = (byte[])px.Clone();
        for (var i = 3; i < px.Length; i += 4)
            px[i] = 255;
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    // ------------------------------------------------------------------ live preview

    private void ApplyPreview(Guid collection, Dictionary<string, string> files)
    {
        if (collection == Guid.Empty)
        {
            PreviewError = Text.T("No Penumbra collection for your character: read your body again.",
                                  "Tu personaje no tiene colección de Penumbra: vuelve a leer tu cuerpo.");
            return;
        }
        try
        {
            if (previewCollection is { } old && old != collection)
                plugin.Penumbra.RemoveTemporaryMod(old);
            plugin.Penumbra.RemoveTemporaryMod(collection);
            var ec = plugin.Penumbra.AddTemporaryMod(collection, files);
            if (ec != 0)
            {
                PreviewError = Text.TF("Penumbra refused the preview (error {0}).", "Penumbra rechazó la vista previa (error {0}).", ec);
                previewCollection = null;
                return;
            }
            previewCollection = collection;
            PreviewError = null;
            plugin.Penumbra.RedrawPlayer();
        }
        catch (Exception ex)
        {
            PreviewError = ex.Message;
            Plugin.Log.Warning(ex, "Skin Studio: preview failed");
        }
    }

    /// <summary>Takes the preview off your character.</summary>
    public void StopPreview()
    {
        if (previewCollection is not { } c)
            return;
        previewCollection = null;
        try
        {
            plugin.Penumbra.RemoveTemporaryMod(c);
            plugin.Penumbra.RedrawPlayer();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Skin Studio: could not remove the preview");
        }
    }

    /// <summary>Deletes preview files other than the ones in use.</summary>
    private void CleanPreviewFiles(Dictionary<string, string>? keep)
    {
        try
        {
            if (!Directory.Exists(previewDir))
                return;
            var inUse = new HashSet<string>(keep?.Values ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(previewDir))
                if (!inUse.Contains(f))
                    try { File.Delete(f); } catch { /* still open in the game: next time */ }
        }
        catch
        {
            // not important
        }
    }

    /// <summary>Paints every texture at full size for saving (waits for nothing else).</summary>
    public Task<List<(TextureJob Job, RgbaImage Image)>> BakeForSave()
    {
        var scan = Scan ?? throw new InvalidOperationException(Text.T("Read your body first.", "Primero lee tu cuerpo."));
        var layers = Layers.Select(l => l.Snapshot()).ToList();
        var options = new BakeOptions { GameNormalGreenDown = plugin.Configuration.GameNormalGreenDown };
        return Task.Run(() => TextureJob.Plan(scan.Groups, layers).Select(j => (j, j.Bake(options, CancellationToken.None))).ToList());
    }
}
