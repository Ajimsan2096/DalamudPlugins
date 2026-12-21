using System;
using System.Collections.Generic;
using System.Linq;

namespace SkinStudio.Core;

/// <summary>
/// Groups of the layer list: each effect as one unit with its layers inside. A group is either a folder
/// (<see cref="Layer.GroupId"/>: made by a ready-made effect or by you, its layers painted each on its own) or the
/// layers painted together (<see cref="Layer.LinkId"/>: a scar's relief, colour and shine). One row in the list, one
/// name, copied, hidden and deleted together. No Dalamud, so it has tests.
/// </summary>
public static class LayerGroups
{
    /// <summary>One row of the layer list: a layer on its own, or a group with its layers.</summary>
    public sealed record Row(string? Key, List<Layer> Layers)
    {
        public bool IsGroup => Key != null;
    }

    /// <summary>The group a layer is in: its folder, else its link; empty when in none.</summary>
    public static string KeyOf(Layer l) => l.GroupId.Length > 0 ? l.GroupId : l.LinkId;

    /// <summary>
    /// The rows of a list of layers (in the order they are shown): a group takes the place of its first member and
    /// holds all its members of the list, in their order. A folder is a group even with one layer; a link with a
    /// single layer left in the list (and no folder) is a plain row.
    /// </summary>
    public static List<Row> Rows(IReadOnlyList<Layer> layers)
    {
        var byKey = layers.Where(l => KeyOf(l).Length > 0).GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.ToList());
        var done = new HashSet<string>();
        var rows = new List<Row>();
        foreach (var l in layers)
        {
            var key = KeyOf(l);
            if (key.Length == 0 || (byKey[key].Count < 2 && l.GroupId.Length == 0))
                rows.Add(new Row(null, new List<Layer> { l }));
            else if (done.Add(key))
                rows.Add(new Row(key, byKey[key]));
        }
        return rows;
    }

    /// <summary>The members of a group, in the order of <paramref name="layers"/>.</summary>
    public static List<Layer> Members(IEnumerable<Layer> layers, string key) =>
        key.Length == 0 ? new List<Layer>() : layers.Where(l => KeyOf(l) == key).ToList();

    /// <summary>True when the group's layers are painted together by one brush stroke (a scar).</summary>
    public static bool PaintedTogether(IReadOnlyList<Layer> members) =>
        members.Count(l => l.LinkId.Length > 0 && l.LinkId == members[0].LinkId) >= 2;

    /// <summary>
    /// A group's name: its <see cref="Layer.LinkName"/>, else what its members' names share before " · " ("Scar ·
    /// relief", "Scar · colour" → "Scar"), else the first member's name.
    /// </summary>
    public static string NameOf(IReadOnlyList<Layer> members)
    {
        if (members.Count == 0)
            return string.Empty;
        var named = members.FirstOrDefault(l => l.LinkName.Length > 0);
        if (named != null)
            return named.LinkName;
        static string Head(string name)
        {
            var at = name.IndexOf(" · ", StringComparison.Ordinal);
            return at > 0 ? name[..at] : name;
        }
        var heads = members.Select(l => Head(l.Name)).Distinct().ToList();
        return heads.Count == 1 ? heads[0] : members[0].Name;
    }

    /// <summary>
    /// A name for a new group that no group in <paramref name="layers"/> has yet: "Scar 1", "Scar 2"… (the first free number).
    /// </summary>
    public static string NextName(IEnumerable<Layer> layers, string baseName)
    {
        var list = layers.ToList();
        var taken = Rows(list).Where(r => r.IsGroup).Select(r => NameOf(r.Layers)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
            if (!taken.Contains($"{baseName} {n}"))
                return $"{baseName} {n}";
    }

    /// <summary>
    /// Puts layers in a new group (folder) named "<paramref name="baseName"/> N", the first free number among
    /// <paramref name="all"/>. Returns its key.
    /// </summary>
    public static string NewGroup(IEnumerable<Layer> all, IEnumerable<Layer> layers, string baseName)
    {
        var name = NextName(all, baseName);
        var key = Guid.NewGuid().ToString("N");
        foreach (var l in layers)
        {
            l.GroupId = key;
            l.LinkName = name;
        }
        return key;
    }

    /// <summary>Puts a layer in the group of <paramref name="members"/> (painted on its own, unless it already was linked to them).</summary>
    public static void Join(Layer layer, IReadOnlyList<Layer> members)
    {
        if (members.Count == 0)
            return;
        var key = KeyOf(members[0]);
        // Only sits in the group: painted together only with the layers it was already linked to.
        if (layer.LinkId != key)
            layer.LinkId = string.Empty;
        layer.GroupId = key;
        layer.LinkName = NameOf(members);
    }

    /// <summary>Takes one layer out of its group: on its own again (painted alone too).</summary>
    public static void Leave(Layer layer)
    {
        layer.GroupId = string.Empty;
        layer.LinkId = string.Empty;
        layer.LinkName = string.Empty;
    }

    /// <summary>Gives every member of a group the name <paramref name="name"/>.</summary>
    public static void Rename(IEnumerable<Layer> members, string name)
    {
        foreach (var l in members)
            l.LinkName = name;
    }

    /// <summary>Takes layers out of their group: each is on its own again (it keeps its own name).</summary>
    public static void Ungroup(IEnumerable<Layer> members)
    {
        foreach (var l in members)
            Leave(l);
    }

    /// <summary>
    /// Copies of layers as new layers (new ids), for pasting: layers that were in one group are in one new group
    /// (a new key, the same name), so the copy of a scar is painted on its own, not together with the original.
    /// The pictures and what was erased are shared until either is painted again (each stroke makes a new copy).
    /// </summary>
    public static List<Layer> Copy(IEnumerable<Layer> layers)
    {
        var keys = new Dictionary<string, string>();
        string Remap(string old)
        {
            if (old.Length == 0)
                return old;
            if (!keys.TryGetValue(old, out var key))
                keys[old] = key = Guid.NewGuid().ToString("N");
            return key;
        }
        var result = new List<Layer>();
        foreach (var l in layers)
        {
            var c = l.Clone();
            c.LinkId = Remap(l.LinkId);
            c.GroupId = Remap(l.GroupId);
            c.LinkName = c.LinkId.Length > 0 || c.GroupId.Length > 0 ? l.LinkName : string.Empty;
            result.Add(c);
        }
        return result;
    }
}
