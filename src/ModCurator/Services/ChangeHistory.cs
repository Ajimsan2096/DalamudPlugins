using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace ModCurator;

/// <summary>What a change step did, so each kind can be undone on its own.</summary>
public enum ChangeKind
{
    Move,
    Rename,
    Disable,
    /// <summary>Glamourer design moved to another folder (Dir = design id, From/To = folders, Name = its name).</summary>
    DesignMove,
    /// <summary>Glamourer design renamed (Dir = design id, From/To = names).</summary>
    DesignRename,
    /// <summary>Mod association removed from a Glamourer design (Dir = design id, From = the association's JSON).</summary>
    DesignMods,
    /// <summary>Glamourer design deleted from the wardrobe (Dir = design id, Name = its full path, From = the copy of its JSON).</summary>
    DesignDelete,
}

/// <summary>One mod changed by a step: its old and new path in Penumbra's list, or the collection it was disabled in.</summary>
public sealed class ChangeItem
{
    public string Dir { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public Guid Collection { get; set; }
}

/// <summary>One batch of changes made by Mod Curator (one click of “Apply”).</summary>
public sealed class ChangeStep
{
    public ChangeKind Kind { get; set; }
    public DateTime Time { get; set; }
    public List<ChangeItem> Items { get; set; } = new();
}

/// <summary>
/// Everything Mod Curator changed, newest last, kept per kind (moves, renames, disables) so undoing one kind never
/// reverts another. Saved next to the configuration, so it survives reloading the plugin or restarting the game.
/// </summary>
public sealed class ChangeHistory
{
    /// <summary>Steps kept for each kind; older ones are dropped.</summary>
    public const int MaxStepsPerKind = 30;

    private readonly List<ChangeStep> steps = new();
    private readonly string file;

    public ChangeHistory(string file)
    {
        this.file = file;
        try
        {
            if (file.Length > 0 && File.Exists(file) && JsonConvert.DeserializeObject<List<ChangeStep>>(File.ReadAllText(file)) is { } saved)
                steps.AddRange(saved.Where(s => s.Items.Count > 0));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not read the undo history");
        }
    }

    /// <summary>Changes every time a step is added or removed, so windows know when to refresh.</summary>
    public int Version { get; private set; }

    public int Count(ChangeKind kind) => steps.Count(s => s.Kind == kind);

    public ChangeStep? Last(ChangeKind kind) => steps.LastOrDefault(s => s.Kind == kind);

    public void Push(ChangeKind kind, List<ChangeItem> items)
    {
        if (items.Count == 0)
            return;
        steps.Add(new ChangeStep { Kind = kind, Time = DateTime.Now, Items = items });
        while (Count(kind) > MaxStepsPerKind)
            steps.Remove(steps.First(s => s.Kind == kind));
        Changed();
    }

    /// <summary>Takes the newest step of a kind out of the history (to undo it).</summary>
    public ChangeStep? Pop(ChangeKind kind)
    {
        var last = Last(kind);
        if (last != null)
        {
            steps.Remove(last);
            Changed();
        }
        return last;
    }

    public void Clear()
    {
        steps.Clear();
        Changed();
    }

    private void Changed()
    {
        Version++;
        if (file.Length == 0)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, JsonConvert.SerializeObject(steps));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not save the undo history");
        }
    }

    /// <summary>Folder part of a path in Penumbra's list ("" for the root).</summary>
    public static string FolderOf(string path) => path.LastIndexOf('/') is var i and > 0 ? path[..i] : string.Empty;

    /// <summary>Name part of a path in Penumbra's list.</summary>
    public static string LeafOf(string path) => path.LastIndexOf('/') is var i and >= 0 ? path[(i + 1)..] : path;

    private static string Join(string folder, string leaf) => folder.Length == 0 ? leaf : $"{folder}/{leaf}";

    /// <summary>
    /// Where undoing an item puts the mod, given where it is now. Undoing a move only restores the folder (keeps a
    /// later rename) and undoing a rename only restores the name (keeps a later move).
    /// </summary>
    public static string UndoTarget(ChangeKind kind, ChangeItem item, string current) => kind switch
    {
        ChangeKind.Move => Join(FolderOf(item.From), LeafOf(current)),
        ChangeKind.Rename => Join(FolderOf(current), LeafOf(item.From)),
        _ => current,
    };
}
