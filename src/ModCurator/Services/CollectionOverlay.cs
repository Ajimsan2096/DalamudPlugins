using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ModCurator.Data;

namespace ModCurator;

/// <summary>
/// Shows another collection's mods on the pictures. Penumbra gives the fitting room the collection your character uses
/// (it treats it as you), and temporary collections can't hold mod settings, so instead the differences between the
/// two collections are set for now in your collection (Penumbra's temporary mod settings, locked with a key: nothing is
/// saved, and Penumbra forgets them when it restarts). They are removed when the pictures finish.
/// While they are set, your character uses them too if it is redrawn, and sync plugins may send them.
/// A few changes per frame, so a large collection never freezes the game.
/// </summary>
public sealed class CollectionOverlay
{
    /// <summary>Key that locks the temporary settings set here ("MCOV").</summary>
    private const int Key = 0x4D434F56;

    private readonly Plugin plugin;
    private readonly Queue<(bool Set, Guid Collection, ModOverride Item)> work = new();
    /// <summary>Settings set now: mod directory → (collection, settings).</summary>
    private readonly Dictionary<string, (Guid Collection, ModOverride Item)> applied = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Settings taken off for one design (its own mod associations, set by Glamourer instead), put back after it.</summary>
    private readonly Dictionary<string, (Guid Collection, ModOverride Item)> yielded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The collection shown now (null: your own, nothing set).</summary>
    public Guid? Target { get; private set; }
    public string TargetName { get; private set; } = string.Empty;
    /// <summary>The collection shown is the one linked to the design's folder (not your own put back): what a picture records.</summary>
    public Guid? Linked => linkedTarget ? Target : null;
    private bool linkedTarget;
    /// <summary>Settings Penumbra refused (another plugin holds that mod, or it is gone), and the first reason.</summary>
    public int Errors { get; private set; }
    public string? FirstError { get; private set; }
    public bool Working => work.Count > 0;
    /// <summary>Number of mod settings set for now.</summary>
    public int Count => applied.Count;

    public CollectionOverlay(Plugin plugin) => this.plugin = plugin;

    /// <summary>
    /// Makes the collection that the object at <paramref name="objectIndex"/> uses show <paramref name="target"/> (null:
    /// back to your own). The work is queued: call <see cref="Step"/> until it is done. Returns a line for the log, without
    /// the collections' names (often the character's).
    /// </summary>
    public string Show(Guid? target, string targetName, int objectIndex, bool linked = true)
    {
        if (target == Target)
        {
            linkedTarget = linked;
            return string.Empty;
        }
        linkedTarget = linked;
        foreach (var (dir, a) in applied)
            work.Enqueue((false, a.Collection, a.Item));
        applied.Clear();
        yielded.Clear();
        Target = null;
        TargetName = string.Empty;
        if (target is not { } wanted)
            return "Back to your own collection.";
        var current = plugin.Penumbra.ForObject(objectIndex);
        if (current is not { } c)
            return "Penumbra gave no collection for the character: the linked collection can't be shown.";
        Target = wanted;
        TargetName = targetName;
        if (c.Id == wanted)
            return "The character already uses the linked collection.";
        var overrides = CollectionDiff.Overrides(plugin.Penumbra.Settings(c.Id), plugin.Penumbra.Settings(wanted));
        foreach (var o in overrides)
        {
            work.Enqueue((true, c.Id, o));
            applied[o.Dir] = (c.Id, o);
        }
        return $"Showing the linked collection on the character's own: {overrides.Count(o => o.Enabled)} mods set as there, {overrides.Count(o => !o.Enabled)} turned off for now.";
    }

    /// <summary>
    /// Lets Glamourer set these mods for the next design (its mod associations): their settings from the linked
    /// collection are taken off until the next call, then put back.
    /// </summary>
    public void Yield(IEnumerable<string> dirs)
    {
        foreach (var (dir, a) in yielded)
        {
            work.Enqueue((true, a.Collection, a.Item));
            applied[dir] = a;
        }
        yielded.Clear();
        foreach (var dir in dirs)
        {
            if (!applied.Remove(dir, out var a))
                continue;
            yielded[dir] = a;
            work.Enqueue((false, a.Collection, a.Item));
        }
    }

    /// <summary>Does queued work for up to <paramref name="budgetMs"/> (at least one change). True when nothing is left.</summary>
    public bool Step(double budgetMs)
    {
        var watch = Stopwatch.StartNew();
        while (work.Count > 0)
        {
            var (set, collection, item) = work.Dequeue();
            try
            {
                var ec = set
                    ? plugin.Penumbra.SetTemporaryModSettings(collection, item.Dir, item.Enabled, item.Priority, item.Options, Key)
                    : plugin.Penumbra.RemoveTemporaryModSettings(collection, item.Dir, Key);
                if (set && ec is not (0 or 1))
                {
                    applied.Remove(item.Dir);
                    Errors++;
                    FirstError ??= $"{item.Dir} → {ec}";
                }
            }
            catch (Exception ex)
            {
                Errors++;
                FirstError ??= $"{item.Dir}: {ex.Message}";
            }
            if (watch.Elapsed.TotalMilliseconds >= budgetMs)
                break;
        }
        return work.Count == 0;
    }

    /// <summary>Removes every setting set here, now (when the pictures finish, are stopped or the plugin closes).</summary>
    public void Clear()
    {
        var removals = work.Where(w => !w.Set).Select(w => (w.Collection, w.Item.Dir))
            .Concat(applied.Values.Select(a => (a.Collection, a.Item.Dir)))
            .Concat(yielded.Values.Select(a => (a.Collection, a.Item.Dir)))
            .Distinct().ToList();
        work.Clear();
        applied.Clear();
        yielded.Clear();
        foreach (var (collection, dir) in removals)
        {
            try
            {
                plugin.Penumbra.RemoveTemporaryModSettings(collection, dir, Key);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "RemoveTemporaryModSettings failed");
            }
        }
        Target = null;
        TargetName = string.Empty;
        linkedTarget = false;
    }

    /// <summary>Starts a new run: forgets the errors of the last one.</summary>
    public void ResetErrors()
    {
        Errors = 0;
        FirstError = null;
    }
}
