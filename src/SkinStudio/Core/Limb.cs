using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>A limb (or the waist) found under a sticker: the axis it runs along and how thick it is there.</summary>
/// <param name="Center">A point on the axis, level with the sticker's centre.</param>
/// <param name="Axis">The direction the limb runs in (unit).</param>
/// <param name="Radius">Average distance from the axis to the skin (metres).</param>
public readonly record struct LimbFit(Vector3 Center, Vector3 Axis, float Radius)
{
    /// <summary>
    /// Finds the limb under <paramref name="origin"/> (a point on the skin; <paramref name="inward"/> points into the
    /// body). Null when there is no closed shape around that point to wrap around.
    /// </summary>
    public static LimbFit? Fit(Vector3 origin, Vector3 inward, IEnumerable<BakeSurface> surfaces)
    {
        inward = inward.LengthSquared() > 1e-12f ? Vector3.Normalize(inward) : -Vector3.UnitZ;
        // Points near the sticker, with their normals (bodies are well under a metre across here).
        var pts = new List<(Vector3 P, Vector3 N)>();
        foreach (var s in surfaces)
            for (var i = 0; i < s.Positions.Length; i++)
                if (Vector3.DistanceSquared(s.Positions[i], origin) < 0.5f * 0.5f)
                    pts.Add((s.Positions[i], i < s.Normals.Length ? s.Normals[i] : Vector3.Zero));
        if (pts.Count < 16)
            return null;

        // Thickness: the nearest skin behind the sticker that faces away from it (the back of the limb).
        var thickness = float.MaxValue;
        foreach (var (p, n) in pts)
        {
            var d = p - origin;
            var along = Vector3.Dot(d, inward);
            if (along < 0.01f || (d - inward * along).LengthSquared() > 0.015f * 0.015f)
                continue;
            if (n.LengthSquared() > 1e-8f && Vector3.Dot(Vector3.Normalize(n), inward) < 0.2f)
                continue;
            thickness = MathF.Min(thickness, along);
        }
        if (thickness == float.MaxValue)
            return null;
        var radius = thickness / 2;
        var center = origin + inward * radius;

        // The limb's direction: the longest spread of the skin around it.
        var axis = Vector3.Zero;
        for (var iteration = 0; iteration < 4; iteration++)
        {
            var reach = radius * 2.5f + 0.02f;
            var mean = Vector3.Zero;
            var count = 0;
            foreach (var (p, _) in pts)
                if (Vector3.DistanceSquared(p, center) < reach * reach)
                {
                    mean += p;
                    count++;
                }
            if (count < 16)
                return null;
            mean /= count;
            // Covariance, then its main direction (power iteration).
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (var (p, _) in pts)
                if (Vector3.DistanceSquared(p, center) < reach * reach)
                {
                    var d = p - mean;
                    xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z;
                    yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
                }
            var v = axis == Vector3.Zero ? Vector3.Normalize(Vector3.Cross(inward, Vector3.UnitX) + Vector3.UnitY * 0.5f) : axis;
            for (var k = 0; k < 32; k++)
            {
                var next = new Vector3(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z);
                if (next.LengthSquared() < 1e-20f)
                    break;
                v = Vector3.Normalize(next);
            }
            // The axis runs across the sticker's direction, never along it.
            v = Vector3.Normalize(v - inward * Vector3.Dot(v, inward) + new Vector3(1e-6f));
            axis = v;

            // Re-centre on the ring of skin around the axis, level with the sticker.
            var slab = MathF.Max(radius * 0.4f, 0.01f);
            var ring = Vector3.Zero;
            var ringCount = 0;
            var ringRadius = 0f;
            foreach (var (p, n) in pts)
            {
                var d = p - center;
                var h = Vector3.Dot(d, axis);
                if (MathF.Abs(h) > slab)
                    continue;
                var radial = d - axis * h;
                if (radial.Length() > radius * 1.7f + 0.01f || !FacesOut(n, radial))
                    continue;
                ring += p - axis * h;
                ringCount++;
            }
            if (ringCount < 8)
                break;
            var c = ring / ringCount;
            c += axis * Vector3.Dot(origin - c, axis); // level with the sticker
            ringCount = 0;
            foreach (var (p, n) in pts)
            {
                var d = p - c;
                var h = Vector3.Dot(d, axis);
                if (MathF.Abs(h) > slab)
                    continue;
                var radial = d - axis * h;
                var r = radial.Length();
                if (r <= radius * 1.7f + 0.01f && FacesOut(n, radial))
                {
                    ringRadius += r;
                    ringCount++;
                }
            }
            if (ringCount < 8)
                break;
            center = c;
            radius = MathF.Max(0.005f, ringRadius / ringCount);
        }
        return axis == Vector3.Zero ? null : new LimbFit(center, axis, radius);
    }

    /// <summary>Skin facing away from the axis (the limb's own surface), not skin nearby facing it (the torso beside an arm).</summary>
    private static bool FacesOut(Vector3 normal, Vector3 radial) =>
        normal.LengthSquared() < 1e-8f || radial.LengthSquared() < 1e-10f || Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(radial)) > 0.3f;
}
