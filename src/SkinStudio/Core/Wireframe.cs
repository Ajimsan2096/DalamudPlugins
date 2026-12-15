using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Draws meshes in texture space into a transparent picture (the UV layout): each triangle filled with a faint tint of
/// its colour, so the parts of the texture that are on the body stand out, and its edges on top.
/// </summary>
public static class Wireframe
{
    /// <summary>
    /// A <paramref name="size"/>×<paramref name="size"/> RGBA picture with every triangle edge of each surface set
    /// drawn in its colour (RGBA bytes).
    /// </summary>
    public static RgbaImage Draw(int size, IEnumerable<(IEnumerable<BakeSurface> Surfaces, uint Rgba)> sets, byte fillAlpha = 48)
    {
        var px = new byte[size * size * 4];
        var list = sets.Select(x => (Surfaces: x.Surfaces.ToList(), x.Rgba)).ToList();
        if (fillAlpha > 0)
            foreach (var (surfaces, rgba) in list)
                foreach (var s in surfaces)
                    for (var k = 0; k + 2 < s.Indices.Length; k += 3)
                    {
                        Vector2 a = s.Uvs[s.Indices[k]], b = s.Uvs[s.Indices[k + 1]], c = s.Uvs[s.Indices[k + 2]];
                        var shift = new Vector2(MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                        Fill(px, size, (a - shift) * size, (b - shift) * size, (c - shift) * size, rgba & 0x00FFFFFF | (uint)fillAlpha << 24);
                    }
        foreach (var (surfaces, rgba) in list)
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

    private static void Fill(byte[] px, int size, Vector2 a, Vector2 b, Vector2 c, uint rgba)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f || MathF.Abs(area) > size * size * 2f)
            return;
        var sign = area > 0 ? 1f : -1f;
        int x0 = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X)));
        int y0 = (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), y1 = (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                if (Edge(b, c, p) * sign < 0 || Edge(c, a, p) * sign < 0 || Edge(a, b, p) * sign < 0)
                    continue;
                var o = (((y % size + size) % size) * size + (x % size + size) % size) * 4;
                if (px[o + 3] != 0)
                    continue;
                px[o] = (byte)rgba;
                px[o + 1] = (byte)(rgba >> 8);
                px[o + 2] = (byte)(rgba >> 16);
                px[o + 3] = (byte)(rgba >> 24);
            }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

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
