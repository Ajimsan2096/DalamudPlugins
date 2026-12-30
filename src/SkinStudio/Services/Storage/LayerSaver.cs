using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// Writes masks and paintings to disk in the background; only the latest state is written. A painting takes up to 64 MB, whatever the
/// size of the stroke, so they wait for a pause: written after each stroke, they were gigabytes in minutes.
/// </summary>
internal sealed class LayerSaver
{
    private readonly object gate = new();
    private readonly object writing = new();
    private readonly MaskStore masks;
    private readonly PaintStore paintings;
    private readonly StrokeQueue strokes;
    private readonly TimeSpan pause, most;
    private List<Layer>? waiting;
    private Task task = Task.CompletedTask;

    private readonly Timer timer;
    private List<Layer>? later;
    private long since;

    /// <param name="pause">How long nothing has to change before the paintings are written.</param>
    /// <param name="most">How long they wait at most.</param>
    public LayerSaver(MaskStore masks, PaintStore paintings, StrokeQueue strokes, TimeSpan? pause = null, TimeSpan? most = null)
    {
        this.masks = masks;
        this.paintings = paintings;
        this.strokes = strokes;
        this.pause = pause ?? TimeSpan.FromSeconds(6);
        this.most = most ?? TimeSpan.FromSeconds(45);
        timer = new Timer(_ => WriteLater());
    }

    /// <summary>Writes what was waiting for a pause. The task ends when everything is on disk.</summary>
    public Task Flush()
    {
        Task before;
        lock (gate)
            before = task;
        return Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            WriteLater();
        });
    }

    public void Save(IEnumerable<Layer> layers)
    {
        var copy = layers.Select(l => l.Snapshot()).ToList();
        lock (gate)
        {
            var running = waiting != null;
            waiting = copy;
            if (!running)
                task = Next(task);
        }
    }

    private async Task Next(Task before)
    {
        await before.ConfigureAwait(false);
        await strokes.Done.ConfigureAwait(false);
        List<Layer>? layers;
        lock (gate)
            (layers, waiting) = (waiting, null);
        if (layers == null)
            return;
        // These layers may be newer than the strokes waited for above: theirs have to be painted too.
        await strokes.Done.ConfigureAwait(false);
        await Task.Run(() =>
        {
            Write(() =>
            {
                masks.Save(layers);
                paintings.Save(layers, true);
            });
            lock (gate)
            {
                if (later == null)
                    since = Environment.TickCount64;
                later = layers;
                var left = most - TimeSpan.FromMilliseconds(Environment.TickCount64 - since);
                timer.Change(left < TimeSpan.Zero ? TimeSpan.Zero : left < pause ? left : pause, Timeout.InfiniteTimeSpan);
            }
        }).ConfigureAwait(false);
    }

    private void WriteLater() => Write(() =>
    {
        List<Layer>? layers;
        lock (gate)
            (layers, later) = (later, null);
        if (layers != null)
            paintings.Save(layers);
    });

    private void Write(Action work)
    {
        lock (writing)
        {
            using var time = Perf.Time(Job.Save);
            try
            {
                work();
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: could not save the painted layers");
            }
        }
    }
}
