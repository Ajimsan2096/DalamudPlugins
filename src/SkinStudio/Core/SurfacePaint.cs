using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// One dab of the brush on the body (the 3D view): its centre on the skin, the skin's normal there and the dab's own
/// right and down on the skin (the screen's, laid on the skin), and its radius, in the body's units. Painting a flat
/// layer through it (<see cref="SurfaceFootprint"/>) reaches every piece of the texture the dab touches on the body,
/// so a stroke over a seam (the middle of the chest, torso to waist) is not cut.
/// </summary>
public readonly record struct SurfaceDab(Vector3 Point, Vector3 Normal, Vector3 Right, Vector3 Down, float Radius)
{
    /// <summary>A dab at a body point, turned like the screen (<paramref name="screenRight"/>, <paramref name="screenDown"/>); null without a normal.</summary>
    public static SurfaceDab? At(Vector3 point, Vector3 normal, Vector3 screenRight, Vector3 screenDown, float radius)
    {
        if (normal.LengthSquared() < 1e-12f || !(radius > 0))
            return null;
        var n = Vector3.Normalize(normal);
        var r = screenRight - n * Vector3.Dot(screenRight, n);
        if (r.LengthSquared() < 1e-8f)
            r = Vector3.Cross(screenDown, n); // seen edge-on
        if (r.LengthSquared() < 1e-8f)
            return null;
        r = Vector3.Normalize(r);
        var d = Vector3.Cross(n, r);
        if (Vector3.Dot(d, screenDown) < 0)
            d = -d;
        return new SurfaceDab(point, n, r, d, radius);
    }

    /// <summary>
    /// The same dab on the other side of the body (left ↔ right), centred on <paramref name="at"/>: its frame
    /// reflected too, so what it paints there is the mirror image.
    /// </summary>
    public SurfaceDab Reflected(Vector3 at) =>
        new(at, Symmetry.Reflect(Normal), Symmetry.Reflect(Right), Symmetry.Reflect(Down), Radius);

    /// <summary>
    /// A body point on the dab unrolled over the skin, in body units from its centre (x right, y down): how far it is
    /// along the skin, not how far it looks from straight above. Round an arm of radius r, skin turned by an angle a is
    /// at r·sin a from above and r·a along the skin; <paramref name="normal"/> (the skin's, unit) says that angle.
    /// </summary>
    public Vector2 Unrolled(Vector3 q, Vector3 normal)
    {
        var d = q - Point;
        var flat = new Vector2(Vector3.Dot(d, Right), Vector3.Dot(d, Down));
        var lean = new Vector2(Vector3.Dot(normal, Right), Vector3.Dot(normal, Down));
        var sin = lean.Length();
        if (sin < 1e-3f)
            return flat;
        lean /= sin;
        // Past 125° a point's place from above says little; triangles that far round are left out anyway.
        var angle = MathF.Min(MathF.Atan2(sin, Vector3.Dot(normal, Normal)), 2.18f);
        var along = Vector2.Dot(flat, lean);
        return flat + lean * (along * (angle / MathF.Max(MathF.Sin(angle), 1e-3f) - 1f));
    }

    /// <summary>Skin turned further than this from the dab (the cosine: about 100°) is its other side, and isn't painted.</summary>
    public const float MinFacing = -0.17f;

    /// <summary>The direction from <paramref name="from"/> to this dab, on its plane.</summary>
    public Vector2 DirectionFrom(SurfaceDab from)
    {
        var d = Point - from.Point;
        return new Vector2(Vector3.Dot(d, Right), Vector3.Dot(d, Down));
    }

    /// <summary>A dab between two (<paramref name="t"/> 0–1), its frame kept square.</summary>
    public static SurfaceDab Lerp(SurfaceDab a, SurfaceDab b, float t)
    {
        var n = Vector3.Lerp(a.Normal, b.Normal, t);
        n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : b.Normal;
        var down = Vector3.Lerp(a.Down, b.Down, t);
        return At(Vector3.Lerp(a.Point, b.Point, t), n, Vector3.Lerp(a.Right, b.Right, t), down, a.Radius + (b.Radius - a.Radius) * t)
               ?? b with { Point = Vector3.Lerp(a.Point, b.Point, t) };
    }
}

