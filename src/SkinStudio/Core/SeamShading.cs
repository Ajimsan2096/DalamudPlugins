using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Hides the lines the 3D view would show where two pieces of skin meet (hand and arm, torso and legs, two islands of
/// a texture): each piece brings its own normals and normal map, so the light jumps at the join. Here both sides are
/// brought to the same light at the join, and the change fades out over <see cref="Reach"/>. Only for the 3D view's
/// light: the model, the textures and what is painted stay as they are.
/// </summary>
public static class SeamShading
{
    /// <summary>How far (metres) from a join the light is evened out.</summary>
    public const float Reach = 0.03f;
    /// <summary>Vertices this close (metres) are the same point of the join.</summary>
    private const float Same = 0.001f;
    /// <summary>A border vertex with no twin takes the nearest border of another piece, up to this far (metres).</summary>
    private const float Gap = 0.004f;
    /// <summary>Only skin facing about the same way is joined (not lips, fingers or hard edges).</summary>
    private const float Facing = 0.7f;
    private const int Rounds = 40;

    private readonly record struct Border(int Mesh, int Vertex, Vector3 Position, Vector3 Normal, Vector3 Light);

    /// <summary>For each mesh, what to add to the lit normal at each vertex (null: nothing).</summary>
    /// <param name="normals">Normal texture of each skin, as it was before painting, so strokes don't change the result.</param>
    public static Vector3[]?[] Compute(IReadOnlyList<RenderMesh> meshes, IReadOnlyList<RgbaImage?> normals, bool greenDown)
    {
        var result = new Vector3[]?[meshes.Count];
        var borders = new List<Border>();
        var edges = new List<(int A, int B)>(); // open edges, as indices in borders
        for (var m = 0; m < meshes.Count; m++)
            if (meshes[m].Pickable)
                AddBorders(meshes[m], m, meshes[m].Skin < normals.Count ? normals[meshes[m].Skin] : null, greenDown, borders, edges);

        var grid = new Dictionary<(int, int, int), List<int>>();
        for (var i = 0; i < borders.Count; i++)
            Put(grid, Cell(borders[i].Position), i);
        // Edges by the cells they go through, for borders whose vertices don't match.
        var edgeGrid = new Dictionary<(int, int, int), List<int>>();
        for (var e = 0; e < edges.Count; e++)
        {
            Vector3 a = borders[edges[e].A].Position, b = borders[edges[e].B].Position;
            var steps = Math.Clamp((int)MathF.Ceiling(Vector3.Distance(a, b) / Gap), 1, 256);
            var last = (int.MinValue, 0, 0);
            for (var k = 0; k <= steps; k++)
                if (Cell(Vector3.Lerp(a, b, k / (float)steps)) is var c && c != last)
                    Put(edgeGrid, last = c, e);
        }

        var known = new Dictionary<int, Vector3>[meshes.Count];
        for (var i = 0; i < borders.Count; i++)
        {
            var at = borders[i];
            var sum = at.Light;
            var twins = 0;
            foreach (var j in Around(grid, at.Position))
                if (j != i && Vector3.DistanceSquared(borders[j].Position, at.Position) <= Same * Same && Vector3.Dot(borders[j].Normal, at.Normal) > Facing)
                {
                    sum += borders[j].Light;
                    twins++;
                }
            if (twins == 0)
            {
                var best = Gap * Gap;
                Vector3? other = null;
                foreach (var e in Around(edgeGrid, at.Position))
                {
                    Border a = borders[edges[e].A], b = borders[edges[e].B];
                    if (a.Mesh == at.Mesh)
                        continue;
                    var ab = b.Position - a.Position;
                    var t = ab.LengthSquared() > 1e-14f ? Math.Clamp(Vector3.Dot(at.Position - a.Position, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
                    var d = Vector3.DistanceSquared(a.Position + ab * t, at.Position);
                    if (d >= best || Vector3.Dot(Vector3.Lerp(a.Normal, b.Normal, t), at.Normal) <= Facing)
                        continue;
                    best = d;
                    other = Vector3.Lerp(a.Light, b.Light, t);
                }
                if (other == null)
                    continue;
                sum += other.Value;
            }
            if (sum.LengthSquared() > 1e-6f)
                (known[at.Mesh] ??= new Dictionary<int, Vector3>())[at.Vertex] = Vector3.Normalize(sum) - at.Light;
        }
        for (var m = 0; m < meshes.Count; m++)
            if (known[m] != null)
                result[m] = Spread(meshes[m].Surface, known[m]);
        return result;
    }

    /// <summary>The vertices and edges where a mesh (or an island of its texture) ends, with the light normal there.</summary>
    private static void AddBorders(RenderMesh mesh, int index, RgbaImage? map, bool greenDown, List<Border> borders, List<(int, int)> edges)
    {
        var s = mesh.Surface;
        var uses = new Dictionary<(int, int), int>();
        for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            for (var k = 0; k < 3; k++)
            {
                var key = Key(s.Indices[t + k], s.Indices[t + (k + 1) % 3]);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        var open = uses.Where(u => u.Value == 1 && u.Key.Item1 != u.Key.Item2).Select(u => u.Key).ToList();
        var light = new Dictionary<int, Vector3>();
        foreach (var (a, b) in open)
            light[a] = light[b] = Vector3.Zero;
        for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            for (var k = 0; k < 3; k++)
            {
                var v = s.Indices[t + k];
                if (!light.TryGetValue(v, out var sum))
                    continue;
                // A little inside the triangle, at a few places: the map's fine detail evens out and its border isn't read.
                int i0 = s.Indices[t], i1 = s.Indices[t + 1], i2 = s.Indices[t + 2];
                var middle = (s.Uvs[i0] + s.Uvs[i1] + s.Uvs[i2]) / 3;
                for (var q = 1; q <= 3; q++)
                    sum += SoftRenderer.Shade(map, Vector2.Lerp(s.Uvs[v], middle, q * 0.15f), greenDown, mesh.Tangents[t / 3], mesh.Bitangents[t / 3], Unit(s.Normals[v]));
                light[v] = sum;
            }
        var ids = new Dictionary<int, int>();
        foreach (var (v, sum) in light)
        {
            ids[v] = borders.Count;
            borders.Add(new Border(index, v, s.Positions[v], Unit(s.Normals[v]), Unit(sum)));
        }
        edges.AddRange(open.Select(e => (ids[e.Item1], ids[e.Item2])));
    }

    /// <summary>Fades the change at the borders into the mesh, along its triangles, down to nothing at <see cref="Reach"/>.</summary>
    private static Vector3[] Spread(BakeSurface s, Dictionary<int, Vector3> known)
    {
        var distance = new Dictionary<int, float>();
        var links = new HashSet<int>[s.Positions.Length];
        for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            for (var k = 0; k < 3; k++)
            {
                int a = s.Indices[t + k], b = s.Indices[t + (k + 1) % 3];
                (links[a] ??= new HashSet<int>()).Add(b);
                (links[b] ??= new HashSet<int>()).Add(a);
            }
        var queue = new PriorityQueue<int, float>();
        foreach (var v in known.Keys)
        {
            distance[v] = 0;
            queue.Enqueue(v, 0);
        }
        while (queue.TryDequeue(out var v, out var d))
        {
            if (d > distance[v])
                continue;
            foreach (var o in links[v])
            {
                var next = d + Vector3.Distance(s.Positions[v], s.Positions[o]);
                if (next >= Reach || distance.TryGetValue(o, out var old) && old <= next)
                    continue;
                distance[o] = next;
                queue.Enqueue(o, next);
            }
        }
        var result = new Vector3[s.Positions.Length];
        foreach (var (v, delta) in known)
            result[v] = delta;
        var free = distance.Keys.Where(v => !known.ContainsKey(v)).OrderBy(v => distance[v]).ToList();
        for (var round = 0; round < Rounds; round++)
            foreach (var v in free)
            {
                var sum = Vector3.Zero;
                foreach (var o in links[v])
                    sum += result[o];
                result[v] = sum / links[v].Count;
            }
        return result;
    }

    private static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitZ;

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    private static (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / Gap), (int)MathF.Floor(p.Y / Gap), (int)MathF.Floor(p.Z / Gap));

    private static void Put(Dictionary<(int, int, int), List<int>> grid, (int, int, int) cell, int value)
    {
        if (!grid.TryGetValue(cell, out var list))
            grid[cell] = list = new List<int>();
        list.Add(value);
    }

    private static IEnumerable<int> Around(Dictionary<(int, int, int), List<int>> grid, Vector3 p)
    {
        var (x, y, z) = Cell(p);
        for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                for (var dz = -1; dz <= 1; dz++)
                    if (grid.TryGetValue((x + dx, y + dy, z + dz), out var list))
                        foreach (var i in list)
                            yield return i;
    }
}
