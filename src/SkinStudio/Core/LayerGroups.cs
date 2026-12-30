using System;
using System.Collections.Generic;
using System.Linq;

namespace SkinStudio.Core;

public static class LayerGroups
{
    public sealed record Row(string? Key, List<Layer> Layers)
    {
        public bool IsGroup => Key != null;
    }

    public static string KeyOf(Layer l) => l.GroupId.Length > 0 ? l.GroupId : l.LinkId;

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

    public static List<Layer> Members(IEnumerable<Layer> layers, string key) =>
        key.Length == 0 ? new List<Layer>() : layers.Where(l => KeyOf(l) == key).ToList();

    public static bool PaintedTogether(IReadOnlyList<Layer> members) =>
        members.Count(l => l.LinkId.Length > 0 && l.LinkId == members[0].LinkId) >= 2;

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

    public static string NextName(IEnumerable<Layer> layers, string baseName)
    {
        var list = layers.ToList();
        var taken = Rows(list).Where(r => r.IsGroup).Select(r => NameOf(r.Layers)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
            if (!taken.Contains($"{baseName} {n}"))
                return $"{baseName} {n}";
    }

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

    public static void Join(Layer layer, IReadOnlyList<Layer> members)
    {
        if (members.Count == 0)
            return;
        var key = KeyOf(members[0]);
        if (layer.LinkId != key)
            layer.LinkId = string.Empty;
        layer.GroupId = key;
        layer.LinkName = NameOf(members);
    }

    public static void Leave(Layer layer)
    {
        layer.GroupId = string.Empty;
        layer.LinkId = string.Empty;
        layer.LinkName = string.Empty;
    }

    public static void Rename(IEnumerable<Layer> members, string name)
    {
        foreach (var l in members)
            l.LinkName = name;
    }

    public static void Ungroup(IEnumerable<Layer> members)
    {
        foreach (var l in members)
            Leave(l);
    }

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
