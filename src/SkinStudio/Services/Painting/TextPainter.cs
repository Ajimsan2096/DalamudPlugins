using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>
/// Keeps the picture of each text layer as its text says. It draws in the background: small while the text is being changed,
/// so it can be seen at once, and at its full size when it stops changing.
/// </summary>
internal sealed class TextPainter : IDisposable
{
    // With part of its characters missing, only because they couldn't be downloaded: it is tried again the next time.
    private const string Draft = "draft:", Partial = "partial:";
    private const int DraftSide = 1024;
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(0.35);
    // Another number draws every text again when it is opened.
    private const string Look = "1";

    /// <param name="Missing">Characters no font has.</param>
    /// <param name="Offline">Some font could not be downloaded.</param>
    public sealed record State(bool Busy, IReadOnlyList<string> Missing, bool Offline, string? Problem, bool NoFont, bool NotAllowed);

    private static readonly State Fine = new(false, Array.Empty<string>(), false, null, false, false);

    private sealed record Drawn(TextPicture Picture, string? File, IReadOnlyList<string> Missing, bool Offline);

    private sealed class Job
    {
        public TextStyle? Style;
        public bool Height;
        public string Key = string.Empty;
        public DateTime Since;
        public string RunningKey = string.Empty;
        public bool RunningDraft;
        public Task<Drawn>? Running;
        public CancellationTokenSource? Stop;
        public string? FailedKey;
        public State State = Fine;
    }

    private readonly FontStore fonts;
    private readonly string folder;
    private readonly Action<Layer, bool> drawn;
    private readonly Func<DateTime> clock;
    private readonly Dictionary<Guid, Job> jobs = new();
    private int fontsRevision;
    private bool hurry;

    /// <param name="drawn">Called when a layer has another picture, and whether it is the last one for its text.</param>
    public TextPainter(FontStore fonts, string folder, Action<Layer, bool> drawn, Func<DateTime>? clock = null)
    {
        this.fonts = fonts;
        this.folder = folder;
        this.drawn = drawn;
        this.clock = clock ?? (() => DateTime.UtcNow);
        fontsRevision = fonts.Revision;
    }

    public void Dispose()
    {
        foreach (var j in jobs.Values)
            j.Stop?.Cancel();
    }

    public State Of(Layer l) => jobs.TryGetValue(l.Id, out var j) ? j.State with { Busy = j.Running != null } : Fine;

    /// <summary>Whether a layer's picture is still to be drawn as its text says.</summary>
    public bool Waits(Layer l) => l.Text != null && l.TextKey != KeyOf(l) && !(jobs.TryGetValue(l.Id, out var j) && j.FailedKey == j.Key);

    public void Retry(Layer l)
    {
        l.TextKey = string.Empty;
        if (jobs.TryGetValue(l.Id, out var j))
            j.FailedKey = null;
    }

