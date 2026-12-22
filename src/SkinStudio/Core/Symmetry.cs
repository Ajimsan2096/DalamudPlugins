using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Left–right symmetry for layers on the body. The game's bodies are modelled facing +z with their middle on x = 0,
/// so the other side is the reflection x → −x.
/// </summary>
public static class Symmetry
{
    /// <summary>
    /// The layer's mirror image on the other side: its placement reflected, the picture flipped and turned the other
    /// way, so what lands there is the exact reflection of the original. Same id, picture and mask (a copy for painting).
    /// </summary>
    public static Layer Mirrored(Layer layer)
    {
        var m = layer.Snapshot();
        m.Origin = Reflect(layer.Origin);
        m.Direction = Reflect(layer.Direction);
        m.Up = Reflect(layer.Up);
        m.Mirror = !layer.Mirror;
        m.Rotation = -layer.Rotation;
        m.Bend = layer.FlippedBend;
        m.Symmetric = false;
        return m;
    }

    public static Vector3 Reflect(Vector3 v) => new(-v.X, v.Y, v.Z);

    /// <summary>The layers to paint: each symmetric layer on the body followed by its mirror image.</summary>
    public static IEnumerable<Layer> Expand(IEnumerable<Layer> layers)
    {
        foreach (var l in layers)
        {
            yield return l;
            if (l.Symmetric && l.Mode == PlacementMode.Projected)
                yield return Mirrored(l);
        }
    }
}
