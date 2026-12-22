using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class UndoStack
{
    private const int Limit = 100;
    private readonly List<List<Layer>> undo = new();
    private readonly List<List<Layer>> redo = new();
    private List<Layer>? pending;

    public const int MaxPaintedCopies = 12;

    public const long MaxPaintedBytes = 640L * 1024 * 1024;

    public bool CanUndo => undo.Count > 0 || pending != null;
    public bool CanRedo => redo.Count > 0;

    public void Push(List<Layer> current)
    {
        Settle(current);
        pending = Copy(current);
    }

    public List<Layer>? Undo(List<Layer> current)
    {
        Settle(current);
        while (undo.Count > 0 && Same(undo[^1], current))
            undo.RemoveAt(undo.Count - 1);
        return Step(undo, redo, current);
    }

    public List<Layer>? Redo(List<Layer> current)
    {
        Settle(current);
        return Step(redo, undo, current);
    }

    private void Settle(List<Layer> current)
    {
        if (pending == null)
            return;
        if (!Same(pending, current))
        {
            undo.Add(pending);
            if (undo.Count > Limit)
                undo.RemoveAt(0);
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

    private static long PaintedBytes(List<List<Layer>> steps) =>
        steps.SelectMany(s => s).Where(l => l.Painted && l.Image != null).Select(l => l.Image!).Distinct(ReferenceEqualityComparer.Instance)
             .Sum(i => (long)((DalamudPlugins.Shared.Textures.RgbaImage)i!).Pixels.Length);

    private static int PaintedCopies(List<List<Layer>> steps) =>
        steps.SelectMany(s => s).Where(l => l.Painted && l.Image != null).Select(l => l.Image!).Distinct(ReferenceEqualityComparer.Instance).Count();

    private static List<Layer> Copy(List<Layer> layers) => layers.Select(l => l.Snapshot()).ToList();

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
        }
        return string.Equals(JsonConvert.SerializeObject(a), JsonConvert.SerializeObject(b), StringComparison.Ordinal);
    }
}
