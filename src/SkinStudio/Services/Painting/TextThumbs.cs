using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Windows;

namespace SkinStudio.Services;

/// <summary>
/// Small pictures of texts for lists: names of fonts written in them, symbols, looks. Each is made in the background when it is on
/// screen, the last one asked for first, and those that went off screen before their turn aren't.
/// </summary>
internal sealed class TextThumbs : IDisposable
{
    private const int MaxKept = 500, Workers = 4;

    private sealed class Thumb
    {
        public IDalamudTextureWrap? Wrap;
        public Task<IDalamudTextureWrap?>? Making;
        public Func<CancellationToken, Task<RgbaImage?>> Draw = null!;
        public long Asked, Order;
        public bool Done;
    }

    private readonly Dictionary<string, Thumb> all = new();
    private readonly CancellationTokenSource stop = new();
    private long order;

    /// <summary>The picture, or null while there is none. <paramref name="done"/>: there won't be one.</summary>
    public IDalamudTextureWrap? Get(string key, Func<CancellationToken, Task<RgbaImage?>> draw, out bool done)
    {
        if (!all.TryGetValue(key, out var t))
            all[key] = t = new Thumb { Draw = draw, Order = ++order };
        t.Asked = Environment.TickCount64;
        done = t.Done;
        return t.Wrap;
    }

    /// <summary>Called once each frame.</summary>
    public void Tick()
    {
        var now = Environment.TickCount64;
        var running = 0;
        foreach (var t in all.Values)
        {
            if (t.Making is not { } task)
                continue;
            if (!task.IsCompleted)
            {
                running++;
                continue;
            }
            t.Making = null;
            t.Done = true;
            if (task.IsCompletedSuccessfully)
                t.Wrap = task.Result;
            else
                DiagLog.Debug(task.Exception!, "Body Studio: a sample of a text could not be drawn");
        }
        if (running < Workers)
            foreach (var t in all.Values.Where(t => !t.Done && t.Making == null && now - t.Asked < 300).OrderByDescending(t => t.Order).Take(Workers - running).ToList())
                t.Making = Task.Run(() => Make(t.Draw, stop.Token));
        if (all.Count > MaxKept)
            foreach (var (key, t) in all.Where(t => t.Value.Making == null && now - t.Value.Asked > 2000).OrderBy(t => t.Value.Asked).Take(MaxKept / 5).ToList())
            {
                t.Wrap?.Dispose();
                all.Remove(key);
            }
    }

    private static async Task<IDalamudTextureWrap?> Make(Func<CancellationToken, Task<RgbaImage?>> draw, CancellationToken ct)
    {
        var img = await draw(ct).ConfigureAwait(false);
        return img == null ? null : await LazyPicture.Upload(img.Width, img.Height, img.Pixels, "SkinStudio text").ConfigureAwait(false);
    }

    /// <summary>Tries again those that failed, after what kept them from being drawn is gone.</summary>
    public void Retry()
    {
        foreach (var key in all.Where(t => t.Value.Done && t.Value.Wrap == null).Select(t => t.Key).ToList())
            all.Remove(key);
    }

    public void Dispose()
    {
        stop.Cancel();
        foreach (var t in all.Values)
        {
            t.Wrap?.Dispose();
            t.Making?.ContinueWith(m => m.Result?.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
        }
        all.Clear();
    }
}
