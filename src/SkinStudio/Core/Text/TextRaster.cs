using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace SkinStudio.Core;

/// <summary>Turns outlines into how much of each pixel they cover, and that into distances to the edge.</summary>
public static class TextRaster
{
    private const int Lines = 16;

    private readonly record struct Edge(float X, float Top, float Bottom, float Slope, int Way);

    /// <summary>
    /// The share of each pixel inside the closed outlines, 0 to 1, by the nonzero rule: letters whose strokes overlap,
    /// as in many fonts, have no holes where they do.
    /// </summary>
    public static float[] Cover(IReadOnlyList<Vector2[]> outlines, int width, int height, CancellationToken ct = default)
    {
        var edges = new List<Edge>();
        foreach (var o in outlines)
            for (var i = 0; i < o.Length; i++)
            {
                Vector2 a = o[i], b = o[(i + 1) % o.Length];
                if (a.Y == b.Y || !float.IsFinite(a.X + a.Y + b.X + b.Y))
                    continue;
                var way = 1;
                if (a.Y > b.Y)
                    (a, b, way) = (b, a, -1);
                if (b.Y <= 0 || a.Y >= height)
                    continue;
                edges.Add(new Edge(a.X, a.Y, b.Y, (b.X - a.X) / (b.Y - a.Y), way));
            }
        // Each row only looks at the edges that cross it.
        var first = new int[height + 1];
        foreach (var e in edges)
            for (var y = Math.Max(0, (int)e.Top); y <= Math.Min(height - 1, (int)e.Bottom); y++)
                first[y + 1]++;
        for (var y = 0; y < height; y++)
            first[y + 1] += first[y];
        var at = (int[])first.Clone();
        var rows = new int[first[height]];
        for (var i = 0; i < edges.Count; i++)
            for (var y = Math.Max(0, (int)edges[i].Top); y <= Math.Min(height - 1, (int)edges[i].Bottom); y++)
                rows[at[y]++] = i;

        var cover = new float[width * height];
        Parallel.For(0, height, new ParallelOptions { CancellationToken = ct }, () => new List<(float X, int Way)>(), (y, _, crossings) =>
        {
            var row = cover.AsSpan(y * width, width);
            for (var s = 0; s < Lines; s++)
            {
                var sy = y + (s + 0.5f) / Lines;
                crossings.Clear();
                for (var k = first[y]; k < first[y + 1]; k++)
                {
                    var e = edges[rows[k]];
                    if (e.Top <= sy && sy < e.Bottom)
                        crossings.Add((e.X + (sy - e.Top) * e.Slope, e.Way));
                }
                crossings.Sort(static (p, q) => p.X.CompareTo(q.X));
                var winding = 0;
                for (var k = 0; k + 1 < crossings.Count; k++)
                {
                    winding += crossings[k].Way;
                    if (winding != 0)
                        Fill(row, crossings[k].X, crossings[k + 1].X);
                }
            }
            for (var x = 0; x < width; x++)
                row[x] = Math.Clamp(row[x], 0f, 1f);
            return crossings;
        }, static _ => { });
        return cover;
    }

    private static void Fill(Span<float> row, float from, float to)
    {
        const float one = 1f / Lines;
        from = Math.Clamp(from, 0, row.Length);
        to = Math.Clamp(to, 0, row.Length);
        if (to <= from)
            return;
        int a = (int)from, b = (int)to;
        if (a == b)
        {
            row[a] += (to - from) * one;
            return;
        }
        row[a] += (a + 1 - from) * one;
        for (var x = a + 1; x < b; x++)
            row[x] += one;
        if (b < row.Length)
            row[b] += (to - b) * one;
    }

    /// <summary>The distance in pixels from each one to the edge of the letters: positive outside, negative inside.</summary>
    public static float[] Distance(float[] cover, int width, int height, CancellationToken ct = default)
    {
        const float far = 1e10f;
        var outside = new float[cover.Length];
        var inside = new float[cover.Length];
        Parallel.For(0, height, y =>
        {
            for (var i = y * width; i < (y + 1) * width; i++)
            {
                var a = cover[i];
                var d = 0.5f - a;
                outside[i] = a >= 0.999f ? 0 : a <= 0.001f ? far : d > 0 ? d * d : 0;
                inside[i] = a <= 0.001f ? 0 : a >= 0.999f ? far : d < 0 ? d * d : 0;
            }
        });
        Squared(outside, width, height, ct);
        Squared(inside, width, height, ct);
        Parallel.For(0, height, y =>
        {
            for (var i = y * width; i < (y + 1) * width; i++)
                outside[i] = MathF.Sqrt(Math.Min(outside[i], 1e9f)) - MathF.Sqrt(Math.Min(inside[i], 1e9f));
        });
        return outside;
    }