    /// <summary>What a picture was drawn from: the same text gives the same one.</summary>
    public static string KeyOf(TextStyle style, bool height)
    {
        var said = JsonConvert.SerializeObject(style, Formatting.None);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Look}|{height}|{said}")))[..32].ToLowerInvariant();
    }

    private string KeyOf(Layer l)
    {
        var height = l.Kind != LayerKind.Color;
        if (!jobs.TryGetValue(l.Id, out var j))
            jobs[l.Id] = j = new Job();
        if (!ReferenceEquals(j.Style, l.Text) || j.Height != height || j.Key.Length == 0)
        {
            var key = KeyOf(l.Text!, height);
            if (key != j.Key)
                j.Since = clock();
            (j.Style, j.Height, j.Key) = (l.Text, height, key);
        }
        return j.Key;
    }

    public void Tick(IReadOnlyList<Layer> layers)
    {
        if (fontsRevision != fonts.Revision)
        {
            fontsRevision = fonts.Revision;
            foreach (var j in jobs.Values.Where(j => j.State.NoFont || j.State.Offline))
                j.FailedKey = null;
        }
        foreach (var l in layers)
        {
            if (l.Text == null)
                continue;
            var key = KeyOf(l);
            var j = jobs[l.Id];
            if (l.ImageError != null || l.Image == null && l.ImagePath.Length == 0)
                (l.ImageError, l.TextKey) = (null, string.Empty);
            if (j.Running is { IsCompleted: true } done)
            {
                j.Running = null;
                Finish(l, j, done);
            }
            if (l.TextKey == key || j.FailedKey == key)
                continue;
            var rested = hurry || clock() - j.Since >= Rest;
            if (j.Running != null)
            {
                // A large picture of what the text no longer is would only delay the next one.
                if (!j.RunningDraft && j.RunningKey != key)
                    j.Stop?.Cancel();
                continue;
            }
            if (l.TextKey == Draft + key && !rested)
                continue;
            Start(j, l.Text, j.Height, key, !rested);
        }
        LetGo(layers);
        if (jobs.Count > layers.Count + 50)
            foreach (var id in jobs.Keys.Except(layers.Select(l => l.Id)).ToList())
                if (jobs[id].Running == null)
                    jobs.Remove(id);
    }

    /// <summary>Stops drawing for layers that are gone, and lets go of what was drawn for them. If they come back it is drawn again.</summary>
    private void LetGo(IReadOnlyList<Layer> layers)
    {
        foreach (var (id, j) in jobs)
        {
            if (j.Running is not { } running || layers.Any(l => l.Id == id && l.Text != null))
                continue;
            j.Stop?.Cancel();
            if (!running.IsCompleted)
                continue;
            _ = running.Exception;
            j.Running = null;
        }
    }

    /// <summary>How many pictures are being drawn, or wait to be given to their layer.</summary>
    internal int Pending => jobs.Values.Count(j => j.Running != null);

    private void Start(Job j, TextStyle style, bool height, string key, bool draft)
    {
        var stop = new CancellationTokenSource();
        (j.RunningKey, j.RunningDraft, j.Stop) = (key, draft, stop);
        j.Running = Task.Run(() => Draw(style, height, draft, stop.Token));
    }

    private async Task<Drawn> Draw(TextStyle style, bool height, bool draft, CancellationToken ct)
    {
        using var time = Perf.Time(Core.Job.Text);
        style = style.Repaired();
        var side = draft ? Math.Min(DraftSide, style.Side) : style.Side;
        TextPicture? picture = null;
        IReadOnlyList<string> missing = Array.Empty<string>();
        var offline = false;
        if (!string.IsNullOrWhiteSpace(style.Text))
        {
            var ready = await fonts.Open(style, ct).ConfigureAwait(false);
            (missing, offline) = (ready.Missing, ready.Offline);
            picture = TextDrawing.Draw(ready.Style, ready.Fonts, side, height, ct);
        }
        // Nothing written yet: a clear picture, that says nothing of the size of the letters.
        picture ??= new TextPicture(new RgbaImage { Width = 8, Height = 8, Pixels = new byte[8 * 8 * 4] }, Vector2.Zero);
        ct.ThrowIfCancellationRequested();
        string? file = null;
        if (!draft)
        {
            Directory.CreateDirectory(folder);
            file = Path.Combine(folder, $"{Guid.NewGuid():N}.png");
            PngWriter.Write(file, picture.Image);
        }
        return new Drawn(picture, file, missing, offline);
    }

    private void Finish(Layer l, Job j, Task<Drawn> done)
    {
        if (done.IsCanceled || done.Exception?.InnerException is OperationCanceledException)
            return;
        if (done.IsFaulted)
        {
            var ex = done.Exception!.InnerException!;
            DiagLog.Debug(ex, $"Body Studio: the text of the layer {l.Id} could not be drawn");
            j.FailedKey = j.RunningKey;
            j.State = new State(false, Array.Empty<string>(), false, ex.InnerException?.Message ?? ex.Message, ex is NoFontException, ex is NoFontException { NotAllowed: true });
            return;
        }
        var d = done.Result;
        // The key of what was drawn, even if the text went on: the size of the letters goes with the picture.
        j.State = new State(false, d.Missing, d.Offline, null, false, false);
        if (d.Offline && !j.RunningDraft)
            j.FailedKey = j.RunningKey;
        Put(l, d.Picture, (j.RunningDraft ? Draft : d.Offline ? Partial : string.Empty) + j.RunningKey, d.File);
        drawn(l, !j.RunningDraft && j.RunningKey == j.Key);
    }

    /// <summary>Gives a layer its new picture. Its letters stay the size they were on the skin, and in the same place.</summary>
    public static void Put(Layer l, TextPicture picture, string key, string? file)
    {
        if (picture.Size != Vector2.Zero)
        {
            if (l.TextSize.X > 0 && l.TextSize.Y > 0)
            {
                var ratio = picture.Size / l.TextSize;
                if (Vector2.Distance(ratio, Vector2.One) > 1e-4f)
                {
                    l.Size *= ratio;
                    l.WorldSize *= ratio;
                    if (l.Mask is { } mask)
                        l.Mask = mask.IsFull ? null : Moved(mask, ratio, picture.Image.Width, picture.Image.Height);
                }
            }
            l.TextSize = picture.Size;
        }
        l.Image = picture.Image;
        l.ImageError = null;
        l.TextKey = key;
        if (file != null)
            l.ImagePath = file;
    }

    /// <summary>What was erased stays over the same letters when the picture has other edges.</summary>
    private static LayerMask Moved(LayerMask mask, Vector2 ratio, int width, int height)
    {
        var made = LayerMask.For(width, height);
        for (var y = 0; y < made.Height; y++)
            for (var x = 0; x < made.Width; x++)
            {
                var st = (new Vector2((x + 0.5f) / made.Width, (y + 0.5f) / made.Height) - new Vector2(0.5f)) * ratio + new Vector2(0.5f);
                if (st.X is >= 0 and <= 1 && st.Y is >= 0 and <= 1)
                    made.Alpha[y * made.Width + x] = (byte)MathF.Round(mask.Sample(st) * 255);
            }
        return made;
    }

    /// <summary>Draws at once all that waits, for saving. The task ends when each layer has its picture, or can't have it.</summary>
    public async Task Settle(Func<Func<bool>, Task<bool>> onFramework, Func<IReadOnlyList<Layer>> layers)
    {
        var until = DateTime.UtcNow + TimeSpan.FromMinutes(2);
        while (await onFramework(() =>
               {
                   hurry = layers().Any(l => l.Text != null && Waits(l)) && DateTime.UtcNow < until;
                   return hurry;
               }).ConfigureAwait(false))
            await Task.Delay(50).ConfigureAwait(false);
    }

    /// <summary>Deletes the pictures no layer uses, at the start, when there is nothing to undo.</summary>
    public void RemoveOrphans(IEnumerable<Layer> layers)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            var used = layers.Select(l => Path.GetFileName(l.ImagePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(folder, "*.png"))
                if (!used.Contains(Path.GetFileName(file)))
                    File.Delete(file);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the pictures of the texts");
        }
    }
}
