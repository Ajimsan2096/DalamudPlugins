using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>
/// Takes the layers of another body to this one: each flat layer goes to the skin of the same part of the body, and is
/// marked because the other texture may be laid out in another way. A layer whose part is not here stays without a skin.
/// </summary>
public static class SkinRemap
{
    public static bool Apply(SavedBody? before, IReadOnlyList<SkinGroup> now, IReadOnlyCollection<Layer> layers, string? mainFace = null, string? sharedFace = null)
    {
        if (now.Count == 0)
            return false;
        var moved = false;
        foreach (var l in layers.Where(l => NoSkin(l, now)))
        {
            if (IsFacePaint(l.GroupKey))
            {
                if (now.FirstOrDefault(g => IsFacePaint(g.Key)) is { } paint)
                {
                    l.GroupKey = paint.Key;
                    moved = true;
                }
                continue;
            }
            if (FaceSides.Waits(l, now, mainFace, sharedFace))
                continue;
            if (Target(l.GroupKey, before?.Skins.FirstOrDefault(s => s.Key == l.GroupKey)?.Slots, now) is not { } target)
                continue;
            l.GroupKey = target.Key;
            // A material or a pattern over the whole skin has no place to look at.
            l.CheckPlace = l.Kind != LayerKind.Material && !l.Tiled;
            moved = true;
        }
        if (before is { Model.Length: > 0 } && SavedBody.ModelOf(now) is { Length: > 0 } model && !string.Equals(model, before.Model, StringComparison.OrdinalIgnoreCase))
            foreach (var l in layers.Where(l => l.Mode == PlacementMode.Projected))
                l.CheckPlace = true;
        return moved;
    }

    /// <summary>Whether a flat layer belongs to a skin the body doesn't have: it is not painted.</summary>
    public static bool NoSkin(Layer l, IReadOnlyList<SkinGroup> skins) => l.Mode == PlacementMode.Uv && skins.All(g => g.Key != l.GroupKey);

    /// <summary>Whether it has nowhere to go until its skin is chosen (a face paint's layer waits for one instead).</summary>
    public static bool Lost(Layer l, IReadOnlyList<SkinGroup> skins, string? mainFace = null, string? sharedFace = null) =>
        NoSkin(l, skins) && !IsFacePaint(l.GroupKey) && !FaceSides.Waits(l, skins, mainFace, sharedFace);

    private static SkinGroup? Target(string key, IReadOnlyCollection<BodySlot>? slots, IReadOnlyList<SkinGroup> now)
    {
        if (slots is not { Count: > 0 })
            slots = SlotsOf(key);
        var mouth = BodyLoader.IsMouth(key);
        return now.Where(g => !IsFacePaint(g.Key) && g.Slots.Intersect(slots).Any())
                  .Where(g => !g.IsFace || BodyLoader.IsMouth(g.Diffuse?.GamePath ?? g.Key) == mouth)
                  .MaxBy(g => g.Slots.Intersect(slots).Count());
    }

    /// <summary>The part of the body a texture is for, by its path: projects of earlier versions don't say it.</summary>
    private static BodySlot[] SlotsOf(string key)
    {
        if (key.Contains("/obj/face/", StringComparison.OrdinalIgnoreCase) || FaceSplit.IsSplit(key) || BodyLoader.IsMouth(key))
            return new[] { BodySlot.Face };
        return key.Contains("/obj/tail/", StringComparison.OrdinalIgnoreCase) || key.Contains("/obj/zear/", StringComparison.OrdinalIgnoreCase)
            ? new[] { BodySlot.Other } : new[] { BodySlot.Body };
    }

    private static bool IsFacePaint(string key) => key.StartsWith(FacePaintSkin.KeyPrefix, StringComparison.Ordinal);
}
