using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class SeamTests
{
    public static void Run()
    {
        foreach (var (columns, gap, name) in new[] { (8, 0f, "same vertices"), (5, 0f, "other vertices"), (5, 0.002f, "a small gap") })
        {
            var arm = Piece(8, 0, 0.1f, 0.25f);
            var hand = Piece(columns, -0.1f - gap, -gap, -0.25f);
            var scene = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)new[] { arm }, 0), (new[] { hand }, 1) });
            var maps = new RgbaImage?[] { null, null };
            var cam = new OrbitCamera { Target = Vector3.Zero, Distance = 0.3f, Fov = MathF.PI / 3 };
            var before = SoftRenderer.Render(scene, maps, maps, true, cam, 200, 200);
            var seams = scene.Seams(maps, true);
            var after = SoftRenderer.Render(scene, maps, maps, true, cam, 200, 200, seams: seams);
            Check(Jump(before) > (gap > 0 ? 5 : 15) && Jump(after) <= (gap > 0 ? 2 : 4), $"seams: no line ({name}): {Jump(before)} -> {Jump(after)}");
            Check(Light(before, 100, 30) == Light(after, 100, 30) && Light(before, 100, 170) == Light(after, 100, 170), $"seams: far skin as before ({name})");
            Check(Enumerable.Range(0, 200 * 200).All(o => before.NormalAt(o) == after.NormalAt(o)), $"seams: the picked normals don't change ({name})");
            Check(ReferenceEquals(seams, scene.Seams(maps, true)), "seams: worked out once");
        }

        {
            var scene = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)new[] { Piece(8, 0, 0.1f, 0) }, 0), (new[] { Piece(8, -0.1f, 0, 0) }, 1) });
            var colors = new RgbaImage?[] { null, null };
            var maps = new RgbaImage?[] { Builders.Solid(8, 8, 128, 160, 255), Builders.Solid(8, 8, 128, 96, 255) };
            var cam = new OrbitCamera { Target = Vector3.Zero, Distance = 0.3f, Fov = MathF.PI / 3 };
            var before = SoftRenderer.Render(scene, colors, maps, true, cam, 200, 200);
            var after = SoftRenderer.Render(scene, colors, maps, true, cam, 200, 200, seams: scene.Seams(maps, true));
            Check(Jump(before) > 15 && Jump(after) <= 4, $"seams: normal maps that disagree: {Jump(before)} -> {Jump(after)}");
        }

        var back = Piece(8, -0.1f, 0, 0);
        var turned = new BakeSurface { Positions = back.Positions, Normals = Array.ConvertAll(back.Normals, n => -n), Uvs = back.Uvs, Indices = back.Indices };
        var apart = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)new[] { Piece(8, 0, 0.1f, 0), turned }, 0) });
        Check(apart.Seams(new RgbaImage?[] { null }, true).All(s => s == null), "seams: skin facing the other way is not joined");
    }

    private static int Jump(RenderFrame f) =>
        Enumerable.Range(60, 80).Where(y => Light(f, 100, y) > 0 && Light(f, 100, y + 1) > 0).Select(y => Math.Abs(Light(f, 100, y) - Light(f, 100, y + 1)))
                  .Append(Math.Abs(Light(f, 100, 95) - Light(f, 100, 105)) / 4).Max();

    private static int Light(RenderFrame f, int x, int y) => f.Rgba[(y * f.Width + x) * 4];

    private static BakeSurface Piece(int columns, float y0, float y1, float lean)
    {
        const int rows = 10;
        var p = new List<Vector3>();
        var uv = new List<Vector2>();
        var idx = new List<int>();
        for (var r = 0; r <= rows; r++)
            for (var c = 0; c <= columns; c++)
            {
                uv.Add(new Vector2(c / (float)columns, 1 - r / (float)rows));
                p.Add(new Vector3(-0.1f + 0.2f * c / columns, y0 + (y1 - y0) * r / rows, 0));
                if (r == rows || c == columns)
                    continue;
                int a = r * (columns + 1) + c, b = a + columns + 1;
                idx.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
            }
        var n = Vector3.Normalize(new Vector3(0, lean, 1));
        return new BakeSurface { Positions = p.ToArray(), Normals = p.Select(_ => n).ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray() };
    }
}
