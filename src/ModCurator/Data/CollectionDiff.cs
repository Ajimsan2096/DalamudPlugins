using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Ipc;

namespace ModCurator.Data;

/// <summary>One mod's settings to set for now so a collection behaves like another one.</summary>
public sealed record ModOverride(string Dir, bool Enabled, int Priority, Dictionary<string, List<string>> Options);

/// <summary>
/// What to change, for now, in the collection your character uses so that it shows another collection's mods: every
/// mod enabled there with its priority and options, and every mod enabled here but not there turned off. Mods already
/// set the same way are left alone, so only the differences are touched.
/// </summary>
public static class CollectionDiff
{
    public static List<ModOverride> Overrides(IReadOnlyDictionary<string, ModSetting> current, IReadOnlyDictionary<string, ModSetting> wanted)
    {
        var result = new List<ModOverride>();
        foreach (var (dir, w) in wanted)
        {
            if (!w.Enabled)
                continue;
            if (current.TryGetValue(dir, out var c) && c.Enabled && c.Priority == w.Priority && SameOptions(c.Options, w.Options))
                continue;
            result.Add(new ModOverride(dir, true, w.Priority, Copy(w.Options)));
        }
        foreach (var (dir, c) in current)
        {
            if (!c.Enabled || wanted.TryGetValue(dir, out var w) && w.Enabled)
                continue;
            result.Add(new ModOverride(dir, false, c.Priority, new Dictionary<string, List<string>>(StringComparer.Ordinal)));
        }
        result.Sort((a, b) => string.Compare(a.Dir, b.Dir, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static Dictionary<string, List<string>> Copy(Dictionary<string, List<string>> options) =>
        options.ToDictionary(o => o.Key, o => o.Value.ToList(), StringComparer.Ordinal);

    private static bool SameOptions(Dictionary<string, List<string>> a, Dictionary<string, List<string>> b)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var (group, chosen) in a)
            if (!b.TryGetValue(group, out var other) || !chosen.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(other.OrderBy(x => x, StringComparer.Ordinal)))
                return false;
        return true;
    }
}
