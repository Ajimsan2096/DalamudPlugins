using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Undoes what makes a race's body different from the first one, so that two of different races overlap.</summary>
public static class RaceDeform
{
    /// <param name="steps">From the first body to this one.</param>
    /// <param name="parents">The bone each bone hangs from: one the steps don't know moves like it.</param>
    public static BakeSurface ToFirst(BakeSurface surface, IReadOnlyList<IReadOnlyDictionary<string, Matrix4x4>> steps, IReadOnlyDictionary<string, string> parents)
    {
        if (steps.Count == 0)
            return surface;
        if (surface.Skin is not { } skin || skin.Indices.Length < surface.Positions.Length * skin.Influences || skin.Weights.Length < surface.Positions.Length * skin.Influences)
            throw new InvalidOperationException("the body has no bone weights");
        var pos = (Vector3[])surface.Positions.Clone();
        var nrm = (Vector3[])surface.Normals.Clone();
        for (var s = steps.Count - 1; s >= 0; s--)
        {
            var bones = skin.Bones.Select(b => Of(b, steps[s], parents)).ToArray();
            for (var v = 0; v < pos.Length; v++)
            {
                var sum = new Matrix4x4();
                var total = 0f;
                for (var k = 0; k < skin.Influences; k++)
                {
                    var w = skin.Weights[v * skin.Influences + k];
                    var bone = skin.Indices[v * skin.Influences + k];
                    if (w <= 0 || bone >= bones.Length)
                        continue;
                    sum += bones[bone] * w;
                    total += w;
                }
                if (total <= 0 || !Matrix4x4.Invert(sum * (1 / total), out var back))
                    continue;
                pos[v] = Vector3.Transform(pos[v], back);
                if (v < nrm.Length && Vector3.TransformNormal(nrm[v], back) is var n && n.LengthSquared() > 1e-12f)
                    nrm[v] = Vector3.Normalize(n);
            }
        }
        return new BakeSurface { Positions = pos, Normals = nrm, Uvs = surface.Uvs, Indices = surface.Indices, Uvs2 = surface.Uvs2 };
    }

    private static Matrix4x4 Of(string bone, IReadOnlyDictionary<string, Matrix4x4> step, IReadOnlyDictionary<string, string> parents)
    {
        for (var up = 0; up < 64; up++)
        {
            if (step.TryGetValue(bone, out var m))
                return m;
            if (!parents.TryGetValue(bone, out var parent))
                break;
            bone = parent;
        }
        return Matrix4x4.Identity;
    }
}
