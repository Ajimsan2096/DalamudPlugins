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

    public BodyScan? Scan { get; private set; }
    public bool Scanning { get; private set; }
    public string? ScanError { get; private set; }

    public Workspace(Plugin plugin)
    {
        this.plugin = plugin;
        var folder = Plugin.PluginInterface.ConfigDirectory.FullName;
        Preview = new LivePreview(plugin.Penumbra, Path.Combine(folder, "preview"));
        Masks = new MaskStore(Path.Combine(folder, "masks"));
        Paintings = new PaintStore(Path.Combine(folder, "paint"));
        Wet = new WetLibrary(Path.Combine(folder, "wet"));
        Painter = new Painter(plugin.Configuration, Preview, () => disposed);
        Pictures = new PictureStore(l =>
        {
            Masks.Load(l);
            Painter.MarkDirty();
        }, () => disposed);
        Editor = new ProjectEditor(plugin.Configuration.Layers, this);

        Plugin.Framework.Update += Tick;
        Masks.RemoveOrphans(Layers);
        Paintings.RemoveOrphans(Layers);
        _ = Pictures.LoadAll(Layers.ToList());
    }

    public void Dispose()
    {
        disposed = true;
        Plugin.Framework.Update -= Tick;
        Painter.Cancel();
        Wet.Dispose();
        Preview.Stop();
    }

    public IReadOnlyList<Layer> Layers => Editor.Layers;

    private void Tick(IFramework _)
    {
        Editor.Tick();
        if (!Scanning)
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

    // ------------------------------------------------------------------ reading the body

    public void Rescan()
    {
        if (Scanning)
            return;
        Scanning = true;
        ScanError = null;
        BodyReader.Read(plugin.Penumbra, Preview, Scan, plugin.Configuration.FaceWithCustomizePlus).ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() =>
        {
            Scanning = false;
            if (disposed)
                return;
            if (t.IsFaulted)
            {
                ScanError = t.Exception?.InnerException?.Message ?? "?";
                Plugin.Log.Warning(t.Exception!, "Skin Studio: could not read the body");
                Painter.MarkDirty(); // puts the preview back
                return;
            }
            var old = Scan;
            Scan = t.Result;
            Painter.Reset();
            if (Scan.Groups.Count == 0)
                ScanError = Text.T("No skin was found on your character.", "No se encontró piel en tu personaje.");
            if (SkinRemap.Apply(old?.Groups, Scan.Groups, Layers))
                plugin.SaveConfig();
            if (old != null && Preview.Collection is { } c && c != Scan.Collection)
                Preview.Stop();
        }), TaskScheduler.Default);
    }

    public SkinGroup? Group(string key) => Scan?.Groups.FirstOrDefault(g => g.Key == key);

    /// <summary>Paints every texture at full size for saving.</summary>
    public Task<List<(TextureJob Job, DalamudPlugins.Shared.Textures.RgbaImage Image)>> PaintForSave() =>
        Painter.PaintForSave(Scan ?? throw new InvalidOperationException(Text.T("Read your body first.", "Primero lee tu cuerpo.")), Layers);

    /// <summary>The skin materials changed by material layers (wet or oily skin), for saving.</summary>
    public Dictionary<string, byte[]> MaterialsForSave() =>
        Painter.MaterialsForSave(Scan ?? throw new InvalidOperationException(Text.T("Read your body first.", "Primero lee tu cuerpo.")), Layers);
}
