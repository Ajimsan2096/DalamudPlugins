using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>Draws the 3D view, doing over only what changed since the last frame when the camera stays still.</summary>
public sealed class LiveView
{
    private const int Common = 2048;

    private sealed record Drawn(RenderFrame Frame, bool GreenDown, IReadOnlyList<Seen> Color, IReadOnlyList<Seen> Normal, IReadOnlyList<Seen> Mask,
                                IReadOnlyList<Vector3?> Lights);

    private Drawn? last;

    /// <summary>False when the frame already showed all of it.</summary>
    public bool Draw(RenderFrame frame, bool sameView, RenderMaps maps, OrbitCamera cam, int width, int height, CancellationToken ct = default)
    {
        var now = new Drawn(frame, maps.GreenDown, All(maps.Color), All(maps.Normal), All(maps.Mask), maps.Lights?.ToArray() ?? Array.Empty<Vector3?>());
        var before = last;
        TileSet?[]? changed = null;
        if (sameView && before != null && ReferenceEquals(before.Frame, frame) && before.GreenDown == now.GreenDown && before.Lights.SequenceEqual(now.Lights))
            changed = Changes(before, now, maps);
        if (changed != null && changed.All(c => c == null))
            return false;
        if (!sameView)
        {
            last = null;
            SoftRenderer.Look(frame, maps, cam, width, height, ct);
        }
        SoftRenderer.Paint(frame, maps, changed, ct);
        last = now;
        return true;
    }

    private static List<Seen> All(IReadOnlyList<RgbaImage?> images) => images.Select(i => Seen.Now(i?.Pixels)).ToList();

    private static TileSet?[]? Changes(Drawn a, Drawn b, RenderMaps maps)
    {
        if (a.Color.Count != b.Color.Count || a.Normal.Count != b.Normal.Count || a.Mask.Count != b.Mask.Count)
            return null;
        var result = new TileSet?[Math.Max(b.Color.Count, Math.Max(b.Normal.Count, b.Mask.Count))];
        return Add(a.Color, b.Color, maps.Color) && Add(a.Normal, b.Normal, maps.Normal) && Add(a.Mask, b.Mask, maps.Mask) ? result : null;

        bool Add(IReadOnlyList<Seen> old, IReadOnlyList<Seen> now, IReadOnlyList<RgbaImage?> images)
        {
            for (var i = 0; i < now.Count; i++)
            {
                if (now[i].Same(old[i]))
                    continue;
                if (images[i] is not { } img || now[i].Since(old[i], img.Width, img.Height) is not { } tiles)
                    return false;
                if (tiles.Any)
                    (result[i] ??= new TileSet(Common, Common)).Add(tiles.Scaled(Common, Common, 1 + Common / Math.Max(1, Math.Min(img.Width, img.Height))));
            }
            return true;
        }
    }
}
