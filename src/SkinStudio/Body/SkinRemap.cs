using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Body;

public static class SkinRemap
{
    public static bool Apply(IReadOnlyList<SkinGroup>? before, IReadOnlyList<SkinGroup> now, IEnumerable<Layer> layers, string? mainFace = null, string? sharedFace = null)
    {
        if (now.Count == 0)
            return false;
        var moved = false;
        var skins = now.Where(g => !g.Key.StartsWith(FacePaintSkin.KeyPrefix, System.StringComparison.Ordinal)).ToList();
        foreach (var l in layers.Where(l => l.Mode == PlacementMode.Uv && now.All(g => g.Key != l.GroupKey)))
        {
            if (l.GroupKey.StartsWith(FacePaintSkin.KeyPrefix, System.StringComparison.Ordinal))
            {
                if (now.FirstOrDefault(g => g.Key.StartsWith(FacePaintSkin.KeyPrefix, System.StringComparison.Ordinal)) is { } paint)
                {
                    l.GroupKey = paint.Key;
                    moved = true;
                }
                continue;
            }
            if (skins.Count == 0 || FaceSides.Waits(l, now, mainFace, sharedFace))
                continue;
            var old = before?.FirstOrDefault(g => g.Key == l.GroupKey);
            var target = old == null ? null
                : skins.OrderByDescending(g => g.Slots.Intersect(old.Slots).Count()).FirstOrDefault(g => g.Slots.Intersect(old.Slots).Any());
            l.GroupKey = (target ?? skins[0]).Key;
            moved = true;
        }
        return moved;
    }
}