/// <summary>
/// The triangles of a skin, found by where they are on the body, to paint a dab of the brush in 3D on a flat layer
/// (<see cref="SurfaceDab"/>): each pixel of the layer's picture whose body point is under the dab is given with its
/// place in the dab, whichever piece of the texture it is in. Triangles facing away from the dab (the other side of
/// an arm, a finger) are left out, and a thin rim of pixels around each piece is painted too, so the seams and the
/// mipmaps show no gaps.
/// </summary>
public sealed class SurfaceFootprint
{
    /// <summary>Pixels this far outside a triangle are painted too (the bake's rim, <see cref="BakeOptions.RimTexels"/>).</summary>
    public const float RimPixels = 1.5f;

    private readonly Vector3[] positions; // 3 per triangle
    private readonly Vector2[] uvs;       // 3 per triangle
    private readonly Vector3[] normals;   // 1 per triangle
    private readonly Vector3[] corners;   // the skin's normal at each corner, 3 per triangle
    private readonly Vector3[] boxMin, boxMax;
    private readonly Dictionary<(int, int, int), List<int>> grid = new();
    private readonly float cell;
    private readonly int[] seen;
    private int query;

    public int Triangles => normals.Length;

    private SurfaceFootprint(List<Vector3> positions, List<Vector2> uvs, List<Vector3> normals, List<Vector3> corners)
    {
        this.positions = positions.ToArray();
        this.uvs = uvs.ToArray();
        this.normals = normals.ToArray();
        this.corners = corners.ToArray();
        var n = this.normals.Length;
        boxMin = new Vector3[n];
        boxMax = new Vector3[n];
        seen = new int[n];
        var edges = 0f;
        for (var i = 0; i < n; i++)
        {
            Vector3 a = this.positions[i * 3], b = this.positions[i * 3 + 1], c = this.positions[i * 3 + 2];
            boxMin[i] = Vector3.Min(a, Vector3.Min(b, c));
            boxMax[i] = Vector3.Max(a, Vector3.Max(b, c));
            edges += Vector3.Distance(a, b) + Vector3.Distance(b, c) + Vector3.Distance(c, a);
        }
        // Cells about two triangles wide.
        cell = n > 0 ? Math.Clamp(edges / (n * 3) * 2f, 0.002f, 0.2f) : 0.05f;
        for (var i = 0; i < n; i++)
        {
            var (x0, y0, z0) = Cell(boxMin[i]);
            var (x1, y1, z1) = Cell(boxMax[i]);
            for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                    for (var z = z0; z <= z1; z++)
                    {
                        if (!grid.TryGetValue((x, y, z), out var list))
                            grid[(x, y, z)] = list = new List<int>(4);
                        list.Add(i);
                    }
        }
    }

