using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// The project being edited, and the services around it. A thin coordinator: each job lives in its own class.
/// <list type="bullet">
/// <item><see cref="Editor"/>: the layers, the selection, every edit and undo/redo.</item>
/// <item><see cref="Pictures"/>, <see cref="Masks"/> and <see cref="Paintings"/>: the files behind the layers.</item>
/// <item><see cref="Painter"/>: the painted textures, kept up to date in the background.</item>
/// <item><see cref="Preview"/>: the painted textures shown on your character.</item>
/// <item><see cref="Scan"/>: the body read from your character (<see cref="BodyReader"/>).</item>
/// </list>
/// </summary>
internal sealed class Workspace : IProjectHost, IDisposable
{
    private readonly Plugin plugin;
    private volatile bool disposed;

    public ProjectEditor Editor { get; }
    public PictureStore Pictures { get; }
    public MaskStore Masks { get; }
    public PaintStore Paintings { get; }
    public Painter Painter { get; }
    public LivePreview Preview { get; }
    public WetLibrary Wet { get; }
    /// <summary>The picture brushes the user imported.</summary>
    public BrushLibrary Brushes { get; }

    public BodyScan? Scan { get; private set; }
    public bool Scanning { get; private set; }
    public string? ScanError { get; private set; }
    /// <summary>
    /// Why the reading may be out of date (a mod of your collection or your character's appearance changed since), or
    /// null. Cleared by reading again.
    /// </summary>
    public string? OutOfDate { get; private set; }
    /// <summary>When the last reading finished and how long it took (for the diagnostic report).</summary>
    public DateTime LastScanAt { get; private set; }
    public TimeSpan LastScanTime { get; private set; }

    public Workspace(Plugin plugin)
    {
        this.plugin = plugin;
        var folder = Plugin.PluginInterface.ConfigDirectory.FullName;
        Preview = new LivePreview(plugin.Penumbra, Path.Combine(folder, "preview"));
        Masks = new MaskStore(Path.Combine(folder, "masks"));
        Paintings = new PaintStore(Path.Combine(folder, "paint"));
        Wet = new WetLibrary(Path.Combine(folder, "wet"));
        Brushes = new BrushLibrary(Path.Combine(folder, "brushes"));
        Painter = new Painter(plugin.Configuration, Preview, () => disposed);
        Pictures = new PictureStore(l =>
        {
            Masks.Load(l);
            Painter.MarkDirty();
        }, () => disposed);
        Editor = new ProjectEditor(plugin.Configuration.Layers, this);

        Plugin.Framework.Update += Tick;
        plugin.Penumbra.ModSettingsChanged += OnModSettingsChanged;
        plugin.Penumbra.Restarted += OnPenumbraRestarted;
        plugin.Glamourer.AppearanceChanged += OnAppearanceChanged;
        Masks.RemoveOrphans(Layers);
        Paintings.RemoveOrphans(Layers);
        _ = Pictures.LoadAll(Layers.ToList());
    }

    public void Dispose()
    {
        disposed = true;
        Plugin.Framework.Update -= Tick;
        plugin.Penumbra.ModSettingsChanged -= OnModSettingsChanged;
        plugin.Penumbra.Restarted -= OnPenumbraRestarted;
        plugin.Glamourer.AppearanceChanged -= OnAppearanceChanged;
        Painter.Cancel();
        Wet.Dispose();
        Brushes.Dispose();
        Preview.Stop();
    }

    public IReadOnlyList<Layer> Layers => Editor.Layers;

    private void Tick(IFramework _)
    {
        Editor.Tick();
        if (Scanning)
            return;
        // Layers made on the face's other layout (an older project, an undo, the setting changed) move to this one.
        if (Scan is { } scan && FaceSides.Convert(plugin.Configuration.Layers, scan.Skins, scan.MainFaceKey, scan.FaceSplit?.SharedKey))
            Save();
        Painter.Tick(Scan, Layers);
    }

    // ------------------------------------------------------------------ IProjectHost

    public void Repaint() => Painter.MarkDirty();

    /// <summary>Layers changed and should be saved (cheap enough to do on every edit that ends).</summary>
    public void Save()
    {
        plugin.SaveConfig();
        Masks.Save(Layers);
        Paintings.Save(Layers);
        Pictures.Trim(Layers);
        Painter.MarkDirty();
    }

    public void Reloaded() => Pictures.Ensure(Layers);

