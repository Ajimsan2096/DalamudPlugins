using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>Undo and redo for the layer list: whole copies of the layers before each change (pictures are shared).</summary>
internal sealed class UndoStack
{
    private const int Limit = 100;
    private readonly List<List<Layer>> undo = new();
    private readonly List<List<Layer>> redo = new();

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    /// <summary>Call before changing the layers.</summary>
    public void Push(List<Layer> current)
    {
        undo.Add(Copy(current));
        if (undo.Count > Limit)
            undo.RemoveAt(0);
        redo.Clear();
    }

    public List<Layer>? Undo(List<Layer> current) => Step(undo, redo, current);

    public List<Layer>? Redo(List<Layer> current) => Step(redo, undo, current);

    private static List<Layer>? Step(List<List<Layer>> from, List<List<Layer>> to, List<Layer> current)
    {
        if (from.Count == 0)
            return null;
        var state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Copy(current));
        return Copy(state);
    }

    private static List<Layer> Copy(List<Layer> layers) => layers.Select(l => l.Snapshot()).ToList();
}
