using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>
/// Pictures of your character wearing each Glamourer design, for the wardrobe view. A capture applies the design
/// (with its mods), waits for the character to redraw, takes the game image before Dalamud's windows are drawn, crops
/// it around the character (head and feet projected to the screen) and saves a 300×400 PNG in
/// pluginConfigs/ModCurator/thumbnails. After a batch your previous look is put back.
/// </summary>
public sealed class Thumbnails : IDisposable
{
    public const int Width = 300;
    public const int Height = 400;

    /// <summary>WIC GUID_ContainerFormatPng.</summary>
    private static readonly Guid PngFormat = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

    private enum Stage
    {
        Idle,
        Apply,
        Collection,
        Wear,
        Wait,
        Shoot,
        Saving,
    }

    private sealed class Entry
    {
        public bool Exists;
        /// <summary>The picture is one the user chose from their computer, not a capture.</summary>
        public bool Custom;
        public DateTime Written;
        public Task<IDalamudTextureWrap>? Load;
        /// <summary>When the picture was last drawn (<see cref="Get"/>); <see cref="Has"/> alone doesn't keep it in memory.</summary>
        public DateTime LastDrawn;
        /// <summary>When the design file was last changed, read at most every few seconds.</summary>
        public DateTime DesignWritten;
        public DateTime DesignChecked;
    }

    private readonly Plugin plugin;
    private readonly string dir;
    private readonly Dictionary<Guid, Entry> cache = new();
    private readonly List<(IDalamudTextureWrap Wrap, DateTime When)> toDispose = new();

    // The main viewport, for the crop and the capture.
    private Vector2 viewportPos;
    private Vector2 viewportSize;
    private uint viewportId;

    private Stage stage = Stage.Idle;
    private readonly Queue<Guid> queue = new();
    private Guid currentId;
    private DateTime stageSince;
    private Task? saving;
    private bool applyEach;
    private bool restoreAfter;
    /// <summary>A linked collection was shown during this run: your character is redrawn without it at the end.</summary>
    private bool usedCollection;
    private bool collectionChanged;
    private int total;
    private int taken;
    private DateTime lastEvict;

    /// <summary>A batch finished: pictures taken and the first error, if any.</summary>
    public event Action<int, string?>? Finished;