    // ------------------------------------------------------------------ keeping the reading up to date

    /// <summary>A mod changed in the collection the body was read from (not the mod Body Studio is saving).</summary>
    private void OnModSettingsChanged(Guid collection, string mod)
    {
        if (disposed || Scan == null || Scanning || collection != Scan.Collection || plugin.Exporter.Saving ||
            string.Equals(mod, plugin.Configuration.LastSavedFolder, StringComparison.OrdinalIgnoreCase))
            return;
        DiagLog.Info($"Body Studio: mod '{mod}' changed in the collection the body was read from");
        OutOfDate = Text.TF("The mod “{0}” changed in your collection after your body was read.",
                            "El mod “{0}” cambió en tu colección después de leer tu cuerpo.", mod);
    }

    /// <summary>Glamourer changed your character's race, body, face or colours after the body was read.</summary>
    private void OnAppearanceChanged(nint actor)
    {
        if (disposed || Scan == null || Scanning || Plugin.ObjectTable.LocalPlayer is not { } me || me.Address != actor)
            return;
        DiagLog.Info("Body Studio: Glamourer changed the character's appearance");
        OutOfDate = Text.T("Your character's appearance changed (Glamourer) after your body was read.",
                           "El aspecto de tu personaje cambió (Glamourer) después de leer tu cuerpo.");
    }

    /// <summary>Penumbra reloaded: its temporary mods are gone (the preview is put back) and the reading may be old.</summary>
    private void OnPenumbraRestarted(bool loaded)
    {
        if (disposed)
            return;
        DiagLog.Info($"Body Studio: Penumbra {(loaded ? "loaded again" : "unloaded")}");
        Preview.Forget();
        if (!loaded)
            return;
        Painter.MarkDirty();
        if (Scan != null)
            OutOfDate = Text.T("Penumbra was reloaded after your body was read.", "Penumbra se recargó después de leer tu cuerpo.");
    }

    // ------------------------------------------------------------------ reading the body

    public void Rescan()
    {
        if (Scanning)
            return;
        Scanning = true;
        ScanError = null;
        OutOfDate = null;
        var started = DateTime.UtcNow;
        DiagLog.Info("Body Studio: reading the body");
        BodyReader.Read(plugin.Penumbra, Preview, Scan, plugin.Configuration.FaceWithCustomizePlus, plugin.Configuration.SplitFaceSides).ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() =>
        {
            Scanning = false;
            if (disposed)
                return;
            if (t.IsFaulted)
            {
                ScanError = t.Exception?.InnerException?.Message ?? "?";
                DiagLog.Warning(t.Exception!, "Body Studio: could not read the body");
                Painter.MarkDirty(); // puts the preview back
                return;
            }
            var old = Scan;
            Scan = t.Result;
            LastScanAt = DateTime.UtcNow;
            LastScanTime = LastScanAt - started;
            DiagLog.Info($"Body Studio: body read in {LastScanTime.TotalMilliseconds:F0} ms: {Scan.Groups.Count} skin(s), {Scan.Notes.Count} note(s), collection {Scan.CollectionName}");
            Painter.Reset();
            if (Scan.Groups.Count == 0)
                ScanError = Text.T("No skin was found on your character.", "No se encontró piel en tu personaje.");
            if (SkinRemap.Apply(old?.Skins, Scan.Skins, Layers, Scan.MainFaceKey, Scan.FaceSplit?.SharedKey))
                plugin.SaveConfig();
            if (old != null && Preview.Collection is { } c && c != Scan.Collection)
                Preview.Stop();
        }), TaskScheduler.Default);
    }

    public SkinGroup? Group(string key) => Scan?.Skins.FirstOrDefault(g => g.Key == key);

    /// <summary>Paints every texture at full size for saving.</summary>
    public Task<List<(TextureJob Job, DalamudPlugins.Shared.Textures.RgbaImage Image)>> PaintForSave() =>
        Painter.PaintForSave(Scan ?? throw new InvalidOperationException(Text.T("Read your body first.", "Primero lee tu cuerpo.")), Layers);

    /// <summary>The skin materials changed by material layers (wet or oily skin), for saving.</summary>
    public Dictionary<string, byte[]> MaterialsForSave() =>
        Painter.MaterialsForSave(Scan ?? throw new InvalidOperationException(Text.T("Read your body first.", "Primero lee tu cuerpo.")), Layers);
}
