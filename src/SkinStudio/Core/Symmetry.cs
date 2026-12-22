using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

public static class Symmetry
{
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
