using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class Workspace : IProjectHost, IDisposable
{
    private readonly Plugin plugin;
    private volatile bool disposed;

    public ProjectEditor Editor { get; }
    public PictureStore Pictures { get; }
    public MaskStore Masks { get; }
    public PaintStore Paintings { get; }
    public Painter Painter { get; }
    public StrokeQueue Strokes { get; } = new();
    public LivePreview Preview { get; }
    public WetLibrary Wet { get; }
    public BrushLibrary Brushes { get; }
    public UnsavedStore Unsaved { get; }
    public OtherBody OtherBody { get; }

    public FontStore Fonts { get; }
    public TextPainter Texts { get; }

    private readonly LayerSaver saver;
    private readonly Task? opening;
    private readonly ModsAside aside;
    private Task reading = Task.CompletedTask;
    private bool projectChanged;
    private HashSet<Guid> lost = new();

    public event Action? Settling;

    public BodyScan? Scan { get; private set; }
    public bool Scanning { get; private set; }
    public string? ScanError { get; private set; }
    public string? OutOfDate { get; private set; }
    public DateTime LastScanAt { get; private set; }
    public TimeSpan LastScanTime { get; private set; }

    public Workspace(Plugin plugin)
    {
        this.plugin = plugin;
        var folder = Plugin.PluginInterface.ConfigDirectory.FullName;
        aside = new ModsAside(plugin.Penumbra);
        Unsaved = new UnsavedStore(Path.Combine(folder, "unsaved"));
        OtherBody = new OtherBody(this, new BodyStore(Path.Combine(folder, "bodies")), () => plugin.Configuration.LayersBody);
        Preview = new LivePreview(plugin.Penumbra, Path.Combine(folder, "preview"));
        Masks = new MaskStore(Path.Combine(folder, "masks"));
        Paintings = new PaintStore(Path.Combine(folder, "paint"));
        saver = new LayerSaver(Masks, Paintings, Strokes);
        Wet = new WetLibrary(Path.Combine(folder, "wet"));
        Brushes = new BrushLibrary(Path.Combine(folder, "brushes"));
        Fonts = new FontStore(Path.Combine(folder, "fonts"), new OnlineFonts(Path.Combine(folder, "fonts", "online")) { Allowed = () => plugin.Configuration.DownloadFonts });
        Texts = new TextPainter(Fonts, Path.Combine(folder, "texts"), TextDrawn);
        Painter = new Painter(plugin.Configuration, Preview, () => disposed);
        Pictures = new PictureStore(l =>
        {
            // The picture of a text is also read again when undoing, and what was undone may be the mask: later the one it has is the good one.
            if (l.Text == null || opening is not { IsCompleted: true })
                Masks.Load(l);
            Painter.MarkDirty();
        }, () => disposed);
        Editor = new ProjectEditor(plugin.Configuration.Layers, this);

        Monitor = new PerfMonitor(this);
        Plugin.Framework.Update += Tick;
        plugin.Penumbra.ModSettingsChanged += OnModSettingsChanged;
        plugin.Penumbra.Restarted += OnPenumbraRestarted;
        plugin.Glamourer.AppearanceChanged += OnAppearanceChanged;
        // With no layers the settings may just have been lost: what was painted is left where it is.
        if (Layers.Count > 0)
        {
            Masks.RemoveOrphans(Layers);
            Paintings.RemoveOrphans(Layers);
            MakeupFiles.RemoveOrphans(Layers);
            Texts.RemoveOrphans(Layers);
        }
        var open = Layers.ToList();
        Task.Run(() => Unsaved.Tidy(open));
        opening = LoadAll(open);
    }

    public void Dispose()
    {
        disposed = true;
        Plugin.Framework.Update -= Tick;
        plugin.Penumbra.ModSettingsChanged -= OnModSettingsChanged;
        plugin.Penumbra.Restarted -= OnPenumbraRestarted;
        plugin.Glamourer.AppearanceChanged -= OnAppearanceChanged;
        Closing.Each(Monitor.Dispose,
                     Painter.Cancel,
                     aside.Close,
                     Strokes.Wait,
                     () => saver.Flush().Wait(TimeSpan.FromSeconds(20)),
                     () => Unsaved.Done.Wait(TimeSpan.FromSeconds(20)),
                     () => OtherBody.Store.Done.Wait(TimeSpan.FromSeconds(20)),
                     Texts.Dispose,
                     Fonts.Dispose,
                     Wet.Dispose,
                     Brushes.Dispose,
                     Preview.Stop);
    }

    public IReadOnlyList<Layer> Layers => Editor.Layers;

    private static readonly TimeSpan Away = TimeSpan.FromMinutes(1);
    private DateTime seen;
    private bool resting = true, written = true;

    public PerfMonitor Monitor { get; }

    /// <summary>The bytes of the pictures in memory: those of the layers, of the painting and of the body that was read. Each one counts once.</summary>
    public (long Layers, long Painting, long Body) Held()
    {
        var counted = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        long Sum(IEnumerable<byte[]?> all) => all.Where(p => p != null && counted.Add(p)).Sum(p => (long)p!.Length);
        var body = Sum((Scan?.Skins.Concat(Scan.Groups) ?? Enumerable.Empty<SkinGroup>()).SelectMany(g => new[] { g.Diffuse, g.Normal, g.Mask }).Select(t => t?.Image.Pixels));
        var layers = Sum(Layers.SelectMany(l => new[] { l.Image?.Pixels, l.Mask?.Alpha }));
        return (layers, Sum(Painter.Held.Select(i => i.Pixels)) + Painter.ReliefBytes + Strokes.SpareBytes, body);
    }

    /// <summary>Called each frame while the window is open.</summary>
    public void Seen()
    {
        seen = DateTime.UtcNow;
        resting = written = false;
        Monitor.Start();
    }

    private void Tick(IFramework _)
    {
        using var time = Perf.Time(Job.Tick);
        if (!written && DateTime.UtcNow - seen > TimeSpan.FromSeconds(1))
        {
            written = true;
            saver.Flush();
        }
        if (!resting && DateTime.UtcNow - seen > Away)
            resting = !Scanning && Painter.LetGo();
        Editor.Tick();
        // What a drawn text saves must not be missing what is still being read.
        if (opening is { IsCompleted: true })
            Texts.Tick(Layers);
        if (Scanning)
            return;
        if (Scan is { } scan && FaceSides.Convert(plugin.Configuration.Layers, scan.Skins, scan.MainFaceKey, scan.FaceSplit?.SharedKey))
            Save();
        Painter.Tick(Scan, Layers);
    }

    private async Task LoadAll(List<Layer> layers)
    {
        await Pictures.LoadAll(layers);
        // A text whose picture is lost will be drawn again, and what was erased of it is still here.
        await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            foreach (var l in layers.Where(l => l.Text != null))
                Masks.Load(l);
        });
    }

    private void TextDrawn(Layer layer, bool last)
    {
        if (last)
            Save();
        else
            Painter.MarkDirty();
    }

    public ProjectName Project
    {
        get => new(plugin.Configuration.ModName, plugin.Configuration.LastSavedFolder);
        set => (plugin.Configuration.ModName, plugin.Configuration.LastSavedFolder) = (value.Name, value.Folder);
    }

    public void Repaint() => Painter.MarkDirty();

    public void Save()
    {
        plugin.Configuration.LayersKept = false;
        Paintings.Name(Layers);
        plugin.SaveConfig();
        saver.Save(Layers);
        Pictures.Trim(Layers);
        Painter.MarkDirty();
    }

    public void Settle()
    {
        Settling?.Invoke();
        Strokes.Wait();
    }

    public void Reloaded()
    {
        Pictures.Ensure(Layers);
        CheckReading();
    }

    /// <summary>Copies the layers to disk before others take their place, unless they are already saved as they are.</summary>
    public void KeepUnsaved()
    {
        var cfg = plugin.Configuration;
        if (cfg.LayersKept || Layers.Count == 0)
            return;
        Settle();
        Unsaved.Keep(Layers.Select(l => l.Snapshot()).ToList(), cfg.LayersBody, Project, cfg.ModAuthor).ContinueWith(t =>
        {
            if (!t.Result && !disposed)
                Plugin.Framework.RunOnFrameworkThread(() => Plugin.Notify(Text.T("The layers you had were not saved, and no copy of them could be kept: Ctrl+Z still brings them back.",
                                                                                 "Las capas que tenías no estaban guardadas y no se pudo hacer una copia: Ctrl+Z todavía las recupera."), true));
        }, TaskScheduler.Default);
    }

    /// <summary>The project as saving it would leave it: its layers, and the mods they are or will be in.</summary>
    private ProjectIdentity Identity()
    {
        var cfg = plugin.Configuration;
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cfg.LastSavedFolder.Length > 0)
            folders.Add(cfg.LastSavedFolder);
        try
        {
            var root = plugin.Penumbra.ModDirectory();
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root) && ModFolder.For(root, ModFolder.DisplayName(cfg.ModName), out var existing) is var target && existing)
                folders.Add(target);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: no mod folder from Penumbra");
        }
        return new ProjectIdentity(Layers.Select(l => l.Id).ToHashSet(), folders);
    }

    /// <summary>Whether the skin that was read is the one under this project's own mods.</summary>
    public bool ReadForProject => Scan is { } scan && scan.Fits(Identity());

    /// <summary>Reads the body again when the skin has this project's painting on it, or misses that of a mod that is no longer its own.</summary>
    private void CheckReading()
    {
        if (Scanning)
        {
            projectChanged = true;
            return;
        }
        if (Scan == null || ReadForProject)
            return;
        if (plugin.Penumbra.Available && Plugin.ObjectTable.LocalPlayer != null)
            Rescan();
        else
            OutOfDate = Text.T("You opened another project after your body was read.", "Abriste otro proyecto después de leer tu cuerpo.");
    }

    /// <summary>Takes layers made on another body to the one that was read, and says which ones to look at.</summary>
    public void FitToBody(IReadOnlyCollection<Layer> layers, SavedBody? madeOn)
    {
        if (Scan is not { } scan)
        {
            plugin.Configuration.LayersBody = madeOn;
            return;
        }
        var marked = layers.Count(l => l.CheckPlace);
        // Projects of earlier versions don't say how their body was laid out, but it may be one that was read.
        foreach (var s in madeOn?.Skins.Where(s => s.LaidOut == null && scan.Skins.All(g => g.Key != s.Key)) ?? Enumerable.Empty<SavedSkin>())
            s.Layout = OtherBody.Store.Named(s.Key)?.Skins.First(k => k.Key == s.Key).Layout.Pack();
        SkinRemap.Apply(madeOn, scan.Skins, layers, scan.MainFaceKey, scan.FaceSplit?.SharedKey);
        plugin.Configuration.LayersBody = SavedBody.Of(scan.Skins, layers, madeOn);
        var check = layers.Count(l => l.CheckPlace) - marked;
        var without = scan.Skins.Count == 0 ? new() : layers.Where(l => SkinRemap.Lost(l, scan.Skins, scan.MainFaceKey, scan.FaceSplit?.SharedKey)).Select(l => l.Id).ToHashSet();
        if (check > 0 && layers.Any(l => OtherBody.Origin(l) != null))
            Plugin.Notify(Text.TF("{0} layer(s) were made on another body. “Bring them to this body”, over the list of layers, puts them in their place.",
                                  "{0} capa(s) se hicieron en otro cuerpo. «Traerlas a este cuerpo», encima de la lista de capas, las pone en su sitio.", check), true);
        else if (check > 0)
            Plugin.Notify(Text.TF("{0} layer(s) were placed on another body: check where they are on this one. They are marked in the list.",
                                  "{0} capa(s) se colocaron en otro cuerpo: comprueba dónde quedan en este. Están marcadas en la lista.", check), true);
        if (!without.IsSubsetOf(lost))
            Plugin.Notify(Text.TF("{0} layer(s) belong to a skin this body doesn't have and are not painted: choose their skin. They are marked in the list.",
                                  "{0} capa(s) son de una piel que este cuerpo no tiene y no se pintan: elige su piel. Están marcadas en la lista.", without.Count), true);
        lost = without;
    }

    public void SetLivePreview(bool on)
    {
        plugin.Configuration.LivePreview = on;
        plugin.SaveConfig();
        if (on)
            Painter.MarkDirty();
        else
            Preview.Stop();
    }

    private void OnModSettingsChanged(Guid collection, string mod)
    {
        if (disposed || Scan == null || Scanning || collection != Scan.Collection || plugin.Exporter.Saving ||
            Scan.Aside.Contains(mod) || string.Equals(mod, plugin.Configuration.LastSavedFolder, StringComparison.OrdinalIgnoreCase))
            return;
        DiagLog.Info($"Body Studio: mod '{mod}' changed in the collection the body was read from");
        OutOfDate = Text.TF("The mod “{0}” changed in your collection after your body was read.",
                            "El mod “{0}” cambió en tu colección después de leer tu cuerpo.", mod);
    }

    private void OnAppearanceChanged(nint actor)
    {
        if (disposed || Scan == null || Scanning || Plugin.ObjectTable.LocalPlayer is not { } me || me.Address != actor)
            return;
        DiagLog.Info("Body Studio: Glamourer changed the character's appearance");
        OutOfDate = Text.T("Your character's appearance changed (Glamourer) after your body was read.",
                           "El aspecto de tu personaje cambió (Glamourer) después de leer tu cuerpo.");
    }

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

    /// <summary>Reads the body. The task ends when it is read, or has failed.</summary>
    public Task Rescan()
    {
        if (Scanning)
            return reading;
        projectChanged = false;
        Scanning = true;
        ScanError = null;
        OutOfDate = null;
        var started = DateTime.UtcNow;
        DiagLog.Info("Body Studio: reading the body");
        var time = Perf.Time(Job.Reading);
        return reading = BodyReader.Read(plugin.Penumbra, Preview, aside, Identity(), Scan, plugin.Configuration.FaceWithCustomizePlus, plugin.Configuration.FaceWithSculpt, plugin.Configuration.SplitFaceSides).ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() =>
        {
            time.Dispose();
            Scanning = false;
            if (disposed)
                return;
            if (t.IsFaulted)
            {
                ScanError = t.Exception?.InnerException?.Message ?? "?";
                DiagLog.Warning(t.Exception!, "Body Studio: could not read the body");
                Painter.MarkDirty();
                return;
            }
            var old = Scan;
            Scan = t.Result;
            LastScanAt = DateTime.UtcNow;
            LastScanTime = LastScanAt - started;
            DiagLog.Info($"Body Studio: body read in {LastScanTime.TotalMilliseconds:F0} ms: {Scan.Groups.Count} skin(s), {Scan.Notes.Count} note(s), collection {Scan.Collection}");
            if (Scan.Shape is { } shape)
                _ = OtherBody.Store.Keep(shape);
            Painter.Reset();
            if (Scan.Groups.Count == 0)
                ScanError = Text.T("No skin was found on your character.", "No se encontró piel en tu personaje.");
            FitToBody(Layers, plugin.Configuration.LayersBody);
            plugin.SaveConfig();
            if (old != null && Preview.Collection is { } c && c != Scan.Collection)
                Preview.Stop();
            if (projectChanged)
                CheckReading();
        }), TaskScheduler.Default).Unwrap();
    }

    public SkinGroup? Group(string key) => Scan?.Skins.FirstOrDefault(g => g.Key == key);

    public async Task<PaintedSkin> PaintForSave()
    {
        var scan = Scan ?? throw new InvalidOperationException(Text.T("Read your body first.", "Primero lee tu cuerpo."));
        Settle();
        Paintings.Name(Layers);
        saver.Save(Layers);
        var painted = Painter.PaintForSave(scan, Layers);
        await saver.Flush();
        return await painted;
    }
}
