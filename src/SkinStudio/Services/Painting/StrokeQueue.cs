using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>Paints the brush strokes in order, away from the game's thread.</summary>
internal sealed class StrokeQueue
{
    private readonly object gate = new();
    private readonly List<(RgbaImage From, Task<RgbaImage> Copy)> spares = new();
    private Task tail = Task.CompletedTask;

    public Task Done
    {
        get
        {
            lock (gate)
                return tail;
        }
    }

    public void Run(Action work) => Run(() =>
    {
        work();
        return true;
    });

    private Task<T> Run<T>(Func<T> work)
    {
        lock (gate)
        {
            var next = tail.ContinueWith(_ =>
            {
                using var time = Perf.Time(Job.Strokes);
                return work();
            }, TaskScheduler.Default);
            tail = next.ContinueWith(t =>
            {
                if (t.Exception is { } ex)
                    DiagLog.Warning(ex, "Body Studio: a stroke could not be painted");
            }, TaskScheduler.Default);
            return next;
        }
    }

    /// <summary>What the copies made ahead take.</summary>
    public long SpareBytes => spares.Sum(s => (long)s.From.Pixels.Length);

    public void Wait() => Done.Wait();

    /// <summary>Copies the pictures about to be painted, so that starting a stroke doesn't have to.</summary>
    public void Prepare(IReadOnlyCollection<RgbaImage> pictures)
    {
        spares.RemoveAll(s => !pictures.Contains(s.From));
        foreach (var p in pictures)
            if (spares.All(s => s.From != p))
                spares.Add((p, Run(() => PaintCanvas.Copy(p))));
    }

    public RgbaImage Take(RgbaImage picture)
    {
        var i = spares.FindIndex(s => s.From == picture);
        if (i < 0)
            return PaintCanvas.Copy(picture);
        var copy = spares[i].Copy;
        spares.RemoveAt(i);
        try
        {
            return copy.Result;
        }
        catch (AggregateException)
        {
            // Said when it failed; without it the stroke only starts a little later.
            return PaintCanvas.Copy(picture);
        }
    }
}
