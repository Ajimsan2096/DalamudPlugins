using System;
using System.Collections.Generic;
using System.Numerics;
using ModCurator.Fixes;

namespace SkinStudio.Core;

/// <summary>Draws the edges of meshes in texture space into a transparent picture (the UV layout).</summary>
public static class Wireframe
{
    /// <summary>
    /// A <paramref name="size"/>×<paramref name="size"/> RGBA picture with every triangle edge of each surface set
    /// drawn in its colour (RGBA bytes).
    /// </summary>
    public static RgbaImage Draw(int size, IEnumerable<(IEnumerable<BakeSurface> Surfaces, uint Rgba)> sets)
    {
        var px = new byte[size * size * 4];
        foreach (var (surfaces, rgba) in sets)
            foreach (var s in surfaces)
                for (var k = 0; k + 2 < s.Indices.Length; k += 3)
                {
                    Vector2 a = s.Uvs[s.Indices[k]], b = s.Uvs[s.Indices[k + 1]], c = s.Uvs[s.Indices[k + 2]];
                    var shift = new Vector2(MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                    a = (a - shift) * size;
                    b = (b - shift) * size;
                    c = (c - shift) * size;
                    Line(px, size, a, b, rgba);
                    Line(px, size, b, c, rgba);
                    Line(px, size, c, a, rgba);
                }
        return new RgbaImage { Width = size, Height = size, Pixels = px };
    }

    private static void Line(byte[] px, int size, Vector2 a, Vector2 b, uint rgba)
    {
        var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y)));
        if (steps > size * 2)
            return; // a broken triangle spanning the whole texture
        for (var i = 0; i <= steps; i++)
        {
            var p = steps == 0 ? a : Vector2.Lerp(a, b, i / (float)steps);
            int x = ((int)p.X % size + size) % size, y = ((int)p.Y % size + size) % size;
            var o = (y * size + x) * 4;
            px[o] = (byte)rgba;
            px[o + 1] = (byte)(rgba >> 8);
            px[o + 2] = (byte)(rgba >> 16);
            px[o + 3] = (byte)(rgba >> 24);
        }
    }
}
