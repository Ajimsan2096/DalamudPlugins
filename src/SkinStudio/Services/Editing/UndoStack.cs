using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// Undo and redo for the layer list: whole copies of the layers before each change (pictures are shared).
/// <para>
/// A step is only kept once something really changed: <see cref="Push"/> remembers the state before a possible change
/// and the next push, undo or redo compares it with the layers as they are then. Clicking a layer (which calls Push in
/// case a drag follows) or pressing a button that changes nothing never leaves an empty step, and never throws away
/// what could be redone.
/// </para>
/// </summary>
internal sealed class UndoStack
{
    private const int Limit = 100;
    private readonly List<List<Layer>> undo = new();
    private readonly List<List<Layer>> redo = new();
    /// <summary>The state before the change in progress, not yet known to be a change.</summary>
    private List<Layer>? pending;

    public bool CanUndo => undo.Count > 0 || pending != null;
    public bool CanRedo => redo.Count > 0;

    /// <summary>Call before changing the layers.</summary>
    public void Push(List<Layer> current)
    {
        Settle(current);
        pending = Copy(current);
    }

    /// <summary>Forgets the state remembered by the last <see cref="Push"/> (the change it was for was cancelled).</summary>
    public void Discard() => pending = null;

    public List<Layer>? Undo(List<Layer> current)
    {
        Settle(current);
        // Steps that look like the layers now (e.g. a change that was undone by hand) are skipped.
        while (undo.Count > 0 && Same(undo[^1], current))
            undo.RemoveAt(undo.Count - 1);
        return Step(undo, redo, current);
    }

    public List<Layer>? Redo(List<Layer> current)
    {
        Settle(current);
        return Step(redo, undo, current);
    }

    /// <summary>Keeps the pending state as a step if the layers changed since it was taken.</summary>
    private void Settle(List<Layer> current)
    {
        if (pending == null)
            return;
        if (!Same(pending, current))
        {
            undo.Add(pending);
            if (undo.Count > Limit)
                undo.RemoveAt(0);
            // Each stroke on a painted picture keeps a whole copy of it (64 MB at 4096²): only the latest few are kept.
            while (undo.Count > 1 && (PaintedCopies(undo) > MaxPaintedCopies || PaintedBytes(undo) > MaxPaintedBytes))
                undo.RemoveAt(0);
            redo.Clear();
        }
        pending = null;
    }

    private static List<Layer>? Step(List<List<Layer>> from, List<List<Layer>> to, List<Layer> current)
    {
        if (from.Count == 0)
            return null;
        var state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Copy(current));
        return Copy(state);
    }

    /// <summary>Most copies of painted pictures the undo steps keep (older steps are forgotten).</summary>
    public const int MaxPaintedCopies = 12;

    /// <summary>Most memory the copies of painted pictures in the undo steps may take (older steps are forgotten).</summary>
    public const long MaxPaintedBytes = 400L * 1024 * 1024;

    private static long PaintedBytes(List<List<Layer>> steps) =>
        steps.SelectMany(s => s).Where(l => l.Painted && l.Image != null).Select(l => l.Image!).Distinct(ReferenceEqualityComparer.Instance)
             .Sum(i => (long)((DalamudPlugins.Shared.Textures.RgbaImage)i!).Pixels.Length);

    private static int PaintedCopies(List<List<Layer>> steps) =>
        steps.SelectMany(s => s).Where(l => l.Painted && l.Image != null).Select(l => l.Image!).Distinct(ReferenceEqualityComparer.Instance).Count();

    private static List<Layer> Copy(List<Layer> layers) => layers.Select(l => l.Snapshot()).ToList();

    /// <summary>
    /// Two states are the same when every setting matches and the layers share their masks. Pictures are compared by
    /// path: a picture that finished loading in between is not a change; pictures painted with the brush by copy.
    /// </summary>
    public static bool Same(IReadOnlyList<Layer> a, IReadOnlyList<Layer> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!ReferenceEquals(a[i].Mask, b[i].Mask) || (a[i].Mask?.Revision ?? 0) != (b[i].Mask?.Revision ?? 0))
                return false;
            // A picture painted with the brush gets a new copy per stroke.
            if (a[i].Painted && b[i].Painted && a[i].Image != null && b[i].Image != null && !ReferenceEquals(a[i].Image, b[i].Image))
                return false;
        }
        return string.Equals(JsonConvert.SerializeObject(a), JsonConvert.SerializeObject(b), StringComparison.Ordinal);
    }
}
