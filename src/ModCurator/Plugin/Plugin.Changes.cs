using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using ModCurator.Data;
using ModCurator.Fixes;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>Changes in Penumbra's mod list (move, rename, disable), applied gradually and recorded so they can be undone.</summary>
public sealed partial class Plugin
{
    /// <summary>
    /// Queues moves or renames in Penumbra's list (one undo step of that kind). Returns false if another batch is
    /// still running or there is nothing to change.
    /// </summary>
    public bool StartMoves(IEnumerable<(ModEntry Mod, string To)> moves, ChangeKind kind = ChangeKind.Move)
    {
        if (job != null)
            return false;
        // The preview may be older than the last change in Penumbra: read where each mod is now, so the step records
        // the real "before" and a mod deleted meanwhile is left out.
        var items = new List<(string, string, string, string)>();
        foreach (var (mod, to) in moves)
        {
            string? now;
            try
            {
                now = Penumbra.ModPath(mod.Dir, mod.Name);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "GetModPath failed");
                now = mod.Path;
            }
            if (now != null && !to.Equals(now, StringComparison.Ordinal))
                items.Add((mod.Dir, mod.Name, now, to));
        }
        if (items.Count == 0)
            return false;
        job = new MoveJob { Items = items, Kind = kind, IsUndo = false };
        return true;
    }

    /// <summary>Kind of the batch that finished last and whether it was an undo, for its message.</summary>
    public (ChangeKind Kind, bool IsUndo) LastMoves { get; private set; }

    public int UndoSteps(ChangeKind kind) => History.Count(kind);
    public int LastUndoSize(ChangeKind kind) => History.Last(kind)?.Items.Count ?? 0;

    /// <summary>Undoes the newest step of one kind. Disables are undone at once and return their result in <paramref name="result"/>.</summary>
    public bool Undo(ChangeKind kind, out (int Done, string? Error)? result)
    {
        result = null;
        if (job != null || Designs.Busy || History.Last(kind) == null)
            return false;
        if (kind == ChangeKind.DesignDelete)
        {
            result = Wardrobe.Restore(History.Last(kind)!, out var notRestored);
            if (result.Value.Done > 0 || result.Value.Error == null)
            {
                // Designs Glamourer refused stay in the history, to try again.
                History.Pop(kind);
                History.Push(kind, notRestored);
            }
            return true;
        }
        if (kind is ChangeKind.DesignMove or ChangeKind.DesignRename or ChangeKind.DesignMods)
        {
            var designs = Scanner.Latest?.Snapshot.Glamourer?.Designs.ToDictionary(d => d.Id);
            var edits = DesignHistory.UndoEdits(History.Last(kind)!, id => designs?.GetValueOrDefault(id));
            // The step leaves the history when the bridge has really undone it (it can wait for Glamourer, or be cancelled).
            return edits.Count > 0 && Designs.Start(edits, kind, true);
        }
        var step = History.Pop(kind)!;
        if (kind == ChangeKind.Disable)
        {
            result = SetEnabled(step.Items.Select(i => (i.Collection, i.Dir, i.Name)).ToList(), true, false, out var done);
            // What Penumbra refused stays in the history, so it can be tried again.
            var failed = step.Items.Where(i => !done.Any(d => d.Collection == i.Collection && d.Dir == i.Dir)).ToList();
            History.Push(kind, failed);
            return true;
        }
        // Where each mod is now: a later move or rename of the same mod is kept, only this step's part is reverted.
        var items = new List<(string, string, string, string)>();
        var source = new List<ChangeItem>();
        foreach (var it in Enumerable.Reverse(step.Items))
        {
            string current;
            try
            {
                current = Penumbra.ModPath(it.Dir, it.Name) ?? it.To;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "GetModPath failed");
                current = it.To;
            }
            var target = ChangeHistory.UndoTarget(kind, it, current);
            if (!target.Equals(current, StringComparison.Ordinal))
            {
                items.Add((it.Dir, it.Name, current, target));
                source.Add(it);
            }
        }
        if (items.Count == 0)
        {
            LastMoves = (kind, true);
            MovesFinished?.Invoke(0, null);
            return true;
        }
        job = new MoveJob { Items = items, Kind = kind, IsUndo = true, Source = source };
        return true;
    }

    private void ProcessMoves(IFramework framework)
    {
        Designs.Tick();
        if (job is not { } j)
            return;
        var start = Environment.TickCount64;
        // A few moves per frame and at most ~4 ms, so even hundreds of moves keep the game smooth.
        while (j.Next < j.Items.Count && Environment.TickCount64 - start < 4)
        {
            var (dir, name, from, to) = j.Items[j.Next++];
            int ec;
            try
            {
                ec = Penumbra.SetModPath(dir, name, to);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "SetModPath failed");
                j.Error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                if (j.Source != null)
                    j.Failed.AddRange(j.Source.Skip(j.Next - 1));
                j.Next = j.Items.Count;
                break;
            }
            if (ec == 0)
            {
                j.Moved++;
                j.Done.Add(new ChangeItem { Dir = dir, Name = name, From = from, To = to });
            }
            else
            {
                if (j.Source != null)
                    j.Failed.Add(j.Source[j.Next - 1]);
                j.Error ??= ec switch
                {
                    3 => TF("{0}: the mod no longer exists.", "{0}: el mod ya no existe.", name),
                    12 => TF("{0}: Penumbra could not move it to {1} (is there another mod with that name there?).",
                             "{0}: Penumbra no pudo moverlo a {1} (¿hay otro mod con ese nombre ahí?).", name, to),
                    _ => TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", name, ec),
                };
            }
        }
        if (j.Next < j.Items.Count)
            return;
        job = null;
        if (!j.IsUndo)
            History.Push(j.Kind, j.Done);
        else if (j.Failed.Count > 0)
        {
            // The step was taken out before undoing it: what could not be undone goes back, in its original order.
            j.Failed.Reverse();
            History.Push(j.Kind, j.Failed);
        }
        Scanner.Request(300);
        LastMoves = (j.Kind, j.IsUndo);
        MovesFinished?.Invoke(j.Moved, j.Error);
    }

    // ------------------------------------------------------------------ disable

    /// <summary>Disables mods in collections (one undo step). Returns how many changed and the first error.</summary>
    public (int Done, string? Error) Disable(IReadOnlyList<(Guid Collection, string Dir, string Name)> items) => SetEnabled(items, false, true, out _);

    private (int Done, string? Error) SetEnabled(IReadOnlyList<(Guid Collection, string Dir, string Name)> items, bool enabled, bool remember, out List<ChangeItem> done)
    {
        done = new List<ChangeItem>();
        string? error = null;
        foreach (var (coll, dir, name) in items)
        {
            try
            {
                var ec = Penumbra.SetEnabled(coll, dir, name, enabled);
                if (ec is 0 or 1)
                    done.Add(new ChangeItem { Collection = coll, Dir = dir, Name = name });
                else
                    error ??= TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", name, ec);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "TrySetMod failed");
                error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                break;
            }
        }
        if (remember)
            History.Push(ChangeKind.Disable, done);
        Scanner.Request(300);
        return (done.Count, error);
    }
}
