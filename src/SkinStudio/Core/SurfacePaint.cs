using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace SkinStudio.Core;

public readonly record struct SurfaceDab(Vector3 Point, Vector3 Normal, Vector3 Right, Vector3 Down, float Radius)
{
    public const float MinFacing = -0.17f;

    public static SurfaceDab? At(Vector3 point, Vector3 normal, Vector3 screenRight, Vector3 screenDown, float radius)
    {
        if (normal.LengthSquared() < 1e-12f || !(radius > 0))
            return null;
        var n = Vector3.Normalize(normal);
        var r = screenRight - n * Vector3.Dot(screenRight, n);
        if (r.LengthSquared() < 1e-8f)
            r = Vector3.Cross(screenDown, n);
        if (r.LengthSquared() < 1e-8f)
            return null;
        r = Vector3.Normalize(r);
        var d = Vector3.Cross(n, r);
        if (Vector3.Dot(d, screenDown) < 0)
            d = -d;
        return new SurfaceDab(point, n, r, d, radius);
    }

    public SurfaceDab Reflected(Vector3 at) =>
        new(at, Symmetry.Reflect(Normal), Symmetry.Reflect(Right), Symmetry.Reflect(Down), Radius);

    public Vector2 Unrolled(Vector3 q, Vector3 normal)
    {
        var d = q - Point;
        var flat = new Vector2(Vector3.Dot(d, Right), Vector3.Dot(d, Down));
        var lean = new Vector2(Vector3.Dot(normal, Right), Vector3.Dot(normal, Down));
        var sin = lean.Length();
        if (sin < 1e-3f)
            return flat;
        lean /= sin;
        var angle = MathF.Min(MathF.Atan2(sin, Vector3.Dot(normal, Normal)), 2.18f);
        var along = Vector2.Dot(flat, lean);
        return flat + lean * (along * (angle / MathF.Max(MathF.Sin(angle), 1e-3f) - 1f));
    }

    public Vector2 DirectionFrom(SurfaceDab from)
    {
        var d = Point - from.Point;
        return new Vector2(Vector3.Dot(d, Right), Vector3.Dot(d, Down));
    }

    public static SurfaceDab Lerp(SurfaceDab a, SurfaceDab b, float t)
    {
        var n = Vector3.Lerp(a.Normal, b.Normal, t);
        n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : b.Normal;
        var down = Vector3.Lerp(a.Down, b.Down, t);
        return At(Vector3.Lerp(a.Point, b.Point, t), n, Vector3.Lerp(a.Right, b.Right, t), down, a.Radius + (b.Radius - a.Radius) * t)
               ?? b with { Point = Vector3.Lerp(a.Point, b.Point, t) };
    }
}

public sealed class SurfaceFootprint
{
    public const float RimPixels = 1.5f;

    private readonly Vector3[] positions;
    private readonly Vector2[] uvs;
    private readonly Vector3[] normals;
    private readonly Vector3[] corners;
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
                var n = i2 < s.Normals.Length ? s.Normals[i0] + s.Normals[i1] + s.Normals[i2] : Vector3.Zero;
                if (n.LengthSquared() < 1e-12f)
                    n = Vector3.Cross(b - a, c - a);
                if (n.LengthSquared() < 1e-20f)
                    continue;
                pos.Add(a);
                pos.Add(b);
                pos.Add(c);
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

    private List<int> Near(Vector3 p, float reach)
    {
        lock (seen)
            return Search(p, reach);
    }

    private List<int> Search(Vector3 p, float reach)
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

    public bool Touches(SurfaceDab dab)
    {
        foreach (var t in Near(dab.Point, dab.Radius))
            if (Vector3.Dot(normals[t], dab.Normal) >= SurfaceDab.MinFacing)
                return true;
        return false;
    }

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

    public bool Each(SurfaceDab dab, float reach, Matrix3x2 uvToPicture, int w, int h, Func<int, int, Vector2, bool> apply)
    {
        var world = dab.Radius * MathF.Max(reach, 1e-3f);
        var best = Interlocked.Exchange(ref spare, null) ?? new Footprint();
        best.Start(w, h);
        var size = new Vector2(w, h);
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
            var over = 1f / area;
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var wa = Cross(b - p, c - p) * over;
                    var wb = Cross(c - p, a - p) * over;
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
                    best.Offer(x, y, inside, local);
                }
            }
        }
        var changed = false;
        foreach (var (x, y) in best.Pixels)
            changed |= apply(x, y, best.Local(x, y));
        spare = best;
        return changed;
    }

    private Footprint? spare;

    private sealed class Footprint
    {
        private readonly record struct Cell(int Dab, float Inside, Vector2 Local);

        private Cell[]?[] squares = Array.Empty<Cell[]?>();
        private int width, height, columns, dab;

        public List<(int X, int Y)> Pixels { get; } = new();

        public void Start(int w, int h)
        {
            if (w != width || h != height || dab == int.MaxValue)
            {
                (width, height, dab) = (w, h, 0);
                columns = (w + TileLog.Side - 1) / TileLog.Side;
                squares = new Cell[columns * ((h + TileLog.Side - 1) / TileLog.Side)][];
            }
            dab++;
            Pixels.Clear();
        }

        private ref Cell At(int x, int y) =>
            ref (squares[(y >> TileLog.Shift) * columns + (x >> TileLog.Shift)] ??= new Cell[TileLog.Side * TileLog.Side])
                [(y & TileLog.Side - 1) << TileLog.Shift | x & TileLog.Side - 1];

        public void Offer(int x, int y, float inside, Vector2 local)
        {
            ref var cell = ref At(x, y);
            if (cell.Dab != dab)
                Pixels.Add((x, y));
            else if (cell.Inside >= inside)
                return;
            cell = new Cell(dab, inside, local);
        }

        public Vector2 Local(int x, int y) => At(x, y).Local;
    }
}

public sealed class PlaneMap
{
    private readonly int[] cells;
    private readonly int size;
    private readonly float cell, reach;
    private readonly Vector2[] local;
    private readonly Vector2[] uvs;

    internal PlaneMap(int[] cells, int size, float cell, float reach, Vector2[] local, Vector2[] uvs)
    {
        this.cells = cells;
        this.size = size;
        this.cell = cell;
        this.reach = reach;
        this.local = local;
        this.uvs = uvs;
    }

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

internal static class SurfaceDabs
{
    private static float Step(SurfaceDab d, BrushSettings brush) =>
        brush.Stamped ? d.Radius * 2f * Math.Clamp(brush.Stamp!.Spacing, 0.02f, 3f)
            : d.Radius * (brush.Tip == BrushTip.Spray ? 0.35f : brush.Tip == BrushTip.Airbrush ? 0.15f : 0.25f);

    public static bool Along(SurfaceDab? from, SurfaceDab to, BrushSettings brush, Func<SurfaceDab, Vector2, bool> dab)
    {
        if (from is not { } a)
            return dab(to, Vector2.Zero);
        var step = MathF.Max(Step(to, brush), 1e-7f);
        var dist = Vector3.Distance(a.Point, to.Point);
        if (brush.Stamped && dist < step)
            return false;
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

    public static bool Dab(SurfaceFootprint skin, Matrix3x2 uvToPicture, int w, int h, SurfaceDab d, Vector2 direction,
                           BrushSettings brush, ref uint random, Func<int, int, Vector2, float, float, bool> cover)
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
                        any |= cover(x, y, local, f, 1f);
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
                        any |= cover(x, y, local, f, 1f);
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
            return f > 0 && cover(x, y, local, f, flow);
        });
    }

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
