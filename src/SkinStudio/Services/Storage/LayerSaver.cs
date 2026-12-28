using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>Writes masks and paintings to disk in the background; only the latest state is written.</summary>
internal sealed class LayerSaver
{
    private readonly object gate = new();
    private readonly MaskStore masks;
    private readonly PaintStore paintings;
    private readonly StrokeQueue strokes;
    private List<Layer>? waiting;
    private Task task = Task.CompletedTask;

    public LayerSaver(MaskStore masks, PaintStore paintings, StrokeQueue strokes)
    {
        this.masks = masks;
        this.paintings = paintings;
        this.strokes = strokes;
    }

    public Task Done
    {
        get
        {
            lock (gate)
                return task;
        }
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
            using var time = Perf.Time(Job.Save);
            try
            {
                masks.Save(layers);
                paintings.Save(layers);
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: could not save the painted layers");
            }
        }).ConfigureAwait(false);
    }
}
