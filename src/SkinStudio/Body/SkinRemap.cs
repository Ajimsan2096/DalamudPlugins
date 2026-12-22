using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>Keeps flat layers on a skin the body has after the body was read again or a project was opened.</summary>
public static class SkinRemap
{
    /// <summary>
    /// Layers placed on a skin that is no longer there go to the new skin with the most of the same body parts (the
    /// hands layer stays on the hands), else to the first skin. True when a layer moved.
    /// </summary>
    /// <param name="before">The skins the layers were placed on (null: unknown, they go to the first skin).</param>
    /// <param name="mainFace">The face's own skin now, and <paramref name="sharedFace"/> its key with both sides sharing the
    /// texture: layers of a face go to the face, moved to its layout by <see cref="FaceSides.Convert"/>.</param>
    public static bool Apply(IReadOnlyList<SkinGroup>? before, IReadOnlyList<SkinGroup> now, IEnumerable<Layer> layers, string? mainFace = null, string? sharedFace = null)
    {
        if (now.Count == 0)
            return false;
        var moved = false;
        var skins = now.Where(g => !g.Key.StartsWith(FacePaintSkin.KeyPrefix, System.StringComparison.Ordinal)).ToList();
        foreach (var l in layers.Where(l => l.Mode == PlacementMode.Uv && now.All(g => g.Key != l.GroupKey)))
        {
            // Face paint layers go to the face paint worn now (another number), or wait for one: never onto a skin.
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
