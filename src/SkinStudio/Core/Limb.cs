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
        // Triangles near the sticker (bodies are well under a metre across here). Everything below works on the skin's
        // triangles, not its vertices: models have many more of these on some sides (hands, seams) than on others.
        var near = new List<Piece>();
        foreach (var s in surfaces)
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int i0 = s.Indices[t], i1 = s.Indices[t + 1], i2 = s.Indices[t + 2];
                Vector3 a = s.Positions[i0], b = s.Positions[i1], c = s.Positions[i2];
                var middle = (a + b + c) / 3;
                if (Vector3.DistanceSquared(middle, origin) > 0.5f * 0.5f)
                    continue;
                var cross = Vector3.Cross(b - a, c - a);
                var n = i0 < s.Normals.Length && i1 < s.Normals.Length && i2 < s.Normals.Length ? s.Normals[i0] + s.Normals[i1] + s.Normals[i2] : cross;
                if (n.LengthSquared() < 1e-12f)
                    n = cross;
                if (n.LengthSquared() > 1e-20f)
                    near.Add(new Piece(a, b, c, middle, Vector3.Normalize(n), cross.Length()));
            }
        if (near.Count < 8)
            return null;

        // Thickness: the nearest skin straight behind the sticker that faces away from it (the back of the limb).
        var thickness = float.MaxValue;
        foreach (var p in near)
            if (Vector3.Dot(p.Normal, inward) > 0.2f && Ray(origin, inward, p) is { } along && along > 0.004f)
                thickness = MathF.Min(thickness, along);
        if (thickness == float.MaxValue)
            return null;
        var radius = thickness / 2;
        var center = origin + inward * radius;

        // The limb's direction, roughly: the longest spread of the skin around it.
        var axis = Vector3.Normalize(Vector3.Cross(inward, Vector3.UnitX) + Vector3.UnitY * 0.5f);
        var reach = radius * 2.5f + 0.02f;
        var mean = Vector3.Zero;
        var total = 0f;
        foreach (var p in near)
            if (Vector3.DistanceSquared(p.Middle, center) < reach * reach)
            {
                mean += p.Middle * p.Area;
                total += p.Area;
            }
        if (total > 0)
        {
            mean /= total;
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (var p in near)
                if (Vector3.DistanceSquared(p.Middle, center) < reach * reach)
                {
                    var d = p.Middle - mean;
                    var k = p.Area;
                    xx += k * d.X * d.X; xy += k * d.X * d.Y; xz += k * d.X * d.Z;
                    yy += k * d.Y * d.Y; yz += k * d.Y * d.Z; zz += k * d.Z * d.Z;
                }
            for (var k = 0; k < 32; k++)
            {
                var next = new Vector3(xx * axis.X + xy * axis.Y + xz * axis.Z, xy * axis.X + yy * axis.Y + yz * axis.Z, xz * axis.X + yz * axis.Y + zz * axis.Z);
                if (next.LengthSquared() < 1e-24f)
                    break;
                axis = Vector3.Normalize(next);
            }
        }
        axis = Across(axis, inward);

        // Then the ring of skin around it, level with the sticker, and which way the rings above and below lie.
        var found = false;
        for (var round = 0; round < 5; round++)
        {
            if (Ring(near, center, axis, radius) is not { } ring)
                break;
            found = true;
            center = ring.Center + axis * Vector3.Dot(origin - ring.Center, axis);
            radius = MathF.Max(0.003f, ring.Radius);
            var step = axis * (radius * 0.6f);
            if (Ring(near, center + step, axis, radius) is { } above && Ring(near, center - step, axis, radius) is { } below
                && (above.Center - below.Center) is var way && way.LengthSquared() > 1e-10f
                && Across(Vector3.Normalize(way), inward) is var better && MathF.Abs(Vector3.Dot(better, axis)) > 0.8f)
                axis = better;
        }
        return found ? new LimbFit(center, axis, radius) : null;
    }

    private readonly record struct Piece(Vector3 A, Vector3 B, Vector3 C, Vector3 Middle, Vector3 Normal, float Area);

    /// <summary>The axis runs across the sticker's direction, never along it.</summary>
    private static Vector3 Across(Vector3 axis, Vector3 inward)
    {
        var v = axis - inward * Vector3.Dot(axis, inward);
        if (v.LengthSquared() < 1e-8f)
            v = Vector3.Cross(inward, MathF.Abs(inward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        return Vector3.Normalize(v);
    }

    /// <summary>How far along a ray it goes through a triangle; null when it doesn't.</summary>
    private static float? Ray(Vector3 from, Vector3 way, in Piece t)
    {
        Vector3 e1 = t.B - t.A, e2 = t.C - t.A;
        var p = Vector3.Cross(way, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-14f)
            return null;
        var d = from - t.A;
        var u = Vector3.Dot(d, p) / det;
        var q = Vector3.Cross(d, e1);
        var v = Vector3.Dot(way, q) / det;
        // A little over the edges, so a ray along the join of two triangles isn't lost.
        return u < -1e-3f || v < -1e-3f || u + v > 1.002f ? null : Vector3.Dot(e2, q) / det;
    }

    /// <summary>
    /// The skin around the axis on the plane through <paramref name="center"/>: in each direction the first skin facing
    /// out (so not the torso beside an arm, or the next finger). Its middle and its girth / 2π; null when it isn't closed.
    /// </summary>
    private static (Vector3 Center, float Radius)? Ring(List<Piece> near, Vector3 center, Vector3 axis, float radius)
    {
        const int directions = 48;
        var x = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var y = Vector3.Cross(axis, x);
        var limit = radius * 2.2f + 0.01f;
        var hits = new float[directions];
        Array.Fill(hits, float.MaxValue);
        Span<Vector2> cut = stackalloc Vector2[3];
        Span<Vector3> corner = stackalloc Vector3[3];
        foreach (var p in near)
        {
            corner[0] = p.A - center;
            corner[1] = p.B - center;
            corner[2] = p.C - center;
            var count = 0;
            for (var k = 0; k < 3; k++)
            {
                Vector3 a = corner[k], b = corner[(k + 1) % 3];
                float ha = Vector3.Dot(a, axis), hb = Vector3.Dot(b, axis);
                if (ha < 0 == hb < 0)
                    continue;
                var q = Vector3.Lerp(a, b, ha / (ha - hb));
                cut[count++] = new Vector2(Vector3.Dot(q, x), Vector3.Dot(q, y));
            }
            if (count != 2)
                continue;
            var side = cut[1] - cut[0];
            var from = MathF.Atan2(cut[0].Y, cut[0].X);
            var turn = MathF.IEEERemainder(MathF.Atan2(cut[1].Y, cut[1].X) - from, MathF.Tau);
            const float unit = MathF.Tau / directions;
            var first = (int)MathF.Ceiling(MathF.Min(from, from + turn) / unit - 1e-3f);
            var last = (int)MathF.Floor(MathF.Max(from, from + turn) / unit + 1e-3f);
            for (var k = first; k <= last; k++)
            {
                var (sin, cos) = MathF.SinCos(k * unit);
                var det = cos * side.Y - sin * side.X;
                if (MathF.Abs(det) < 1e-12f)
                    continue;
                var r = (cut[0].X * side.Y - cut[0].Y * side.X) / det;
                if (r <= 1e-4f || r > limit || !FacesOut(p.Normal, x * cos + y * sin))
                    continue;
                var i = (k % directions + directions) % directions;
                hits[i] = MathF.Min(hits[i], r);
            }
        }
        var points = new List<Vector2>(directions);
        for (var k = 0; k < directions; k++)
            if (hits[k] < float.MaxValue)
                points.Add(new Vector2(MathF.Cos(k * MathF.Tau / directions), MathF.Sin(k * MathF.Tau / directions)) * hits[k]);
        if (points.Count < directions * 2 / 3)
            return null;
        // The middle of its area, and its length.
        var area = 0f;
        var girth = 0f;
        var middle = Vector2.Zero;
        for (var k = 0; k < points.Count; k++)
        {
            Vector2 a = points[k], b = points[(k + 1) % points.Count];
            var w = a.X * b.Y - a.Y * b.X;
            area += w;
            middle += (a + b) * (w / 3);
            girth += Vector2.Distance(a, b);
        }
        if (area < 1e-9f)
            return null;
        middle /= area;
        return (center + x * middle.X + y * middle.Y, girth / MathF.Tau);
    }

    /// <summary>Skin facing away from the axis (the limb's own surface), not skin nearby facing it (the torso beside an arm).</summary>
    private static bool FacesOut(Vector3 normal, Vector3 radial) =>
        normal.LengthSquared() < 1e-8f || radial.LengthSquared() < 1e-10f || Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(radial)) > 0.3f;
}