    /// <summary>The triangles of these surfaces (one skin: the pieces of one texture).</summary>
    public static SurfaceFootprint Build(IEnumerable<BakeSurface> surfaces)
    {
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        var nrm = new List<Vector3>();
        var corners = new List<Vector3>();
        foreach (var s in surfaces)
        {
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int i0 = s.Indices[t], i1 = s.Indices[t + 1], i2 = s.Indices[t + 2];
                if (i0 >= s.Positions.Length || i1 >= s.Positions.Length || i2 >= s.Positions.Length ||
                    i0 >= s.Uvs.Length || i1 >= s.Uvs.Length || i2 >= s.Uvs.Length)
                    continue;
                Vector3 a = s.Positions[i0], b = s.Positions[i1], c = s.Positions[i2];
                // The way the skin faces: its vertex normals (the winding of a model is not always the same way).
                var n = i2 < s.Normals.Length ? s.Normals[i0] + s.Normals[i1] + s.Normals[i2] : Vector3.Zero;
                if (n.LengthSquared() < 1e-12f)
                    n = Vector3.Cross(b - a, c - a);
                if (n.LengthSquared() < 1e-20f)
                    continue;
                pos.Add(a);
                pos.Add(b);
                pos.Add(c);
                // Like the baker: a triangle outside 0–1 paints where its texture repeats.
                Vector2 ua = s.Uvs[i0], ub = s.Uvs[i1], uc = s.Uvs[i2];
                var low = Vector2.Min(ua, Vector2.Min(ub, uc)) + new Vector2(1e-4f);
                var shift = new Vector2(MathF.Floor(low.X), MathF.Floor(low.Y));
                uv.Add(ua - shift);
                uv.Add(ub - shift);
                uv.Add(uc - shift);
                n = Vector3.Normalize(n);
                nrm.Add(n);
                foreach (var i in new[] { i0, i1, i2 })
                    corners.Add(i < s.Normals.Length && s.Normals[i].LengthSquared() > 1e-12f ? Vector3.Normalize(s.Normals[i]) : n);
            }
        }
        return new SurfaceFootprint(pos, uv, nrm, corners);
    }

    private (int, int, int) Cell(Vector3 p) =>
        ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));

    /// <summary>The triangles whose box comes within <paramref name="reach"/> of <paramref name="p"/>, each once.</summary>
    private List<int> Near(Vector3 p, float reach)
    {
        if (++query == int.MaxValue)
        {
            Array.Clear(seen);
            query = 1;
        }
        var found = new List<int>();
        var lo = p - new Vector3(reach);
        var hi = p + new Vector3(reach);
        var (x0, y0, z0) = Cell(lo);
        var (x1, y1, z1) = Cell(hi);
        void Take(List<int> list)
        {
            foreach (var t in list)
            {
                if (seen[t] == query)
                    continue;
                seen[t] = query;
                if (boxMax[t].X < lo.X || boxMax[t].Y < lo.Y || boxMax[t].Z < lo.Z ||
                    boxMin[t].X > hi.X || boxMin[t].Y > hi.Y || boxMin[t].Z > hi.Z)
                    continue;
                found.Add(t);
            }
        }
        // A dab much bigger than the cells: going through the cells there are is quicker than through the box.
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > grid.Count)
        {
            foreach (var list in grid.Values)
                Take(list);
            return found;
        }
        for (var x = x0; x <= x1; x++)
            for (var y = y0; y <= y1; y++)
                for (var z = z0; z <= z1; z++)
                    if (grid.TryGetValue((x, y, z), out var list))
                        Take(list);
        return found;
    }

    /// <summary>True when a dab may paint some of this skin: it comes within its radius, facing the same way.</summary>
    public bool Touches(SurfaceDab dab)
    {
        foreach (var t in Near(dab.Point, dab.Radius))
            if (Vector3.Dot(normals[t], dab.Normal) >= SurfaceDab.MinFacing)
                return true;
        return false;
    }

    /// <summary>
    /// Pixels of a <paramref name="w"/>×<paramref name="h"/> picture per body unit near <paramref name="p"/> (from the
    /// nearest triangle), to keep a dab at least a pixel wide; 0 when no skin is there.
    /// </summary>
    public float PixelsPerUnit(Vector3 p, Matrix3x2 uvToPicture, int w, int h)
    {
        var best = -1;
        var bestDistance = float.MaxValue;
        foreach (var t in Near(p, cell))
        {
            var centre = (positions[t * 3] + positions[t * 3 + 1] + positions[t * 3 + 2]) / 3f;
            var d = Vector3.DistanceSquared(centre, p);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = t;
            }
        }
        if (best < 0)
            return 0f;
        Vector3 a = positions[best * 3], b = positions[best * 3 + 1], c = positions[best * 3 + 2];
        var world = Vector3.Cross(b - a, c - a).Length();
        var size = new Vector2(w, h);
        Vector2 pa = Vector2.Transform(uvs[best * 3], uvToPicture) * size, pb = Vector2.Transform(uvs[best * 3 + 1], uvToPicture) * size,
                pc = Vector2.Transform(uvs[best * 3 + 2], uvToPicture) * size;
        var pixels = MathF.Abs(Cross(pb - pa, pc - pa));
        return world > 1e-20f ? MathF.Sqrt(pixels / world) : 0f;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>
    /// The body point and skin normal of each pixel of a <paramref name="w"/>×<paramref name="h"/> picture inside the
    /// skin's triangles for which <paramref name="wanted"/> is true (what is painted on a layer).
    /// </summary>
    public List<(Vector3 Point, Vector3 Normal)> Points(Matrix3x2 uvToPicture, int w, int h, Func<int, int, bool> wanted)
    {
        var found = new List<(Vector3, Vector3)>();
        var size = new Vector2(w, h);
        for (var t = 0; t < normals.Length; t++)
        {
            Vector3 A = positions[t * 3], B = positions[t * 3 + 1], C = positions[t * 3 + 2];
            Vector2 a = Vector2.Transform(uvs[t * 3], uvToPicture) * size, b = Vector2.Transform(uvs[t * 3 + 1], uvToPicture) * size,
                    c = Vector2.Transform(uvs[t * 3 + 2], uvToPicture) * size;
            var area = Cross(b - a, c - a);
            if (MathF.Abs(area) < 1e-6f)
                continue;
            var x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
            var x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
            var y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
            var y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    if (!wanted(x, y))
                        continue;
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var wa = Cross(b - p, c - p) / area;
                    var wb = Cross(c - p, a - p) / area;
                    var wc = 1f - wa - wb;
                    if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f)
                        continue;
                    var n = corners[t * 3] * wa + corners[t * 3 + 1] * wb + corners[t * 3 + 2] * wc;
                    found.Add((A * wa + B * wb + C * wc, n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : normals[t]));
                }
        }
        return found;
    }

    /// <summary>
    /// The skin within <paramref name="reach"/> (body units) of <paramref name="frame"/> unrolled on its plane (<see cref="SurfaceDab.Unrolled"/>),
    /// in cells of <paramref name="cell"/>: the same skin a dab there reaches (<see cref="Each"/>), so what is read from
    /// it and what is painted match.
    /// </summary>
    public PlaneMap Flatten(SurfaceDab frame, float reach, float cell)
    {
        cell = MathF.Max(cell, 2 * reach / 2048f);
        var size = Math.Max(1, (int)MathF.Ceiling(2 * reach / cell));
        var cells = new int[size * size];
        var depths = new float[size * size];
        Array.Fill(cells, -1);
        Array.Fill(depths, float.MaxValue);
        var depth = reach * 0.6f + frame.Radius * 0.1f;
        var tris = Near(frame.Point, reach);
        var local = new Vector2[tris.Count * 3];
        var uv = new Vector2[tris.Count * 3];
        for (var k = 0; k < tris.Count; k++)
        {
            var t = tris[k];
            if (Vector3.Dot(normals[t], frame.Normal) < SurfaceDab.MinFacing)
                continue;
            var d = new float[3];
            for (var v = 0; v < 3; v++)
            {
                var off = positions[t * 3 + v] - frame.Point;
                local[k * 3 + v] = frame.Unrolled(positions[t * 3 + v], corners[t * 3 + v]);
                d[v] = Vector3.Dot(off, frame.Normal);
                uv[k * 3 + v] = uvs[t * 3 + v];
            }
            if (MathF.Abs(d[0]) > depth && MathF.Abs(d[1]) > depth && MathF.Abs(d[2]) > depth)
                continue;
            Vector2 a = local[k * 3], b = local[k * 3 + 1], c = local[k * 3 + 2];
            var area = Cross(b - a, c - a);
            if (MathF.Abs(area) < 1e-14f)
                continue;
            var x0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.X, MathF.Min(b.X, c.X)) + reach) / cell));
            var x1 = Math.Min(size - 1, (int)MathF.Floor((MathF.Max(a.X, MathF.Max(b.X, c.X)) + reach) / cell));
            var y0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) + reach) / cell));
            var y1 = Math.Min(size - 1, (int)MathF.Floor((MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + reach) / cell));
            // Cells whose middle is inside (a little over the edges, so no cell between two triangles is left empty);
            // where parts overlap on the plane, the one nearest to it.
            var tol = cell * 0.75f;
            float la = Vector2.Distance(b, c), lb = Vector2.Distance(c, a), lc = Vector2.Distance(a, b);
            for (var gy = y0; gy <= y1; gy++)
                for (var gx = x0; gx <= x1; gx++)
                {
                    var p = new Vector2((gx + 0.5f) * cell - reach, (gy + 0.5f) * cell - reach);
                    var wa = Cross(b - p, c - p) / area;
                    var wb = Cross(c - p, a - p) / area;
                    var wc = 1f - wa - wb;
                    var inside = MathF.Min(wa * MathF.Abs(area) / MathF.Max(la, 1e-9f),
                                 MathF.Min(wb * MathF.Abs(area) / MathF.Max(lb, 1e-9f), wc * MathF.Abs(area) / MathF.Max(lc, 1e-9f)));
                    if (inside < -tol)
                        continue;
                    var dz = MathF.Abs(d[0] * wa + d[1] * wb + d[2] * wc) + (inside < 0 ? -inside * 4 : 0);
                    if (dz > depth)
                        continue;
                    var i = gy * size + gx;
                    if (dz >= depths[i])
                        continue;
                    depths[i] = dz;
                    cells[i] = k;
                }
        }
        return new PlaneMap(cells, size, cell, reach, local, uv);
    }

    /// <summary>
    /// Gives <paramref name="apply"/> (x, y, place in the dab in radii: x right, y down) each pixel of a
    /// <paramref name="w"/>×<paramref name="h"/> picture whose body point is within <paramref name="reach"/> radii of
    /// the dab along the skin (<see cref="SurfaceDab.Unrolled"/>), once each; true when any call returned true. <paramref name="uvToPicture"/> takes a
    /// texture position to the picture (0–1).
    /// </summary>
    public bool Each(SurfaceDab dab, float reach, Matrix3x2 uvToPicture, int w, int h, Func<int, int, Vector2, bool> apply)
    {
        var world = dab.Radius * MathF.Max(reach, 1e-3f);
        // Each pixel once, from the triangle it is most inside (rim pixels are shared by neighbouring triangles).
        var best = new Dictionary<int, (float Inside, Vector2 Local)>();
        var size = new Vector2(w, h);
        // How far off the dab's plane a point may be: a curved part (an arm) bends away under a wide dab, but the
        // other side of a thin part, or another part close by, is further.
        var depth = world * 0.6f + dab.Radius * 0.1f;
        foreach (var t in Near(dab.Point, world))
        {
            if (Vector3.Dot(normals[t], dab.Normal) < SurfaceDab.MinFacing)
                continue;
            Vector3 A = positions[t * 3], B = positions[t * 3 + 1], C = positions[t * 3 + 2];
            Vector2 a = Vector2.Transform(uvs[t * 3], uvToPicture) * size, b = Vector2.Transform(uvs[t * 3 + 1], uvToPicture) * size,
                    c = Vector2.Transform(uvs[t * 3 + 2], uvToPicture) * size;
            var area = Cross(b - a, c - a);
            if (MathF.Abs(area) < 1e-6f)
                continue;
            // Distance (in pixels) to each edge per unit of barycentric weight.
            float la = Vector2.Distance(b, c), lb = Vector2.Distance(c, a), lc = Vector2.Distance(a, b);
            if (la < 1e-6f || lb < 1e-6f || lc < 1e-6f)
                continue;
            float ka = MathF.Abs(area) / la, kb = MathF.Abs(area) / lb, kc = MathF.Abs(area) / lc;
            var x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)) - RimPixels));
            var x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X)) + RimPixels));
            var y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - RimPixels));
            var y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + RimPixels));
            Vector2 localA = dab.Unrolled(A, corners[t * 3]) / dab.Radius, localB = dab.Unrolled(B, corners[t * 3 + 1]) / dab.Radius,
                    localC = dab.Unrolled(C, corners[t * 3 + 2]) / dab.Radius;
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var wa = Cross(b - p, c - p) / area;
                    var wb = Cross(c - p, a - p) / area;
                    var wc = 1f - wa - wb;
                    var inside = MathF.Min(wa * ka, MathF.Min(wb * kb, wc * kc));
                    if (inside < -RimPixels)
                        continue;
                    var q = A * wa + B * wb + C * wc;
                    var off = q - dab.Point;
                    if (MathF.Abs(Vector3.Dot(off, dab.Normal)) > depth)
                        continue;
                    var local = localA * wa + localB * wb + localC * wc;
                    if (local.LengthSquared() > reach * reach)
                        continue;
                    var i = y * w + x;
                    if (best.TryGetValue(i, out var had) && had.Inside >= inside)
                        continue;
                    best[i] = (inside, local);
                }
            }
        }
        var changed = false;
        foreach (var (i, v) in best)
            changed |= apply(i % w, i / w, v.Local);
        return changed;
    }
}

