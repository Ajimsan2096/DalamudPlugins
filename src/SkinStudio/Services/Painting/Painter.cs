using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>
/// Paints the layers onto the skin textures in the background a moment after each change (one painting at a time,
/// a newer change cancels the older one), keeps canvas-sized copies, and hands the result to the live preview.
/// </summary>
internal sealed class Painter
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    /// <summary>Largest side of the copies shown on the canvas.</summary>
    public const int DisplaySize = 2048;

    private readonly Configuration config;
    private readonly LivePreview preview;
    private readonly Func<bool> stopped;

    private Dictionary<string, RgbaImage> baked = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, RgbaImage> bakedDisplay = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RgbaImage> originalDisplay = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<Guid> offSkin = new();
    private Dictionary<string, int> dropped = new(StringComparer.OrdinalIgnoreCase);

    private bool dirty;
    private DateTime dirtyAt;
    private CancellationTokenSource? cts;
    private Task? task;

    public Painter(Configuration config, LivePreview preview, Func<bool> stopped)
    {
        this.config = config;
        this.preview = preview;
        this.stopped = stopped;
    }

    /// <summary>Painted textures by game path (only those some layer reaches).</summary>
    public IReadOnlyDictionary<string, RgbaImage> Baked => baked;
    /// <summary>Goes up each time <see cref="Baked"/> changes.</summary>
    public int Revision { get; private set; }
    public bool Baking => task is { IsCompleted: false };
    /// <summary>A change is waiting to be painted or being painted.</summary>
    public bool Pending => dirty || Baking;
    public string? Error { get; private set; }
    /// <summary>Layers of the last painting that landed on no skin at all (placed where the body has no surface).</summary>
    public IReadOnlySet<Guid> OffSkin => offSkin;
    /// <summary>Layers left out of each texture of the last painting, past <see cref="TextureJob.MaxLayers"/>.</summary>
    public IReadOnlyDictionary<string, int> Dropped => dropped;

    /// <summary>Something changed: painted again a moment later.</summary>
    public void MarkDirty()
    {
        dirty = true;
        dirtyAt = DateTime.UtcNow;
    }

    /// <summary>Something changes continuously (a brush stroke): painted again at most every moment, without waiting for it to stop.</summary>
    public void MarkChanged()
    {
        if (dirty)
            return;
        dirty = true;
        dirtyAt = DateTime.UtcNow;
    }

    /// <summary>A new body was read: everything painted before is for the old one.</summary>
    public void Reset()
    {
        originalDisplay.Clear();
        bakedDisplay = new(StringComparer.OrdinalIgnoreCase);
        baked = new(StringComparer.OrdinalIgnoreCase);
        dropped = new(StringComparer.OrdinalIgnoreCase);
        Revision++;
        MarkDirty();
    }

    public void Cancel() => cts?.Cancel();

    /// <summary>Every frame: starts a painting once changes have settled.</summary>
    public void Tick(BodyScan? scan, IEnumerable<Layer> layers)
    {
        if (!dirty || DateTime.UtcNow - dirtyAt < Debounce || scan == null)
            return;
        dirty = false;
        cts?.Cancel();
        var token = (cts = new CancellationTokenSource()).Token;
        var copy = layers.Select(l => l.Snapshot()).ToList();
        var options = Options();
        var live = config.LivePreview;
        var divisor = Math.Clamp(config.PreviewDivisor, 1, 4);
        var previous = task ?? Task.CompletedTask;
        task = previous.ContinueWith(_ => Paint(scan, copy, options, live, divisor, token), TaskScheduler.Default).Unwrap();
    }

    private BakeOptions Options() => new() { GameNormalGreenDown = config.GameNormalGreenDown, Sharp = config.SharpTextures };

    private async Task Paint(BodyScan scan, List<Layer> layers, BakeOptions options, bool live, int divisor, CancellationToken ct)
    {
        try
        {
            if (ct.IsCancellationRequested)
                return;
            var jobs = TextureJob.Plan(scan.Skins, layers);
            var result = new Dictionary<string, RgbaImage>(StringComparer.OrdinalIgnoreCase);
            var display = new Dictionary<string, RgbaImage>(StringComparer.OrdinalIgnoreCase);
            var reached = new HashSet<Guid>();
            foreach (var job in jobs)
            {
                result[job.Texture.GamePath] = job.Bake(options, ct, reached);
                display[job.Texture.GamePath] = ForDisplay(result[job.Texture.GamePath], job.Texture.Overlay);
            }
            var problems = new List<string>();
            var materials = MaterialJob.Plan(scan.Groups, layers, problems);
            foreach (var p in problems)
                DiagLog.Warning($"Body Studio: could not change a material: {p}");
            ct.ThrowIfCancellationRequested();
            var files = live && (result.Count > 0 || materials.Count > 0) ? preview.Write(result, materials, divisor, scan.FaceSplit?.Complete(result.Keys, materials.Keys)) : null;
            ct.ThrowIfCancellationRequested();
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                // Unloaded or superseded while writing the files: a preview put back now would stay behind.
                if (stopped() || ct.IsCancellationRequested)
                    return;
                baked = result;
                bakedDisplay = display;
                offSkin = jobs.SelectMany(j => j.Layers).Select(l => l.Id).Where(id => !reached.Contains(id)).ToHashSet();
                dropped = jobs.Where(j => j.Dropped > 0).ToDictionary(j => j.Texture.GamePath, j => j.Dropped, StringComparer.OrdinalIgnoreCase);
                Revision++;
                Error = null;
                if (!config.LivePreview)
                    return;
                if (files == null)
                    preview.Stop();
                else
                    preview.Show(scan.Collection, files);
            });
            preview.Clean(files);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: painting failed");
            if (!stopped())
                await Plugin.Framework.RunOnFrameworkThread(() => Error = ex.Message);
        }
    }

    /// <summary>What the canvas shows for a texture: the painted copy, or the texture as it is.</summary>
    public RgbaImage Display(SkinTexture tex) =>
        bakedDisplay.TryGetValue(tex.GamePath, out var img) ? img : Original(tex);

    /// <summary>The canvas copy of a texture as it is, before any layer.</summary>
    public RgbaImage Original(SkinTexture tex)
    {
        if (!originalDisplay.TryGetValue(tex.GamePath, out var img) || img.Pixels.Length == 0)
            originalDisplay[tex.GamePath] = img = ForDisplay(tex.Image, tex.Overlay);
        return img;
    }

    /// <summary>The canvas copy of a texture with the layers painted on it, or null when no layer reaches it.</summary>
    public RgbaImage? PaintedDisplay(SkinTexture tex) => bakedDisplay.GetValueOrDefault(tex.GamePath);

    /// <summary>Halved until it fits <see cref="DisplaySize"/>, and opaque (the alpha of skin textures is data).</summary>
    /// <param name="overlay">Its alpha is what shows (the face paint): shown over a neutral skin tone instead.</param>
    public static RgbaImage ForDisplay(RgbaImage src, bool overlay = false)
    {
        var px = src.Pixels;
        int w = src.Width, h = src.Height;
        while (w > DisplaySize || h > DisplaySize)
            (px, w, h) = TexWriter.Downsample(px, w, h);
        if (ReferenceEquals(px, src.Pixels))
            px = (byte[])px.Clone();
        if (overlay)
            for (var i = 0; i < px.Length; i += 4)
            {
                var a = px[i + 3] / 255f;
                px[i] = (byte)(px[i] * a + 178 * (1 - a));
                px[i + 1] = (byte)(px[i + 1] * a + 140 * (1 - a));
                px[i + 2] = (byte)(px[i + 2] * a + 120 * (1 - a));
            }
        for (var i = 3; i < px.Length; i += 4)
            px[i] = 255;
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    /// <summary>The skin materials changed by material layers, for saving (see <see cref="MaterialJob"/>).</summary>
    public static Dictionary<string, byte[]> MaterialsForSave(BodyScan scan, IEnumerable<Layer> layers)
    {
        var problems = new List<string>();
        var result = MaterialJob.Plan(scan.Groups, layers.Select(l => l.Snapshot()).ToList(), problems);
        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join("\n", problems));
        return result;
    }

    /// <summary>Paints every texture at full size for saving (waits for nothing else).</summary>
    public Task<List<(TextureJob Job, RgbaImage Image)>> PaintForSave(BodyScan scan, IEnumerable<Layer> layers)
    {
        var copy = layers.Select(l => l.Snapshot()).ToList();
        var options = Options();
        return Task.Run(() => TextureJob.Plan(scan.Skins, copy).Select(j => (j, j.Bake(options, CancellationToken.None))).ToList());
    }
}