    /// <summary>Felzenszwalb and Huttenlocher's distance transform, columns first and rows after.</summary>
    private static void Squared(float[] grid, int width, int height, CancellationToken ct)
    {
        var options = new ParallelOptions { CancellationToken = ct };
        var most = Math.Max(width, height);
        (float[] F, int[] V, float[] Z) Room() => (new float[most], new int[most], new float[most + 1]);
        Parallel.For(0, width, options, Room, (x, _, r) => { Line(grid, x, width, height, r.F, r.V, r.Z); return r; }, static _ => { });
        Parallel.For(0, height, options, Room, (y, _, r) => { Line(grid, y * width, 1, width, r.F, r.V, r.Z); return r; }, static _ => { });
    }

    private static void Line(float[] grid, int start, int step, int n, float[] f, int[] v, float[] z)
    {
        v[0] = 0;
        z[0] = float.NegativeInfinity;
        z[1] = float.PositiveInfinity;
        f[0] = grid[start];
        var k = 0;
        for (var q = 1; q < n; q++)
        {
            f[q] = grid[start + q * step];
            var q2 = (double)q * q;
            double s;
            do
            {
                var r = v[k];
                s = (f[q] - f[r] + q2 - (double)r * r) / (q - r) / 2;
            }
            while (s <= z[k] && --k > -1);
            k++;
            v[k] = q;
            z[k] = (float)s;
            z[k + 1] = float.PositiveInfinity;
        }
        k = 0;
        for (var q = 0; q < n; q++)
        {
            while (z[k + 1] < q)
                k++;
            var r = v[k];
            grid[start + q * step] = f[r] + (float)(q - r) * (q - r);
        }
    }

    /// <summary>Three box blurs in each direction, which is as good as a Gaussian one to the eye.</summary>
    public static void Blur(float[] map, int width, int height, float radius, CancellationToken ct = default)
    {
        if (radius < 0.3f)
            return;
        // A fractional box, so a slider moves smoothly.
        var half = MathF.Max(0.2f, radius * 0.58f);
        var options = new ParallelOptions { CancellationToken = ct };
        var most = Math.Max(width, height);
        Parallel.For(0, height, options, () => (new float[most], new float[most]), (y, _, r) => { Boxes(map, y * width, 1, width, half, r.Item1, r.Item2); return r; }, static _ => { });
        Parallel.For(0, width, options, () => (new float[most], new float[most]), (x, _, r) => { Boxes(map, x, width, height, half, r.Item1, r.Item2); return r; }, static _ => { });
    }

    private static void Boxes(float[] map, int start, int step, int n, float half, float[] a, float[] b)
    {
        for (var i = 0; i < n; i++)
            a[i] = map[start + i * step];
        var whole = (int)half;
        var part = half - whole;
        var weight = 1f / (2 * half + 1);
        for (var pass = 0; pass < 3; pass++)
        {
            float At(int i) => i >= 0 && i < n ? a[i] : 0f;
            double sum = 0;
            for (var i = 0; i <= whole; i++)
                sum += At(i);
            for (var i = 0; i < n; i++)
            {
                b[i] = (float)(sum + part * (At(i - whole - 1) + At(i + whole + 1))) * weight;
                sum += At(i + whole + 1) - At(i - whole);
            }
            (a, b) = (b, a);
        }
        for (var i = 0; i < n; i++)
            map[start + i * step] = Math.Max(0f, a[i]);
    }

    /// <summary>Smooth noise, 0 to 1.</summary>
    public static float Noise(float x, float y, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float tx = x - ix, ty = y - iy;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        float top = Hash(ix, iy, seed) * (1 - tx) + Hash(ix + 1, iy, seed) * tx, bottom = Hash(ix, iy + 1, seed) * (1 - tx) + Hash(ix + 1, iy + 1, seed) * tx;
        return top * (1 - ty) + bottom * ty;
    }

    private static float Hash(int x, int y, int seed)
    {
        var h = unchecked((uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2147483647u);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0xFFFFFF;
    }
}
