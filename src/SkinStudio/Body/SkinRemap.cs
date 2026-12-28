using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>
/// Takes the layers of another body to this one: each flat layer goes to the skin of the same part of the body. When that
/// one is laid out in another way, or that is not known, the layer is marked: its place is still that of the other body
/// (<see cref="Layer.From"/>) until <see cref="BodyMove"/> brings it. A layer whose part is not here stays without a skin.
/// </summary>
public static class SkinRemap
{
    public static bool Apply(SavedBody? before, IReadOnlyList<SkinGroup> now, IReadOnlyCollection<Layer> layers, string? mainFace = null, string? sharedFace = null)
    {
        if (now.Count == 0)
            return false;
        var moved = false;
        foreach (var l in layers.Where(l => l.Mode == PlacementMode.Uv))
        {
            var origin = l.From.Length > 0 ? before?.From(l.From) : before?.Skins.FirstOrDefault(s => s.Key == l.GroupKey);
            if (origin?.LaidOut is { } layout)
            {
                if (Home(origin, layout, now) is { } home)
                {
                    moved |= home.Key != l.GroupKey;
                    l.GroupKey = home.Key;
                    if (l.From.Length > 0)
                        (l.From, l.CheckPlace) = (string.Empty, false);
                    continue;
                }
                if (BodyMove.CanMove(l))
                    (l.From, l.CheckPlace) = (layout.Id, true);
                else if (l.Restores)
                    l.CheckPlace = true;
            }
            // Clean skin of another body is of no use on this one: without its own it is not painted.
            if (l.Restores)
                continue;
            if (!NoSkin(l, now))
                continue;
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
            if (Target(l.GroupKey, origin?.Slots, now) is not { } target)
                continue;
            l.GroupKey = target.Key;
            // A material or a pattern over the whole skin has no place to look at.
            l.CheckPlace = l.Kind != LayerKind.Material && !l.Tiled;
            moved = true;
        }
        if (before is { Model.Length: > 0 } && SavedBody.ModelOf(now) is { Length: > 0 } model)
            foreach (var l in layers.Where(l => l.Mode == PlacementMode.Projected))
            {
                var origin = l.From.Length > 0 ? before.From(l.From) : before.Skins.FirstOrDefault(s => s.Model == null && s.LaidOut != null && s.Slots.Contains(BodySlot.Body));
                if (!string.Equals(model, origin != null ? before.ModelFor(origin) : before.Model, StringComparison.OrdinalIgnoreCase))
                    (l.From, l.CheckPlace) = (origin?.LaidOut?.Id ?? string.Empty, true);
                else if (l.From.Length > 0)
                    (l.From, l.CheckPlace) = (string.Empty, false);
            }
        return moved;
    }

    /// <summary>The skin where a layer of that one is in its place without changing anything.</summary>
    private static SkinGroup? Home(SavedSkin origin, UvLayout layout, IReadOnlyList<SkinGroup> now) =>
        now.FirstOrDefault(g => g.Key == origin.Key && !g.Layout.Differs(layout))
        ?? now.Where(g => !g.IsFace && !IsFacePaint(g.Key) && g.Layout.Same(layout)).MaxBy(g => g.Slots.Intersect(origin.Slots).Count());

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
