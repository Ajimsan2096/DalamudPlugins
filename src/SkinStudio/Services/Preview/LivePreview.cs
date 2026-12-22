using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SkinStudio.Body;
using SkinStudio.Formats;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

/// <summary>
/// The painted textures shown on your character while you work: written as small game textures and handed to
/// Penumbra as a temporary mod on your character's collection. Nothing is installed; it goes away when turned off.
/// </summary>
internal sealed class LivePreview
{
    private readonly PenumbraIpc penumbra;
    private readonly string folder;
    private Guid? collection;
    private int counter;
    /// <summary>The split face's files as last written, by game path: what they were made from, the size and the file.</summary>
    private readonly Dictionary<string, (object Content, int Size, string File)> once = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Suspended without a redraw: your character may still show the old preview.</summary>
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
            // a file still in use from a crash: it is overwritten or cleaned next time
        }
    }

    public string? Error { get; private set; }
    /// <summary>How many files the last preview put on your character, and when (for the diagnostic report).</summary>
    public int LastFiles { get; private set; }
    public DateTime LastShown { get; private set; }
    public bool Active => collection != null;
    public Guid? Collection => collection;
    /// <summary>Where the preview's textures are written: files there are never the skin's own.</summary>
    public string Folder => folder;

    /// <summary>True for a file this preview wrote.</summary>
    public bool Owns(string path)
    {
        try
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.IsPathRooted(path) && Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Writes the textures (shrunk by <paramref name="divisor"/>) and the changed materials to new files. Runs in the
    /// background; a new name each time so the game loads them again instead of keeping the old ones.
    /// </summary>
    /// <param name="face">What goes with a painted face whose sides are split; its files don't change, so they are written once.</param>
    public Dictionary<string, string> Write(IReadOnlyDictionary<string, RgbaImage> textures, IReadOnlyDictionary<string, byte[]> materials, int divisor, FaceFiles? face = null)
    {
        Directory.CreateDirectory(folder);
        var n = Interlocked.Increment(ref counter);
        var files = new Dictionary<string, string>();
        void WriteTexture(string file, RgbaImage img)
        {
            for (var d = divisor; d > 1 && img.Width > 256; d /= 2)
            {
                var (px, w, h) = TexWriter.Downsample(img.Pixels, img.Width, img.Height);
                img = new RgbaImage { Width = w, Height = h, Pixels = px };
            }
            TexWriter.Write(file, img);
        }
        foreach (var (game, img) in textures)
        {
            var file = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(game)}_{n}.tex");
            WriteTexture(file, img);
            files[game] = file;
        }
        if (face != null)
        {
            void Once(string game, object content, int size, Action<string> write)
            {
                if (!once.TryGetValue(game, out var known) || !ReferenceEquals(known.Content, content) || known.Size != size || !File.Exists(known.File))
                {
                    known = (content, size, Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(game)}_{n}{Path.GetExtension(game)}"));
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
            var file = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(game)}_{n}.mtrl");
            File.WriteAllBytes(file, data);
            files[game] = file;
        }
        return files;
    }

    /// <summary>Puts the files on your character (framework thread).</summary>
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
            stale = false;
            Error = null;
            penumbra.RedrawPlayer();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            DiagLog.Warning(ex, "Body Studio: preview failed");
        }
    }

    /// <summary>Takes the preview off your character.</summary>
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

    /// <summary>
    /// Penumbra was reloaded or unloaded: its temporary mods are gone, so there is nothing to remove. The next painting
    /// puts the preview back.
    /// </summary>
    public void Forget()
    {
        collection = null;
        stale = false;
    }

    /// <summary>
    /// Takes the preview's temporary mod out of the collection without redrawing (framework thread), so Penumbra
    /// resolves the skin's own files while the body is read. The next painting puts it back.
    /// </summary>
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

    /// <summary>Deletes preview files other than the ones in use.</summary>
    public void Clean(Dictionary<string, string>? keep)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            var inUse = new HashSet<string>(keep?.Values ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(folder))
                if (!inUse.Contains(f))
                    try { File.Delete(f); } catch { /* still open in the game: next time */ }
        }
        catch
        {
            // not important
        }
    }
}
