using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class UndoStack
{
    private const int Limit = 100;
    /// <summary>How many steps have their pictures ready, not to wait for them when undoing.</summary>
    private const int Near = 2;

    /// <summary>A state of the layers. Once in the history, the painted pictures are not in its layers but in <see cref="Pictures"/>.</summary>
    private sealed record Step(List<Layer> Layers, object? Tag)
    {
        public Dictionary<Guid, PackedPicture> Pictures { get; } = new();
    }

    private Task packing = Task.CompletedTask;

    private readonly List<Step> undo = new();
    private readonly List<Step> redo = new();
    private Step? pending;

    /// <summary>What the current layers belong to. It is kept with every step and comes back with it.</summary>
    public object? Tag { get; set; }

    public const int MaxPaintedCopies = 12;

    public const long MaxPaintedBytes = 640L * 1024 * 1024;

    public bool CanUndo => undo.Count > 0 || pending != null;

    /// <summary>False as soon as something changed after undoing: that change is what the next step keeps.</summary>
    public bool CanRedo(List<Layer> current) => redo.Count > 0 && (pending == null || Same(pending.Layers, current));

    public void Push(List<Layer> current)
    {
        Settle(current);
        pending = new Step(Copy(current), Tag);
    }

    public List<Layer>? Undo(List<Layer> current)
    {
        Settle(current);
        while (undo.Count > 0 && Same(undo[^1], current))
            undo.RemoveAt(undo.Count - 1);
        return Go(undo, redo, current);
    }

    public List<Layer>? Redo(List<Layer> current)
    {
        Settle(current);
        return Go(redo, undo, current);
    }

    private void Settle(List<Layer> current)
    {
        if (pending == null)
            return;
        if (!Same(pending.Layers, current))
        {
            undo.Add(Stored(pending));
            if (undo.Count > Limit)
                undo.RemoveAt(0);
            while (undo.Count > 1)
            {
                var copies = OldPictures(undo, current);
                if (copies.Count <= MaxPaintedCopies && copies.Sum(i => i.Bytes) + OldMasks(undo, current) <= MaxPaintedBytes)
                    break;
                undo.RemoveAt(0);
            }
            redo.Clear();
            Pack();
        }
        pending = null;
    }

    private List<Layer>? Go(List<Step> from, List<Step> to, List<Layer> current)
    {
        if (from.Count == 0)
            return null;
        var state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Stored(new Step(Copy(current), Tag)));
        Tag = state.Tag;
        var back = Copy(state.Layers);
        foreach (var l in back)
            if (state.Pictures.TryGetValue(l.Id, out var picture))
                l.Image = picture.Open();
        Pack();
        foreach (var l in back.Where(l => l.Text != null))
            l.Image = current.FirstOrDefault(c => c.Id == l.Id && c.TextKey == l.TextKey)?.Image;
        return back;
    }

    /// <summary>The painted pictures only the history keeps: those the project still shows cost nothing more.</summary>
    private static List<PackedPicture> OldPictures(List<Step> steps, List<Layer> current) =>
        steps.SelectMany(s => s.Pictures.Values).Distinct().Where(p => !current.Any(l => l.Image != null && p.Is(l.Image))).ToList();

    private static Step Stored(Step step)
    {
        foreach (var l in step.Layers)
            if (l.Painted && l.Image is { } image && step.Pictures.TryAdd(l.Id, PackedPicture.Of(image)))
                l.Image = null;
        return step;
    }

    /// <summary>Makes the pictures of the history small, in the background, except those of the nearest steps.</summary>
    private void Pack()
    {
        var work = new List<(PackedPicture Picture, PackedPicture? Before, bool Near)>();
        var near = undo.TakeLast(Near).Concat(redo.TakeLast(Near)).SelectMany(s => s.Pictures.Values).ToHashSet();
        foreach (var steps in new[] { undo, redo })
        {
            var last = new Dictionary<Guid, PackedPicture>();
            foreach (var (id, picture) in steps.SelectMany(s => s.Pictures))
            {
                work.Add((picture, last.GetValueOrDefault(id), near.Contains(picture)));
                last[id] = picture;
            }
        }
        packing = packing.ContinueWith(_ =>
        {
            foreach (var (picture, before, ready) in work)
                picture.Pack(before, ready);
        }, TaskScheduler.Default);
    }

    /// <summary>What the pictures of the history take now.</summary>
    public long Bytes(List<Layer> current) => OldPictures(undo, current).Concat(OldPictures(redo, current)).Distinct().Sum(p => p.Bytes) + OldMasks(undo, current) + OldMasks(redo, current);

    public int Steps => undo.Count;

    internal void WaitForPacking() => packing.Wait();

    /// <summary>What the masks only the history keeps take.</summary>
    private static long OldMasks(List<Step> steps, List<Layer> current)
    {
        var seen = current.Where(l => l.Mask != null).Select(l => l.Mask!).ToHashSet<LayerMask>(ReferenceEqualityComparer.Instance);
        return steps.SelectMany(s => s.Layers).Where(l => l.Mask != null && seen.Add(l.Mask)).Sum(l => (long)l.Mask!.Alpha.Length);
    }

    private static List<Layer> Copy(List<Layer> layers) => layers.Select(Copy).ToList();

    /// <summary>The picture of a text is in a file or can be drawn again: keeping it for every change of it would fill the memory.</summary>
    private static Layer Copy(Layer layer)
    {
        var copy = layer.Snapshot();
        if (copy.Text != null)
            copy.Image = null;
        return copy;
    }

    private static bool Same(Step step, List<Layer> current)
    {
        if (step.Layers.Count != current.Count)
            return false;
        for (var i = 0; i < current.Count; i++)
            if (current[i].Painted && current[i].Image is { } image && step.Pictures.TryGetValue(step.Layers[i].Id, out var picture) && !picture.Is(image))
                return false;
        return Same(step.Layers, current);
    }

    public static bool Same(IReadOnlyList<Layer> a, IReadOnlyList<Layer> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!ReferenceEquals(a[i].Mask, b[i].Mask) || (a[i].Mask?.Revision ?? 0) != (b[i].Mask?.Revision ?? 0))
                return false;
            if (a[i].Painted && b[i].Painted && a[i].Image != null && b[i].Image != null && !ReferenceEquals(a[i].Image, b[i].Image))
                return false;
            if (!LayerLook.Stored(a[i], b[i]))
                return false;
        }
        return true;
    }
}