/// <summary>
/// The skin around a point laid flat on a plane (<see cref="SurfaceFootprint.Flatten"/>): for a point on the plane, the
/// texture position of the skin there. Used to move, turn and resize what is painted on the body.
/// </summary>
public sealed class PlaneMap
{
    private readonly int[] cells;
    private readonly int size;
    private readonly float cell, reach;
    private readonly Vector2[] local; // 3 per triangle: the corners on the plane
    private readonly Vector2[] uvs;   // 3 per triangle

    internal PlaneMap(int[] cells, int size, float cell, float reach, Vector2[] local, Vector2[] uvs)
    {
        this.cells = cells;
        this.size = size;
        this.cell = cell;
        this.reach = reach;
        this.local = local;
        this.uvs = uvs;
    }

    /// <summary>The texture position of the skin at <paramref name="at"/> on the plane (body units, x right, y down); false where there is none.</summary>
    public bool Uv(Vector2 at, out Vector2 uv)
    {
        uv = default;
        var gx = (int)MathF.Floor((at.X + reach) / cell);
        var gy = (int)MathF.Floor((at.Y + reach) / cell);
        if (gx < 0 || gy < 0 || gx >= size || gy >= size)
            return false;
        var t = cells[gy * size + gx];
        if (t < 0)
            return false;
        Vector2 a = local[t * 3], b = local[t * 3 + 1], c = local[t * 3 + 2];
        var area = Cross(b - a, c - a);
        if (MathF.Abs(area) < 1e-14f)
            return false;
        var wa = Cross(b - at, c - at) / area;
        var wb = Cross(c - at, a - at) / area;
        var wc = 1f - wa - wb;
        uv = uvs[t * 3] * wa + uvs[t * 3 + 1] * wb + uvs[t * 3 + 2] * wc;
        return true;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}

/// <summary>
/// The dabs of a stroke on the body (<see cref="SurfaceDab"/>), the brush's spacing apart, and what each one covers:
/// the same tips as on the flat picture (<see cref="Dabs"/>), shared by the paint and mask strokes.
/// </summary>
internal static class SurfaceDabs
{
    /// <summary>Distance between two dabs, in body units (as <see cref="Dabs.Along"/>, in radii).</summary>
    private static float Step(SurfaceDab d, BrushSettings brush) =>
        brush.Stamped ? d.Radius * 2f * Math.Clamp(brush.Stamp!.Spacing, 0.02f, 3f)
            : d.Radius * (brush.Tip == BrushTip.Spray ? 0.35f : brush.Tip == BrushTip.Airbrush ? 0.15f : 0.25f);

