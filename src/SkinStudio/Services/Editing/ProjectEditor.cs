using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>What the editor tells the rest of the plugin after a change to the layers.</summary>
internal interface IProjectHost
{
    /// <summary>The layers changed while an edit goes on (a drag): paint again soon, nothing is written yet.</summary>
    void Repaint();

    /// <summary>An edit ended: write the project and paint again.</summary>
    void Save();

    /// <summary>Layers were swapped for other copies (undo, redo, opening a project): their pictures may need opening.</summary>
    void Reloaded();
}

/// <summary>
/// The one place the layer list changes: selection, every kind of edit and undo/redo. Windows and commands call it
/// instead of touching the list, so each change is undoable, painted again and saved the same way.
/// <para>
/// Three shapes of edit: <see cref="Edit"/> for a single change (a button); <see cref="Begin"/> … <see cref="Live"/>
/// … <see cref="End"/> for a drag or a slider (one undo step, written once at the end); and <see cref="Burst"/> for
/// edits that come in quick taps (mouse wheel, arrow keys), merged into one step and written once they stop.
/// </para>
/// </summary>
internal sealed class ProjectEditor
{
    /// <summary>How long a burst of taps keeps adding to the same undo step.</summary>
    public static readonly TimeSpan BurstGap = TimeSpan.FromSeconds(0.8);

    private readonly List<Layer> layers;
    private readonly IProjectHost host;
    private readonly UndoStack history = new();
    private readonly Func<DateTime> clock;
    private DateTime lastBurst = DateTime.MinValue;
    private bool burstUnsaved;

