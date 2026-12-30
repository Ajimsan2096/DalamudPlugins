using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Goes over the pixels of a texture that a surface uses.</summary>
public static class UvRaster
{
    public delegate void Spot(int pixel, BakeSurface surface, int i0, int i1, int i2, Vector3 weights);

    public static void Each(IEnumerable<BakeSurface> surfaces, int w, int h, Spot spot)
    {
        var size = new Vector2(w, h);
        foreach (var s in surfaces)
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int i0 = s.Indices[t], i1 = s.Indices[t + 1], i2 = s.Indices[t + 2];
                var mid = (s.Uvs[i0] + s.Uvs[i1] + s.Uvs[i2]) / 3f;
                var shift = new Vector2(MathF.Floor(mid.X), MathF.Floor(mid.Y));
                Vector2 a = (s.Uvs[i0] - shift) * size, b = (s.Uvs[i1] - shift) * size, c = (s.Uvs[i2] - shift) * size;
                var area = Cross(b - a, c - a);
                if (MathF.Abs(area) < 1e-6f)
                    continue;
                Vector2 lo = Vector2.Min(a, Vector2.Min(b, c)), hi = Vector2.Max(a, Vector2.Max(b, c));
                int x0 = Math.Max(0, (int)MathF.Floor(lo.X)), x1 = Math.Min(w - 1, (int)MathF.Ceiling(hi.X));
                int y0 = Math.Max(0, (int)MathF.Floor(lo.Y)), y1 = Math.Min(h - 1, (int)MathF.Ceiling(hi.Y));
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float wa = Cross(c - b, p - b) / area, wb = Cross(a - c, p - c) / area, wc = 1 - wa - wb;
                        if (wa >= -1e-4f && wb >= -1e-4f && wc >= -1e-4f)
                            spot(y * w + x, s, i0, i1, i2, new Vector3(wa, wb, wc));
                    }
            }
    }

    public static bool[] Cover(IEnumerable<BakeSurface> surfaces, int w, int h)
    {
        var cover = new bool[w * h];
        Each(surfaces, w, h, (pixel, _, _, _, _, _) => cover[pixel] = true);
        return cover;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
