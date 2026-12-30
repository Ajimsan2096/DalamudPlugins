using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Finds points of the skins of a body, by their place or by their texture. Several threads can look at once.</summary>
public sealed class SurfaceIndex
{
    private const int UvCells = 128;
    /// <summary>How far a triangle that looks another way counts as: keeps a finger, or a thigh, from being taken for the next one.</summary>
    private const float Turned = 0.04f;
    private const float Away = -0.2f;

    public readonly record struct Hit(int Triangle, Vector3 Weights, float Distance);

    /// <summary>What one thread needs to search.</summary>
    public sealed class Search
    {
        internal int[] Stamp = Array.Empty<int>();
        internal int Query;
        internal int Last = -1;
    }

    private readonly Vector3[] pos, nrm;
    private readonly Vector2[] uv;
    private readonly int[] skin, place, byPlace;
    private readonly Vector3 min;
    private readonly float cell;
    private readonly int nx, ny, nz;
    private readonly int[] start, items;
    private readonly List<int>?[] uvGrid = new List<int>?[UvCells * UvCells];

    public int Triangles => skin.Length;

    public SurfaceIndex(IEnumerable<(int Skin, IEnumerable<BakeSurface> Surfaces)> skins)
    {
        List<Vector3> p = new(), n = new();
        List<Vector2> t = new();
        List<int> of = new(), order = new(), known = new();
        foreach (var (id, surfaces) in skins)
            foreach (var s in surfaces)
                for (var k = 0; k + 2 < s.Indices.Length; k += 3)
                {
                    int a = s.Indices[k], b = s.Indices[k + 1], c = s.Indices[k + 2];
                    var face = Vector3.Cross(s.Positions[b] - s.Positions[a], s.Positions[c] - s.Positions[a]);
                    known.Add(face.LengthSquared() < 1e-20f ? -1 : of.Count);
                    if (known[^1] < 0)
                        continue;
                    order.Add(known.Count - 1);
                    var low = Vector2.Min(s.Uvs[a], Vector2.Min(s.Uvs[b], s.Uvs[c]));
                    var shift = new Vector2(MathF.Floor(low.X), MathF.Floor(low.Y));
                    foreach (var i in (ReadOnlySpan<int>)[a, b, c])
                    {
                        p.Add(s.Positions[i]);
                        n.Add(i < s.Normals.Length && s.Normals[i].LengthSquared() > 1e-12f ? s.Normals[i] : face);
                        t.Add(s.Uvs[i] - shift);
                    }
                    of.Add(id);
                }
        (pos, nrm, uv, skin) = (p.ToArray(), n.ToArray(), t.ToArray(), of.ToArray());
        (place, byPlace) = (order.ToArray(), known.ToArray());

        Vector3 lo = Vector3.Zero, hi = Vector3.Zero;
        if (pos.Length > 0)
            lo = hi = pos[0];
        foreach (var v in pos)
        {
            lo = Vector3.Min(lo, v);
            hi = Vector3.Max(hi, v);
        }
        var size = hi - lo;
        cell = MathF.Max(0.01f, MathF.Max(size.X, MathF.Max(size.Y, size.Z)) / 96f);
        min = lo - new Vector3(cell);
        (nx, ny, nz) = ((int)(size.X / cell) + 3, (int)(size.Y / cell) + 3, (int)(size.Z / cell) + 3);
        start = new int[nx * ny * nz + 1];
        items = Array.Empty<int>();
        // Counted first, placed after: one array for the whole grid.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var tri = 0; tri < skin.Length; tri++)
            {
                var (x0, y0, z0) = Cell(Vector3.Min(pos[tri * 3], Vector3.Min(pos[tri * 3 + 1], pos[tri * 3 + 2])));
                var (x1, y1, z1) = Cell(Vector3.Max(pos[tri * 3], Vector3.Max(pos[tri * 3 + 1], pos[tri * 3 + 2])));
                for (var z = z0; z <= z1; z++)
                    for (var y = y0; y <= y1; y++)
                        for (var x = x0; x <= x1; x++)
                        {
                            var at = (z * ny + y) * nx + x;
                            if (pass == 0)
                                start[at + 1]++;
                            else
                                items[--start[at + 1]] = tri;
                        }
            }
            if (pass > 0)
                break;
            for (var i = 1; i < start.Length; i++)
                start[i] += start[i - 1];
            items = new int[start[^1]];
        }
        // Placing left each start one cell late.
        Array.Copy(start, 1, start, 0, start.Length - 1);
        start[^1] = items.Length;