    public ProjectEditor(List<Layer> layers, IProjectHost host, Func<DateTime>? clock = null)
    {
        this.layers = layers;
        this.host = host;
        this.clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>The layers, bottom first. Read-only: change them through the editor.</summary>
    public IReadOnlyList<Layer> Layers => layers;

    public Guid? SelectedId { get; set; }

    public Layer? Selected
    {
        get => SelectedId is { } id ? layers.FirstOrDefault(l => l.Id == id) : null;
        set => SelectedId = value?.Id;
    }

    public Layer? Find(Guid id) => layers.FirstOrDefault(l => l.Id == id);

    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo;

    // ------------------------------------------------------------------ edit shapes

    /// <summary>Remembers the layers before a change, so it can be undone (kept only if something really changes).</summary>
    public void Begin() => history.Push(layers);

    /// <summary>The change in progress moved on: paint again soon.</summary>
    public void Live() => host.Repaint();

    /// <summary>The change in progress ended: write it.</summary>
    public void End() => host.Save();

    /// <summary>One change, undoable and saved.</summary>
    public void Edit(Action change)
    {
        Begin();
        change();
        End();
    }

    /// <summary>A change made of quick taps (wheel, arrows): one undo step per burst, written once the taps stop.</summary>
    public void Burst(Action change)
    {
        var now = clock();
        if (now - lastBurst > BurstGap)
            Begin();
        lastBurst = now;
        change();
        burstUnsaved = true;
        host.Repaint();
    }

    /// <summary>Call every frame: writes a burst that has stopped.</summary>
    public void Tick()
    {
        if (burstUnsaved && clock() - lastBurst > BurstGap)
        {
            burstUnsaved = false;
            host.Save();
        }
    }

    // ------------------------------------------------------------------ list changes

    /// <summary>Adds layers on top and selects the last one.</summary>
    public void Add(IEnumerable<Layer> added)
    {
        Begin();
        foreach (var l in added)
        {
            layers.Add(l);
            SelectedId = l.Id;
        }
        End();
    }

    public void Add(Layer layer) => Add(new[] { layer });

    /// <summary>Takes <paramref name="removed"/> out and adds <paramref name="added"/> on top, as one undo step.</summary>
    public void Swap(IEnumerable<Layer> removed, IEnumerable<Layer> added)
    {
        Begin();
        foreach (var l in removed.ToList())
            layers.Remove(l);
        foreach (var l in added)
        {
            layers.Add(l);
            SelectedId = l.Id;
        }
        End();
    }

    public void Delete(Layer layer)
    {
        Begin();
        layers.Remove(layer);
        if (SelectedId == layer.Id)
            SelectedId = null;
        End();
    }

    /// <summary>A copy just above, a little to the side so both can be seen, and selected.</summary>
    public Layer Duplicate(Layer layer, string nameSuffix)
    {
        Begin();
        var copy = layer.Clone();
        copy.Name = layer.Name.Length > 0 ? layer.Name + nameSuffix : layer.Name;
        if (layer.Mode == PlacementMode.Uv)
            copy.Center += new Vector2(0.03f, 0.03f);
        else
        {
            var c = Projection.WorldCorners(layer);
            copy.Origin += (c[1] - c[0]) * 0.25f;
        }
        var at = layers.IndexOf(layer);
        layers.Insert(at < 0 ? layers.Count : at + 1, copy);
        SelectedId = copy.Id;
        End();
        return copy;
    }

    /// <summary>Adds <paramref name="added"/> just above <paramref name="layer"/> (on top if it is not in the list) and selects it.</summary>
    public void InsertAbove(Layer layer, Layer added)
    {
        Begin();
        var at = layers.IndexOf(layer);
        layers.Insert(at < 0 ? layers.Count : at + 1, added);
        SelectedId = added.Id;
        End();
    }

    /// <summary>Takes several layers out at once (one undo step).</summary>
    public void DeleteAll(IEnumerable<Layer> removed)
    {
        var list = removed.Where(layers.Contains).ToList();
        if (list.Count == 0)
            return;
        Begin();
        foreach (var l in list)
        {
            layers.Remove(l);
            if (SelectedId == l.Id)
                SelectedId = null;
        }
        End();
    }

    /// <summary>Puts <paramref name="moving"/> where <paramref name="target"/> is (dropped on it in the list).</summary>
    /// <param name="also">Another change made in the same undo step (putting it in a group).</param>
    public void MoveOnto(Layer moving, Layer target, Action? also = null)
    {
        if (!layers.Contains(moving) || !layers.Contains(target))
            return;
        if (moving == target && also == null)
            return;
        Begin();
        if (moving != target)
        {
            var to = layers.IndexOf(target);
            layers.Remove(moving);
            layers.Insert(Math.Clamp(to, 0, layers.Count), moving);
        }
        also?.Invoke();
        SelectedId = moving.Id;
        End();
    }

    /// <summary>Moves a layer one step up (towards the top, +1) or down (−1).</summary>
    public void Shift(Layer layer, int by)
    {
        var at = layers.IndexOf(layer);
        var to = Math.Clamp(at + by, 0, layers.Count - 1);
        if (at < 0 || to == at)
            return;
        Edit(() =>
        {
            layers.RemoveAt(at);
            layers.Insert(to, layer);
        });
    }

    /// <summary>Swaps a layer for an edited copy of it (worked out on the side, kept only if it succeeded).</summary>
    public void Replace(Layer layer, Layer with)
    {
        var at = layers.IndexOf(layer);
        if (at < 0)
            return;
        Edit(() => layers[at] = with);
    }

    public int IndexOf(Layer layer) => layers.IndexOf(layer);

    /// <summary>All layers replaced (a new or opened project); undoable.</summary>
    public void ReplaceAll(IEnumerable<Layer> with)
    {
        Begin();
        layers.Clear();
        layers.AddRange(with);
        SelectedId = layers.LastOrDefault()?.Id;
        host.Reloaded();
        End();
    }

    /// <summary>Shows or hides every layer at once.</summary>
    public void SetAllVisible(bool visible) => Edit(() =>
    {
        foreach (var l in layers)
            l.Visible = visible;
    });

    // ------------------------------------------------------------------ history

    public bool Undo() => Restore(history.Undo(layers));

    public bool Redo() => Restore(history.Redo(layers));

    private bool Restore(List<Layer>? state)
    {
        if (state == null)
            return false;
        layers.Clear();
        layers.AddRange(state);
        if (SelectedId is { } id && layers.All(l => l.Id != id))
            SelectedId = null;
        burstUnsaved = false;
        host.Reloaded();
        host.Save();
        return true;
    }
}
