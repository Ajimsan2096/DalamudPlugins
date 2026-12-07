using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ModCurator.Fixes;

/// <summary>One change to a Glamourer design. Null fields are left as they are.</summary>
public sealed class DesignEdit
{
    public Guid Id;
    /// <summary>New folder ("" = root).</summary>
    public string? Folder;
    /// <summary>Name the design shows in its folder now (needed for the old sort_order.json format).</summary>
    public string Leaf = string.Empty;
    /// <summary>New name.</summary>
    public string? Name;
    /// <summary>Folder and name before the change, for the undo history.</summary>
    public string OldFolder = string.Empty;
    public string OldName = string.Empty;
    /// <summary>Mod associations to remove (matched by directory and name).</summary>
    public List<JObject> RemoveMods = new();
    /// <summary>The associations really removed, whole (settings included), filled by <see cref="DesignFiles.Modify"/> for the undo history.</summary>
    public List<JObject> Removed = new();
    /// <summary>Mod associations to add back (undo of a removal).</summary>
    public List<JObject> AddMods = new();

    /// <summary>Set when the edit was applied (or there was nothing to change), so only those go to the undo history.</summary>
    public bool Applied;

    public bool OnlyLiveChanges => Folder == null;
}

/// <summary>
/// Changes Glamourer's design files directly. Only used while Glamourer is not loaded: Glamourer reads them when it
/// starts and would overwrite changes made while it runs. Every file is copied to a backup folder first.
/// Works with both layouts: the folder inside each design (FileSystemFolder, Glamourer 1.6+) and the older
/// sort_order.json next to the designs.
/// </summary>
public static class DesignFiles
{
    public static string DesignFile(string glamourerDir, Guid id) => Path.Combine(glamourerDir, "designs", $"{id}.json");
    public static string SortOrderFile(string glamourerDir) => Path.Combine(glamourerDir, "sort_order.json");

    private static string Str(JObject o, string key) => o.GetValue(key, StringComparison.OrdinalIgnoreCase)?.ToString() ?? string.Empty;

    private static bool SameMod(JObject a, JObject b) =>
        Str(a, "Directory").Equals(Str(b, "Directory"), StringComparison.OrdinalIgnoreCase) && Str(a, "Name").Equals(Str(b, "Name"), StringComparison.Ordinal);

    /// <summary>Applies an edit to a design's JSON (the same JSON Glamourer saves). Returns false when nothing changed.</summary>
    public static bool Modify(JObject design, DesignEdit e)
    {
        var changed = false;
        if (e.Folder != null)
        {
            var now = Str(design, "FileSystemFolder");
            if (!now.Equals(e.Folder, StringComparison.Ordinal))
            {
                if (e.Folder.Length == 0)
                    design.Remove("FileSystemFolder");
                else
                    design["FileSystemFolder"] = e.Folder;
                changed = true;
            }
        }
        if (e.Name != null && !Str(design, "Name").Equals(e.Name, StringComparison.Ordinal))
        {
            // A sort name equal to the old name would keep showing the old name: drop it.
            if (Str(design, "SortOrderName").Equals(Str(design, "Name"), StringComparison.Ordinal))
                design.Remove("SortOrderName");
            design["Name"] = e.Name;
            changed = true;
        }
        if (e.RemoveMods.Count > 0 || e.AddMods.Count > 0)
        {
            var mods = design["Mods"] as JArray ?? new JArray();
            foreach (var m in mods.OfType<JObject>().Where(m => e.RemoveMods.Any(r => SameMod(m, r))).ToList())
            {
                e.Removed.Add((JObject)m.DeepClone());
                m.Remove();
                changed = true;
            }
            foreach (var add in e.AddMods.Where(a => !mods.OfType<JObject>().Any(m => SameMod(m, a))))
            {
                mods.Add(add.DeepClone());
                changed = true;
            }
            if (mods.Parent == null)
                design["Mods"] = mods;
        }
        return changed;
    }

    /// <summary>
    /// Applies edits to the files of a Glamourer that is not running. Returns how many designs changed and the first
    /// problem. <paramref name="backupDir"/> gets a copy of every file before it is changed.
    /// </summary>
    public static (int Done, string? Error) Apply(string glamourerDir, string backupDir, IReadOnlyList<DesignEdit> edits)
    {
        string? error = null;
        var done = 0;
        Directory.CreateDirectory(Path.Combine(backupDir, "designs"));

        var sortFile = SortOrderFile(glamourerDir);
        JObject? sortOrder = null;
        if (File.Exists(sortFile))
        {
            File.Copy(sortFile, Path.Combine(backupDir, "sort_order.json"), true);
            try
            {
                sortOrder = JObject.Parse(File.ReadAllText(sortFile));
            }
            catch (Exception ex)
            {
                return (0, $"sort_order.json: {ex.Message}");
            }
        }

        foreach (var e in edits)
        {
            var file = DesignFile(glamourerDir, e.Id);
            if (!File.Exists(file))
            {
                error ??= $"{e.Id}: design file not found";
                continue;
            }
            try
            {
                File.Copy(file, Path.Combine(backupDir, "designs", Path.GetFileName(file)), true);
                var json = JObject.Parse(File.ReadAllText(file));
                var oldName = Str(json, "Name");
                var changed = Modify(json, e);
                if (sortOrder != null && (e.Folder != null || e.Name != null))
                {
                    // Older Glamourer: the folder lives in sort_order.json as "Folder/Leaf".
                    // Assigning a token that already has a parent stores a copy: only set "Data" when it is new.
                    if (sortOrder["Data"] is not JObject data)
                        sortOrder["Data"] = data = new JObject();
                    var key = e.Id.ToString();
                    var current = data[key]?.ToString();
                    var folder = e.Folder ?? (current != null && current.LastIndexOf('/') is var i and > 0 ? current[..i] : string.Empty);
                    var leaf = e.Name != null && (e.Leaf.Length == 0 || e.Leaf == oldName) ? e.Name : e.Leaf.Length > 0 ? e.Leaf : Str(json, "Name");
                    var path = folder.Length == 0 ? leaf : $"{folder}/{leaf}";
                    if (current != path)
                    {
                        data[key] = path;
                        changed = true;
                    }
                }
                if (!changed)
                {
                    e.Applied = true;
                    continue;
                }
                WriteSafely(file, json.ToString(Formatting.Indented));
                e.Applied = true;
                done++;
            }
            catch (Exception ex)
            {
                error ??= $"{e.Id}: {ex.Message}";
            }
        }

        if (sortOrder != null)
            WriteSafely(sortFile, sortOrder.ToString(Formatting.Indented));
        return (done, error);
    }

    /// <summary>Writes to a temporary file first, so a failure never leaves half a design.</summary>
    private static void WriteSafely(string file, string text)
    {
        var tmp = file + ".mctmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, file, true);
    }
}
