using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

internal sealed class LivePreview
{
    private readonly PenumbraIpc penumbra;
    private readonly string folder;
    private Guid? collection;
    private int counter;
    private readonly Dictionary<string, (object Content, int Size, string File)> once = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Seen Content, int Divisor, float Dazzle, string File)> written = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string>? shown;
    private bool stale;

    public LivePreview(PenumbraIpc penumbra, string folder)
    {
        this.penumbra = penumbra;
        this.folder = folder;
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch
        {
        }
    }

    public string? Error { get; private set; }
    public int LastFiles { get; private set; }
    public DateTime LastShown { get; private set; }
    public bool Active => collection != null;
    public Guid? Collection => collection;

    public bool Owns(string path)
    {
        return SafePath.IsInside(folder, path);
    }

    /// <summary>A file of the preview's own folder; the game's names come from mods, so only their letters are used.</summary>
    private string FileFor(string game, int n, string extension)
    {
        var name = ModFolder.CleanName(Path.GetFileNameWithoutExtension(game));
        return Path.Combine(folder, $"{(name.Length > 80 ? name[..80] : name)}_{n}{extension}");
    }

    public Dictionary<string, string> Write(IReadOnlyDictionary<string, RgbaImage> textures, IReadOnlyDictionary<string, byte[]> materials, int divisor, FaceFiles? face = null,
                                            IReadOnlySet<string>? facePaints = null, IReadOnlyDictionary<string, Vector3>? lights = null)
    {
        using var time = Perf.Time(Job.Preview);
        Directory.CreateDirectory(folder);
        var n = Interlocked.Increment(ref counter);
        var files = new Dictionary<string, string>();
        void WriteTexture(string file, RgbaImage img, float dazzle = 0f)
        {
            for (var d = divisor; d > 1 && img.Width > 256; d /= 2)
            {
                var (px, w, h) = TexWriter.Downsample(img.Pixels, img.Width, img.Height, dazzle);
                img = new RgbaImage { Width = w, Height = h, Pixels = px };
            }
            TexWriter.Write(file, img, dazzle, brief: true);
        }
        foreach (var (game, img) in textures)
        {
            var now = Seen.Now(img.Pixels);
            var dazzle = lights != null && lights.TryGetValue(game, out var light) ? LightFade.Dazzle(light) : 0f;
            if (!written.TryGetValue(game, out var known) || !now.Same(known.Content) || known.Divisor != divisor || known.Dazzle != dazzle || !File.Exists(known.File))
            {
                known = (now, divisor, dazzle, FileFor(game, n, ".tex"));
                WriteTexture(known.File, facePaints?.Contains(game) == true ? FacePaintSkin.ForGame(img) : img, dazzle);
                written[game] = known;
            }
            files[game] = known.File;
        }
        if (face != null)
        {
            void Once(string game, object content, int size, Action<string> write)
            {
                if (!once.TryGetValue(game, out var known) || !ReferenceEquals(known.Content, content) || known.Size != size || !File.Exists(known.File))
                {
                    known = (content, size, FileFor(game, n, ModFolder.CleanName(Path.GetExtension(game))));
                    write(known.File);
                    once[game] = known;
                }
                files[game] = known.File;
            }
            Once(face.ModelGamePath, face.Model, 0, f => File.WriteAllBytes(f, face.Model));
            foreach (var (game, data) in face.Materials)
                Once(game, data, 0, f => File.WriteAllBytes(f, data));
            foreach (var (game, img) in face.Textures)
                Once(game, img, divisor, f => WriteTexture(f, img));
        }
        foreach (var (game, data) in materials)
        {
            var file = FileFor(game, n, ".mtrl");
            File.WriteAllBytes(file, data);
            files[game] = file;
        }
        return files;
    }

    public void Show(Guid target, Dictionary<string, string> files)
    {
        if (files.Count == 0)
        {
            Stop();
            return;
        }
        if (target == Guid.Empty)
        {
            Error = Text.T("No Penumbra collection for your character: read your body again.",
                           "Tu personaje no tiene colección de Penumbra: vuelve a leer tu cuerpo.");
            return;
        }
        if (collection == target && shown is { } last && last.Count == files.Count && files.All(f => last.TryGetValue(f.Key, out var file) && file == f.Value))
            return;
        try
        {
            if (collection is { } old && old != target)
                penumbra.RemoveTemporaryMod(old);
            penumbra.RemoveTemporaryMod(target);
            var ec = penumbra.AddTemporaryMod(target, files);
            LastFiles = files.Count;
            LastShown = DateTime.UtcNow;
            DiagLog.Debug($"Body Studio: preview of {files.Count} file(s) on {target}: {ec}");
            if (ec != 0)
            {
                DiagLog.Warning($"Body Studio: Penumbra refused the preview, error {ec}: {string.Join(", ", files.Keys)}");
                Error = Text.TF("Penumbra refused the preview (error {0}).", "Penumbra rechazó la vista previa (error {0}).", ec);
                collection = null;
                return;
            }
            collection = target;
            shown = files;
            stale = false;
            Error = null;
            penumbra.RedrawPlayer();
            Perf.Redrew();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            DiagLog.Warning(ex, "Body Studio: preview failed");
        }
    }

    public void Stop()
    {
        if (collection is not { } c)
        {
            if (stale)
            {
                stale = false;
                try { penumbra.RedrawPlayer(); }
                catch (Exception ex) { DiagLog.Debug(ex, "Body Studio: could not redraw"); }
            }
            return;
        }
        stale = false;
        collection = null;
        try
        {
            penumbra.RemoveTemporaryMod(c);
            penumbra.RedrawPlayer();
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not remove the preview");
        }
    }

    /// <summary>Forgets what each file was written from, which holds the whole picture: the next time they are written again.</summary>
    public void LetGo() => written.Clear();

    public void Forget()
    {
        collection = null;
        stale = false;
    }

    public void Suspend()
    {
        if (collection is not { } c)
            return;
        collection = null;
        stale = true;
        try
        {
            penumbra.RemoveTemporaryMod(c);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not suspend the preview");
        }
    }

    public void Clean(Dictionary<string, string>? keep)
    {
        var inUse = new HashSet<string>(keep?.Values ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        // What is noted of each file holds its whole picture, which goes with the file.
        foreach (var game in written.Where(w => !inUse.Contains(w.Value.File)).Select(w => w.Key).ToList())
            written.Remove(game);
        foreach (var game in once.Where(o => !inUse.Contains(o.Value.File)).Select(o => o.Key).ToList())
            once.Remove(game);
        try
        {
            if (!Directory.Exists(folder))
                return;
            foreach (var f in Directory.EnumerateFiles(folder))
                if (!inUse.Contains(f))
                    try { File.Delete(f); } catch {  }
        }
        catch
        {
        }
    }
}
