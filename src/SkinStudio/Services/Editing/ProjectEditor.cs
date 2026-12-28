using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>The mod the layers are saved as: its name, and the folder it was last saved in.</summary>
internal readonly record struct ProjectName(string Name, string Folder);

internal interface IProjectHost
{
    ProjectName Project { get => default; set { } }

    void Repaint();

    void Save();

    void Reloaded();

    /// <summary>Finishes what is still being painted, before the layers are copied or replaced.</summary>
    void Settle() { }
}

internal sealed class ProjectEditor
{
    public static readonly TimeSpan BurstGap = TimeSpan.FromSeconds(0.8);

    private readonly List<Layer> layers;
    private readonly IProjectHost host;
    private readonly UndoStack history = new();
    private readonly Func<DateTime> clock;
    private DateTime lastBurst = DateTime.MinValue;
    private Guid? burstLayer;
    private bool burstUnsaved;

    private sealed class Opened
    {
        public ProjectName Name;
    }

    private Opened opened = new();

    public ProjectEditor(List<Layer> layers, IProjectHost host, Func<DateTime>? clock = null)
    {
        this.layers = layers;
        this.host = host;
        this.clock = clock ?? (() => DateTime.UtcNow);
        history.Tag = opened;
    }

    public IReadOnlyList<Layer> Layers => layers;

    public Guid? SelectedId { get; set; }

    public Layer? Selected
    {
        get => SelectedId is { } id ? layers.FirstOrDefault(l => l.Id == id) : null;
        set => SelectedId = value?.Id;
    }

    public Layer? Find(Guid id) => layers.FirstOrDefault(l => l.Id == id);

    /// <summary>What the pictures and masks only the undo history has take in memory.</summary>
    public long HistoryBytes => history.Bytes(layers);

    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo(layers);

    public void Begin()
    {
        host.Settle();
        history.Push(layers);
        lastBurst = DateTime.MinValue;
    }

    public void Live() => host.Repaint();

    public void End() => host.Save();

    public void Edit(Action change)
    {
        Begin();
        change();
        End();
    }

    public void Burst(Action change)
    {
        var now = clock();
        if (now - lastBurst > BurstGap || burstLayer != SelectedId)
            Begin();
        lastBurst = now;
        burstLayer = SelectedId;
        change();
        burstUnsaved = true;
        host.Repaint();
    }

    public void Tick()
    {
        if (burstUnsaved && clock() - lastBurst > BurstGap)
        {
            burstUnsaved = false;
            host.Save();
        }
    }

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

    /// <summary>Adds layers under all the others.</summary>
    public void AddBelow(IReadOnlyList<Layer> added)
    {
        if (added.Count == 0)
            return;
        Begin();
        layers.InsertRange(0, added);
        SelectedId = added[^1].Id;
        End();
    }

    public void Add(Layer layer) => Add(new[] { layer });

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

    public Layer Duplicate(Layer layer, string nameSuffix)
    {
        Begin();
        var copy = layer.Clone();
        copy.Name = layer.Name.Length > 0 ? layer.Name + nameSuffix : layer.Name;
        if (layer.Mode == PlacementMode.Uv && !layer.Fixed)
            copy.Center += new Vector2(0.03f, 0.03f);
        else if (layer.Mode == PlacementMode.Projected)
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

    public void InsertAbove(Layer layer, Layer added)
    {
        Begin();
        var at = layers.IndexOf(layer);
        layers.Insert(at < 0 ? layers.Count : at + 1, added);
        SelectedId = added.Id;
        End();
    }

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

    public void Replace(Layer layer, Layer with)
    {
        var at = layers.IndexOf(layer);
        if (at < 0)
            return;
        Edit(() => layers[at] = with);
    }

    /// <summary>Puts other layers where some are, all in one step to undo.</summary>
    public void Exchange(IReadOnlyList<(Guid Id, IReadOnlyList<Layer> Into)> with)
    {
        if (with.Count == 0)
            return;
        Edit(() =>
        {
            foreach (var (id, into) in with)
                if (layers.FindIndex(l => l.Id == id) is var at && at >= 0)
                {
                    layers.RemoveAt(at);
                    layers.InsertRange(at, into);
                }
        });
    }

    public int IndexOf(Layer layer) => layers.IndexOf(layer);

    /// <summary>Opens another project. Undoing it brings back the layers and the mod they are saved as.</summary>
    public void ReplaceAll(IEnumerable<Layer> with, ProjectName? project = null)
    {
        Begin();
        if (project is { } name)
            Switch(new Opened { Name = name });
        layers.Clear();
        layers.AddRange(with);
        SelectedId = layers.LastOrDefault()?.Id;
        host.Reloaded();
        End();
    }

    private void Switch(Opened to)
    {
        if (ReferenceEquals(to, opened))
            return;
        opened.Name = host.Project;
        history.Tag = opened = to;
        host.Project = to.Name;
    }

    public void SetAllVisible(bool visible) => Edit(() =>
    {
        foreach (var l in layers)
            l.Visible = visible;
    });

    public bool Undo()
    {
        host.Settle();
        return Restore(history.Undo(layers));
    }

    public bool Redo()
    {
        host.Settle();
        return Restore(history.Redo(layers));
    }

    private bool Restore(List<Layer>? state)
    {
        if (state == null)
            return false;
        layers.Clear();
        layers.AddRange(state);
        if (SelectedId is { } id && layers.All(l => l.Id != id))
            SelectedId = null;
        if (history.Tag is Opened was)
            Switch(was);
        lastBurst = DateTime.MinValue;
        burstUnsaved = false;
        host.Reloaded();
        host.Save();
        return true;
    }
}