        for (var tri = 0; tri < skin.Length; tri++)
        {
            var low = Vector2.Min(uv[tri * 3], Vector2.Min(uv[tri * 3 + 1], uv[tri * 3 + 2]));
            var high = Vector2.Max(uv[tri * 3], Vector2.Max(uv[tri * 3 + 1], uv[tri * 3 + 2]));
            for (var y = UvCell(low.Y); y <= UvCell(high.Y); y++)
                for (var x = UvCell(low.X); x <= UvCell(high.X); x++)
                    (uvGrid[y * UvCells + x] ??= new List<int>()).Add(tri);
        }
    }

    private (int X, int Y, int Z) Cell(Vector3 p)
    {
        var c = (p - min) / cell;
        return (Math.Clamp((int)c.X, 0, nx - 1), Math.Clamp((int)c.Y, 0, ny - 1), Math.Clamp((int)c.Z, 0, nz - 1));
    }

    private static int UvCell(float v) => Math.Clamp((int)(v * UvCells), 0, UvCells - 1);

    public int SkinOf(Hit h) => skin[h.Triangle];
    public Vector3 Position(Hit h) => pos[h.Triangle * 3] * h.Weights.X + pos[h.Triangle * 3 + 1] * h.Weights.Y + pos[h.Triangle * 3 + 2] * h.Weights.Z;
    public Vector2 Uv(Hit h) => uv[h.Triangle * 3] * h.Weights.X + uv[h.Triangle * 3 + 1] * h.Weights.Y + uv[h.Triangle * 3 + 2] * h.Weights.Z;

    public Vector3 Normal(Hit h)
    {
        var n = nrm[h.Triangle * 3] * h.Weights.X + nrm[h.Triangle * 3 + 1] * h.Weights.Y + nrm[h.Triangle * 3 + 2] * h.Weights.Z;
        return n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
    }

    public (Vector3 A, Vector3 B, Vector3 C) Corners(int triangle) => (pos[triangle * 3], pos[triangle * 3 + 1], pos[triangle * 3 + 2]);
    public (Vector2 A, Vector2 B, Vector2 C) CornerUvs(int triangle) => (uv[triangle * 3], uv[triangle * 3 + 1], uv[triangle * 3 + 2]);
    public int SkinOf(int triangle) => skin[triangle];

    /// <summary>The same point on the same skins in another shape, or null if that triangle has no area there.</summary>
    public Hit? On(SurfaceIndex other, Hit h) =>
        place[h.Triangle] is var at && at < other.byPlace.Length && other.byPlace[at] is var t && t >= 0 ? h with { Triangle = t } : null;

    /// <summary>Which way a triangle's texture grows: metres for the whole picture, to the right and down.</summary>
    public (Vector3 T, Vector3 B) Frame(int triangle) =>
        Baker.TangentFrame(pos[triangle * 3], pos[triangle * 3 + 1], pos[triangle * 3 + 2], uv[triangle * 3], uv[triangle * 3 + 1], uv[triangle * 3 + 2]);

    /// <summary>The nearest point that looks more or less the same way.</summary>
    public bool Nearest(Vector3 p, Vector3 normal, float reach, Search search, out Hit hit)
    {
        hit = default;
        if (skin.Length == 0)
            return false;
        if (search.Stamp.Length != skin.Length)
            search.Stamp = new int[skin.Length];
        if (++search.Query == int.MaxValue)
        {
            Array.Clear(search.Stamp);
            search.Query = 1;
        }
        var n = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.Zero;
        var best = reach * reach + 4 * Turned * Turned;
        var found = false;
        // Points looked for one after another are usually together: the last triangle leaves little left to look at.
        if (search.Last >= 0 && search.Last < skin.Length)
            Try(search.Last, p, n, reach, search, ref best, ref hit, ref found);
        // A hair more than the distance: squared again it could be less than what it came from, and never be enough.
        const float Hair = 1.0001f;
        var r = found ? MathF.Sqrt(best) * Hair : cell;
        while (true)
        {
            r = MathF.Min(r, reach);
            var (x0, y0, z0) = Cell(p - new Vector3(r));
            var (x1, y1, z1) = Cell(p + new Vector3(r));
            for (var z = z0; z <= z1; z++)
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var at = (z * ny + y) * nx + x;
                        for (var i = start[at]; i < start[at + 1]; i++)
                            Try(items[i], p, n, reach, search, ref best, ref hit, ref found);
                    }
            if (r >= reach || found && best <= r * r)
                break;
            r = found ? MathF.Sqrt(best) * Hair : r * 2.5f;
        }
        if (found)
            search.Last = hit.Triangle;
        return found;
    }

    private void Try(int t, Vector3 p, Vector3 n, float reach, Search search, ref float best, ref Hit hit, ref bool found)
    {
        if (search.Stamp[t] == search.Query)
            return;
        search.Stamp[t] = search.Query;
        var w = MirrorMap.Closest(p, pos[t * 3], pos[t * 3 + 1], pos[t * 3 + 2]);
        var q = pos[t * 3] * w.X + pos[t * 3 + 1] * w.Y + pos[t * 3 + 2] * w.Z;
        var d = Vector3.DistanceSquared(p, q);
        if (d >= best || d > reach * reach)
            return;
        var h = new Hit(t, w, MathF.Sqrt(d));
        var score = d;
        if (n != Vector3.Zero)
        {
            var facing = Vector3.Dot(n, Normal(h));
            if (facing < Away)
                return;
            var turned = Turned * (1 - facing);
            score += turned * turned;
        }
        if (score >= best)
            return;
        best = score;
        hit = h;
        found = true;
    }

    /// <summary>Every place of a skin with that point of its texture: two when both sides share it.</summary>
    public void AtUv(int ofSkin, Vector2 at, List<Hit> hits)
    {
        hits.Clear();
        at -= new Vector2(MathF.Floor(at.X), MathF.Floor(at.Y));
        for (var wrap = 0; wrap < 4; wrap++)
        {
            var q = at + new Vector2(wrap & 1, wrap >> 1);
            if (uvGrid[UvCell(q.Y) * UvCells + UvCell(q.X)] is not { } list)
                continue;
            foreach (var t in list)
            {
                if (skin[t] != ofSkin)
                    continue;
                Vector2 a = uv[t * 3], b = uv[t * 3 + 1], c = uv[t * 3 + 2];
                var area = Cross(b - a, c - a);
                if (MathF.Abs(area) < 1e-14f)
                    continue;
                float w0 = Cross(b - q, c - q) / area, w1 = Cross(c - q, a - q) / area, w2 = 1 - w0 - w1;
                if (w0 < -1e-5f || w1 < -1e-5f || w2 < -1e-5f)
                    continue;
                var h = new Hit(t, new Vector3(w0, w1, w2), 0);
                var place = Position(h);
                if (!hits.Exists(o => Vector3.DistanceSquared(Position(o), place) < 1e-6f))
                    hits.Add(h);
            }
        }
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