    /// <summary>Calls <paramref name="dab"/> for each dab from <paramref name="from"/> (excluded) to <paramref name="to"/>, with the stroke's direction there.</summary>
    public static bool Along(SurfaceDab? from, SurfaceDab to, BrushSettings brush, Func<SurfaceDab, Vector2, bool> dab)
    {
        if (from is not { } a)
            return dab(to, Vector2.Zero);
        var step = MathF.Max(Step(to, brush), 1e-7f);
        var dist = Vector3.Distance(a.Point, to.Point);
        if (brush.Stamped && dist < step)
            return false; // a picture tip waits until the stroke has gone its spacing
        var n = brush.Stamped ? Math.Clamp((int)MathF.Floor(dist / step), 1, 2000) : Math.Clamp((int)MathF.Ceiling(dist / step), 1, 2000);
        var direction = to.DirectionFrom(a);
        var changed = false;
        for (var i = 1; i <= n; i++)
        {
            var t = brush.Stamped ? i * step / MathF.Max(dist, 1e-9f) : i / (float)n;
            changed |= dab(SurfaceDab.Lerp(a, to, t), direction);
        }
        return changed;
    }

    /// <summary>Where the next stretch starts (a picture tip keeps its last stamp's place, as <see cref="Dabs.Advance"/>).</summary>
    public static SurfaceDab? Advance(SurfaceDab? from, SurfaceDab to, BrushSettings brush)
    {
        if (!brush.Stamped || from is not { } a)
            return to;
        var step = Step(to, brush);
        var dist = Vector3.Distance(a.Point, to.Point);
        if (dist < step || step <= 0)
            return a;
        var n = Math.Clamp((int)MathF.Floor(dist / step), 1, 2000);
        return SurfaceDab.Lerp(a, to, n * step / dist);
    }

