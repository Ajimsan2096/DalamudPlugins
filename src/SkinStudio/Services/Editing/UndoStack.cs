using System;
using System.Collections.Generic;
using System.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class UndoStack
{
    private const int Limit = 100;
    private sealed record Step(List<Layer> Layers, object? Tag);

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
        while (undo.Count > 0 && Same(undo[^1].Layers, current))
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
            undo.Add(pending);
            if (undo.Count > Limit)
                undo.RemoveAt(0);
            while (undo.Count > 1)
            {
                var copies = OldPictures(undo, current);
                if (copies.Count <= MaxPaintedCopies && copies.Sum(i => (long)i.Pixels.Length) + OldMasks(undo, current) <= MaxPaintedBytes)
                    break;
                undo.RemoveAt(0);
            }
            redo.Clear();
        }
        pending = null;
    }

    private List<Layer>? Go(List<Step> from, List<Step> to, List<Layer> current)
    {
        if (from.Count == 0)
            return null;
        var state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(new Step(Copy(current), Tag));
        Tag = state.Tag;
        var back = Copy(state.Layers);
        foreach (var l in back.Where(l => l.Text != null))
            l.Image = current.FirstOrDefault(c => c.Id == l.Id && c.TextKey == l.TextKey)?.Image;
        return back;
    }

    /// <summary>The painted pictures only the history keeps: those the project still shows cost nothing more.</summary>
    private static List<RgbaImage> OldPictures(List<Step> steps, List<Layer> current)
    {
        var used = current.Where(l => l.Image != null).Select(l => l.Image!).ToHashSet<RgbaImage>(ReferenceEqualityComparer.Instance);
        return steps.SelectMany(s => s.Layers).Where(l => l.Painted && l.Image != null && !used.Contains(l.Image)).Select(l => l.Image!)
                    .Distinct<RgbaImage>(ReferenceEqualityComparer.Instance).ToList();
    }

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
