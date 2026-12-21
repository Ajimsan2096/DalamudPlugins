using System;
using System.Collections.Generic;
using System.Linq;

namespace SkinStudio.Core;

/// <summary>
/// Layers painted together (<see cref="Layer.LinkId"/>: a scar's relief, colour and shine) shown and handled as one
/// group: one row in the list, one name, copied and deleted together. No Dalamud, so it has tests.
/// </summary>
public static class LayerGroups
{
    /// <summary>One row of the layer list: a layer on its own, or a group (two or more layers with the same link).</summary>
    public sealed record Row(string? Link, List<Layer> Layers)
    {
        public bool IsGroup => Link != null;
    }

    /// <summary>
    /// The rows of a list of layers (in the order they are shown): a group takes the place of its first member and
    /// holds all its members of the list, in their order. A link with a single layer in the list is a plain row.
    /// </summary>
    public static List<Row> Rows(IReadOnlyList<Layer> layers)
    {
        var counts = layers.Where(l => l.LinkId.Length > 0).GroupBy(l => l.LinkId).ToDictionary(g => g.Key, g => g.Count());
        var done = new HashSet<string>();
        var rows = new List<Row>();
        foreach (var l in layers)
        {
            if (l.LinkId.Length == 0 || counts[l.LinkId] < 2)
                rows.Add(new Row(null, new List<Layer> { l }));
            else if (done.Add(l.LinkId))
                rows.Add(new Row(l.LinkId, layers.Where(o => o.LinkId == l.LinkId).ToList()));
        }
        return rows;
    }

    /// <summary>The members of a group, in the order of <paramref name="layers"/>.</summary>
    public static List<Layer> Members(IEnumerable<Layer> layers, string link) =>
        link.Length == 0 ? new List<Layer>() : layers.Where(l => l.LinkId == link).ToList();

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

    /// <summary>Gives every member of a group the name <paramref name="name"/>.</summary>
    public static void Rename(IEnumerable<Layer> members, string name)
    {
        foreach (var l in members)
            l.LinkName = name;
    }

    /// <summary>Takes layers out of their group: each is painted on its own again (it keeps its own name).</summary>
    public static void Ungroup(IEnumerable<Layer> members)
    {
        foreach (var l in members)
        {
            l.LinkId = string.Empty;
            l.LinkName = string.Empty;
        }
    }

    /// <summary>
    /// Copies of layers as new layers (new ids), for pasting: layers that were in one group are in one new group
    /// (a new link, the same name), so the copy of a scar is painted on its own, not together with the original.
    /// The pictures and what was erased are shared until either is painted again (each stroke makes a new copy).
    /// </summary>
    public static List<Layer> Copy(IEnumerable<Layer> layers)
    {
        var links = new Dictionary<string, string>();
        var result = new List<Layer>();
        foreach (var l in layers)
        {
            var c = l.Clone();
            if (l.LinkId.Length > 0)
            {
                if (!links.TryGetValue(l.LinkId, out var link))
                    links[l.LinkId] = link = Guid.NewGuid().ToString("N");
                c.LinkId = link;
                c.LinkName = l.LinkName;
            }
            result.Add(c);
        }
        return result;
    }
}