    /// <summary>
    /// One dab of <paramref name="brush"/> on a picture through <paramref name="skin"/>: gives <paramref name="cover"/>
    /// (x, y, coverage 0–1, flow) for each pixel it touches.
    /// </summary>
    public static bool Dab(SurfaceFootprint skin, Matrix3x2 uvToPicture, int w, int h, SurfaceDab d, Vector2 direction,
                           BrushSettings brush, ref uint random, Func<int, int, float, float, bool> cover)
    {
        if (brush.Stamped)
        {
            var stamp = brush.Stamp!;
            var poses = stamp.Poses(direction, ref random);
            var reach = 0f;
            foreach (var p in poses)
                reach = MathF.Max(reach, p.Offset.Length() + p.Scale * 1.4143f);
            return skin.Each(d, reach, uvToPicture, w, h, (x, y, local) =>
            {
                var any = false;
                foreach (var p in poses)
                {
                    var f = stamp.At(local, p);
                    if (f > 0)
                        any |= cover(x, y, f, 1f);
                }
                return any;
            });
        }
        if (brush.Tip == BrushTip.Spray)
        {
            var speckles = Dabs.Speckles(ref random, out var size);
            return skin.Each(d, 1f + size, uvToPicture, w, h, (x, y, local) =>
            {
                var any = false;
                foreach (var s in speckles)
                {
                    var f = brush.Falloff(Vector2.Distance(local, s) / size);
                    if (f > 0)
                        any |= cover(x, y, f, 1f);
                }
                return any;
            });
        }
        var flow = brush.Tip == BrushTip.Airbrush ? brush.Flow : 1f;
        return skin.Each(d, 1f, uvToPicture, w, h, (x, y, local) =>
        {
            var f = brush.Falloff(local.Length());
            if (f > 0 && brush.Tip == BrushTip.Chalk)
                f = BrushSettings.Chalk(f, x, y);
            return f > 0 && cover(x, y, f, flow);
        });
    }

    /// <summary>
    /// A dab kept at least <paramref name="minPixels"/> in radius on the picture; <paramref name="thin"/> is how much
    /// of that the brush itself covers (as <see cref="PaintStroke.Thinness"/>).
    /// </summary>
    public static SurfaceDab AtLeast(SurfaceFootprint skin, Matrix3x2 uvToPicture, int w, int h, SurfaceDab d, float minPixels, out float thin)
    {
        thin = 1f;
        var ppu = skin.PixelsPerUnit(d.Point, uvToPicture, w, h);
        if (ppu <= 0)
            return d;
        var px = d.Radius * ppu;
        thin = Math.Clamp(px / minPixels, 0.05f, 1f);
        return px < minPixels ? d with { Radius = minPixels / ppu } : d;
    }
}