    public Thumbnails(Plugin plugin)
    {
        this.plugin = plugin;
        dir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "thumbnails");
    }

    public void Dispose()
    {
        // Unloaded in the middle of a batch: put your look back, as the end of the batch would have.
        if (Busy && restoreAfter)
        {
            try
            {
                plugin.Wardrobe.EndTry();
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Could not put the look back while unloading");
            }
        }
        foreach (var e in cache.Values)
            DisposeLoad(e, true);
        cache.Clear();
        foreach (var (w, _) in toDispose)
            w.Dispose();
        toDispose.Clear();
    }

    public string PathOf(Guid id) => Path.Combine(dir, $"{id}.png");

    /// <summary>A picture chosen by the user (any image format the game can load), shown instead of the capture.</summary>
    public string CustomPathOf(Guid id) => Path.Combine(dir, $"{id}.custom");

    /// <summary>Image files a custom picture can be made from.</summary>
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff" };

    public bool Busy => stage != Stage.Idle;
    public (int Done, int Total) Progress => (Math.Max(0, total - queue.Count - (stage is Stage.Idle or Stage.Apply ? 0 : 1)), total);
    public Guid? Capturing => Busy ? currentId : null;
    public string? LastError { get; private set; }

    // ------------------------------------------------------------------ pictures

    private Entry EntryOf(Guid id)
    {
        if (!cache.TryGetValue(id, out var e))
        {
            var custom = new FileInfo(CustomPathOf(id));
            var info = custom.Exists ? custom : new FileInfo(PathOf(id));
            e = new Entry { Exists = info.Exists, Custom = custom.Exists, Written = info.Exists ? info.LastWriteTimeUtc : default };
            cache[id] = e;
        }
        return e;
    }

    public bool Has(Guid id) => EntryOf(id).Exists;

    /// <summary>True when the design shows a picture the user chose.</summary>
    public bool IsCustom(Guid id) => EntryOf(id).Custom;

    /// <summary>Uses an image from the user's computer as the design's picture. Returns an error, or null.</summary>
    public string? SetCustom(Guid id, string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
                return T("The file doesn't exist.", "El archivo no existe.");
            if (!ImageExtensions.Contains(info.Extension.ToLowerInvariant()))
                return T("That is not an image the game can show (PNG, JPG, BMP, GIF, WEBP or TIFF).", "No es una imagen que el juego pueda mostrar (PNG, JPG, BMP, GIF, WEBP o TIFF).");
            if (info.Length > 25L << 20)
                return T("The image is too big (more than 25 MB).", "La imagen es demasiado grande (más de 25 MB).");
            Directory.CreateDirectory(dir);
            File.Copy(file, CustomPathOf(id), true);
            Invalidate(id);
            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not use a custom picture");
            return TF("Could not use the image: {0}", "No se pudo usar la imagen: {0}", ex.Message);
        }
    }

    /// <summary>Stops using the user's picture (the captured one, if any, shows again).</summary>
    public void RemoveCustom(Guid id)
    {
        try
        {
            File.Delete(CustomPathOf(id));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not delete a custom picture");
        }
        Invalidate(id);
    }

    /// <summary>The picture of a design, or null while it loads (or when there is none). Loads only what is drawn.</summary>
    public IDalamudTextureWrap? Get(Guid id)
    {
        var e = EntryOf(id);
        if (!e.Exists)
            return null;
        e.LastDrawn = DateTime.UtcNow;
        e.Load ??= LoadAsync(e.Custom ? CustomPathOf(id) : PathOf(id));
        return e.Load.IsCompletedSuccessfully ? e.Load.Result : null;
    }

    /// <summary>True when the picture file exists but could not be read (corrupt or not an image).</summary>
    public bool Broken(Guid id) => cache.TryGetValue(id, out var e) && e.Load is { IsFaulted: true } or { IsCanceled: true };

    /// <summary>True when the design file changed after its picture was taken.</summary>
    public bool Outdated(Guid id)
    {
        var e = EntryOf(id);
        if (!e.Exists || e.Custom)
            return false;
        if ((DateTime.UtcNow - e.DesignChecked).TotalSeconds > 5)
        {
            e.DesignChecked = DateTime.UtcNow;
            try
            {
                var design = new FileInfo(plugin.Wardrobe.DesignFile(id));
                e.DesignWritten = design.Exists ? design.LastWriteTimeUtc : default;
            }
            catch (Exception)
            {
                e.DesignWritten = default;
            }
        }
        return e.DesignWritten > e.Written.AddSeconds(5);
    }

    private static Task<IDalamudTextureWrap> LoadAsync(string path) => Task.Run(async () =>
    {
        var bytes = await File.ReadAllBytesAsync(path);
        return await Plugin.TextureProvider.CreateFromImageAsync(bytes, "ModCurator thumbnail");
    });

    /// <summary>Forgets the loaded picture (it is read again next time it is drawn).</summary>
    public void Invalidate(Guid id)
    {
        if (cache.Remove(id, out var e))
            DisposeLoad(e, false);
    }

    private void DisposeLoad(Entry e, bool now)
    {
        if (e.Load is not { IsCompletedSuccessfully: true } t)
            return;
        // A picture may still be in this frame's draw list: release it a little later.
        if (now)
            t.Result.Dispose();
        else
            toDispose.Add((t.Result, DateTime.UtcNow));
    }

    /// <summary>A restored design gets a new id: its picture moves with it.</summary>
    public void Rename(Guid from, Guid to)
    {
        try
        {
            if (File.Exists(PathOf(from)))
                File.Move(PathOf(from), PathOf(to), true);
            if (File.Exists(CustomPathOf(from)))
                File.Move(CustomPathOf(from), CustomPathOf(to), true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not rename a thumbnail");
        }
        Invalidate(from);
        Invalidate(to);
    }

    public void DeletePicture(Guid id)
    {
        try
        {
            File.Delete(PathOf(id));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not delete a thumbnail");
        }
        Invalidate(id);
    }

    public int Count()
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.GetFiles(dir).Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".custom", StringComparison.OrdinalIgnoreCase))
                    .Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    // ------------------------------------------------------------------ capture

    /// <summary>
    /// Takes the pictures of these designs, one by one: applies each, waits, captures. Your look is put back at the
    /// end. False when a batch is already running or there is nothing to do.
    /// </summary>
    public bool Start(IEnumerable<Guid> ids)
    {
        if (Busy)
            return false;
        queue.Clear();
        // Designs of the same linked collection one after another, so each collection is set only once.
        foreach (var id in ids.Distinct().OrderBy(id => Design(id) is { } d ? plugin.LinkedCollection(d)?.Id ?? Guid.Empty : Guid.Empty))
            queue.Enqueue(id);
        if (queue.Count == 0)
            return false;
        total = queue.Count;
        taken = 0;
        LastError = null;
        applyEach = true;
        usedCollection = false;
        plugin.Overlay.ResetErrors();
        // Trying a design on already saved the look from before; otherwise save it now.
        restoreAfter = !plugin.Wardrobe.HasSavedState && plugin.Wardrobe.SaveState();
        SetStage(Stage.Apply);
        return true;
    }

    /// <summary>Takes the picture of a design from what your character wears now (nothing is applied).</summary>
    public bool CaptureCurrent(Guid id)
    {
        if (Busy)
            return false;
        queue.Clear();
        total = 1;
        taken = 0;
        LastError = null;
        applyEach = false;
        restoreAfter = false;
        currentId = id;
        SetStage(Stage.Shoot);
        return true;
    }

    public void Stop()
    {
        if (!Busy)
            return;
        queue.Clear();
        if (stage != Stage.Saving)
            Finish();
    }

    private void SetStage(Stage s)
    {
        stage = s;
        stageSince = DateTime.UtcNow;
    }

    /// <summary>
    /// Called every frame from Dalamud's draw event, whether the window is open or not: the pictures, the capture and
    /// Glamourer's calls all happen in that one thread.
    /// </summary>
    public void Tick()
    {
        var vp = ImGui.GetMainViewport();
        viewportPos = vp.Pos;
        viewportSize = vp.Size;
        viewportId = vp.ID;
        var now = DateTime.UtcNow;
        for (var i = toDispose.Count - 1; i >= 0; i--)
        {
            if ((now - toDispose[i].When).TotalSeconds < 2)
                continue;
            toDispose[i].Wrap.Dispose();
            toDispose.RemoveAt(i);
        }
        // Pictures not drawn for a while leave memory (they are read again when shown).
        if (cache.Count > 0 && (now - lastEvict).TotalSeconds > 10)
        {
            lastEvict = now;
            // Only the texture goes: the entry (whether the file exists) stays, so counting pictures doesn't hit the disk.
            // Has() is asked every frame for every design shown, so it must not keep pictures that are not drawn alive.
            foreach (var e in cache.Values.Where(x => x.Load is { IsCompleted: true } && (now - x.LastDrawn).TotalSeconds > 60))
            {
                DisposeLoad(e, false);
                e.Load = null;
            }
        }

        switch (stage)
        {
            case Stage.Apply:
                if (queue.Count == 0)
                {
                    Finish();
                    break;
                }
                currentId = queue.Dequeue();
                // The collection of the design's folder (if linked) first; the design's own mods are left to Glamourer.
                if (Design(currentId) is { } design)
                {
                    var link = plugin.PictureCollection(design);
                    plugin.Overlay.Show(link?.Id, link?.Name ?? string.Empty, 0, link?.Linked ?? false);
                    plugin.Overlay.Yield(design.Mods.Select(m => m.Directory).Where(d => d.Length > 0));
                }
                else
                {
                    plugin.Overlay.Show(null, string.Empty, 0);
                }
                usedCollection |= plugin.Overlay.Target != null;
                collectionChanged = plugin.Overlay.Working;
                SetStage(collectionChanged ? Stage.Collection : Stage.Wear);
                break;
            case Stage.Collection:
                if (!plugin.Overlay.Step(4))
                    break;
                if (collectionChanged)
                    plugin.Penumbra.RedrawObject(0);
                SetStage(Stage.Wear);
                break;
            case Stage.Wear:
                if (plugin.Wardrobe.Apply(currentId) is { } error)
                {
                    Fail(error);
                    break;
                }
                SetStage(Stage.Wait);
                break;
            case Stage.Wait:
                // Gear, mods and textures need a moment after the redraw.
                if ((now - stageSince).TotalMilliseconds >= Math.Clamp(plugin.Configuration.ThumbnailDelay, 0.3f, 10f) * 1000)
                    SetStage(Stage.Shoot);
                break;
            case Stage.Shoot:
                if (Crop() is not var (uv0, uv1))
                {
                    // The camera is the same for every design: stop instead of failing them all.
                    LastError ??= T("Your character is not fully on screen (or too far away): turn the camera so it is seen whole and try again.",
                                    "Tu personaje no se ve entero en pantalla (o está demasiado lejos): gira la cámara para que se vea completo y vuelve a probar.");
                    Finish();
                    break;
                }
                saving = SaveAsync(currentId, uv0, uv1);
                SetStage(Stage.Saving);
                break;
            case Stage.Saving:
                if (saving is not { IsCompleted: true } task)
                    break;
                if (task.Exception is { } ex)
                {
                    Plugin.Log.Warning(ex, "Mod Curator could not save a thumbnail");
                    LastError ??= ex.InnerException?.Message ?? ex.Message;
                }
                else
                {
                    taken++;
                    plugin.PictureTakenWith(currentId, applyEach
                        ? plugin.Overlay.Linked
                        : Design(currentId) is { } d ? plugin.LinkedCollection(d)?.Id : null);
                }
                Invalidate(currentId);
                saving = null;
                if (applyEach && queue.Count > 0)
                    SetStage(Stage.Apply);
                else
                    Finish();
                break;
        }
    }

    private void Fail(string error)
    {
        LastError ??= error;
        SetStage(Stage.Apply);
    }

    private void Finish()
    {
        if (usedCollection || plugin.Overlay.Count > 0)
        {
            plugin.Overlay.Clear();
            plugin.Penumbra.RedrawObject(0);
            usedCollection = false;
        }
        if (taken > 0)
            plugin.SaveConfig();
        if (restoreAfter)
            plugin.Wardrobe.EndTry();
        else if (applyEach && plugin.Wardrobe.Trying is { } trying)
            plugin.Wardrobe.Apply(trying);
        restoreAfter = false;
        queue.Clear();
        stage = Stage.Idle;
        Finished?.Invoke(taken, LastError);
    }

    /// <summary>
    /// The part of the screen around your character, as fractions of the game image (3:4, head to feet with a margin).
    /// Null when it is not whole on screen.
    /// </summary>
    private (Vector2, Vector2)? Crop()
    {
        if (Plugin.ObjectTable[Wardrobe.TargetIndex] is not ICharacter c || viewportSize.X < 1 || viewportSize.Y < 1)
            return null;
        var height = ModelHeight(c) * Math.Clamp(plugin.Configuration.ThumbnailZoom, 0.5f, 2f);
        var feet = c.Position;
        if (!Plugin.GameGui.WorldToScreen(feet - new Vector3(0, 0.05f, 0), out var bottom)
            || !Plugin.GameGui.WorldToScreen(feet + new Vector3(0, height, 0), out var top))
            return null;
        var px = bottom.Y - top.Y;
        if (px < 60)
            return null;
        var boxH = px * 1.12f;
        var boxW = boxH * Width / Height;
        if (boxH > viewportSize.Y || boxW > viewportSize.X)
            return null;
        var min = new Vector2((top.X + bottom.X) / 2 - boxW / 2, top.Y - px * 0.08f) - viewportPos;
        // Keep the box inside the image (moving it, never squeezing it).
        min.X = Math.Clamp(min.X, 0, viewportSize.X - boxW);
        min.Y = Math.Clamp(min.Y, 0, viewportSize.Y - boxH);
        var max = min + new Vector2(boxW, boxH);
        return (min / viewportSize, max / viewportSize);
    }

    /// <summary>Rough height in metres of a character from its race, gender and height slider.</summary>
    private static float ModelHeight(ICharacter c)
    {
        var cz = c.Customize;
        if (cz.Length < 5)
            return 1.8f;
        var (race, male, slider, tribe) = (cz[0], cz[1] == 0, cz[3], cz[4]);
        var baseHeight = race switch
        {
            1 => tribe == 2 ? 1.95f : 1.75f, // Hyur: Midlander, Highlander
            2 => 2.0f,                       // Elezen
            3 => 0.95f,                      // Lalafell
            4 => 1.65f,                      // Miqo'te
            5 => 2.2f,                       // Roegadyn
            6 => male ? 2.05f : 1.65f,       // Au Ra
            7 => 2.1f,                       // Hrothgar
            8 => male ? 1.95f : 1.9f,        // Viera
            _ => 1.8f,
        };
        return baseHeight * (0.92f + 0.16f * Math.Clamp(slider, (byte)0, (byte)100) / 100f);
    }

    private async Task SaveAsync(Guid id, Vector2 uv0, Vector2 uv1)
    {
        var args = new ImGuiViewportTextureArgs { ViewportId = viewportId, TakeBeforeImGuiRender = true, KeepTransparency = false };
        using var shot = await Plugin.TextureProvider.CreateFromImGuiViewportAsync(args, "ModCurator capture");
        await SaveFromTexture(id, shot, uv0, uv1, true);
    }

    /// <summary>
    /// Saves part of a texture (uv0–uv1) as the picture of a design, scaled to 300×400. Opaque: no transparent
    /// background. The source texture is not disposed.
    /// </summary>
    public async Task SaveFromTexture(Guid id, IDalamudTextureWrap source, Vector2 uv0, Vector2 uv1, bool opaque)
    {
        using var small = await Plugin.TextureProvider.CreateFromExistingTextureAsync(
            source, new TextureModificationArgs { Uv0 = uv0, Uv1 = uv1, NewWidth = Width, NewHeight = Height, MakeOpaque = opaque }, true, "ModCurator thumbnail");
        Directory.CreateDirectory(dir);
        var path = PathOf(id);
        var tmp = path + ".tmp";
        await Plugin.TextureReadback.SaveToFileAsync(small, PngFormat, tmp, null, true);
        File.Move(tmp, path, true);
    }

    /// <summary>Called from the framework thread when a picture was saved elsewhere (the studio).</summary>
    public void PictureSaved(Guid id) => Invalidate(id);

    /// <summary>A design of the last analysis, by id.</summary>
    private DesignEntry? Design(Guid id) => plugin.Scanner.Latest?.Snapshot.Glamourer?.Designs.FirstOrDefault(d => d.Id == id);
}
