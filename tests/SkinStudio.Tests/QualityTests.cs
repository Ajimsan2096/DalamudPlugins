using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class QualityTests
{
    public static void Run()
    {
        Check(WorkSize.For(1024, 2048, TextureSize.Sharp) == (2048, 4096) && WorkSize.For(512, 1024, TextureSize.Sharp) == (2048, 4096) && WorkSize.For(256, 512, TextureSize.Sharp) == (2048, 4096),
              "sharp: a face's textures are painted at 2048×4096");
        Check(WorkSize.For(4096, 4096, TextureSize.Sharp) == (4096, 4096) && WorkSize.For(8192, 8192, TextureSize.Sharp) == (8192, 8192) && WorkSize.For(2048, 2048, TextureSize.Sharp) == (4096, 4096),
              "sharp: never smaller, body textures up to 4096");
        Check(WorkSize.For(512, 1024, TextureSize.Original) == (512, 1024), "sharp: off keeps the size");

        var small = Builders.Solid(8, 8, 10, 20, 30, 200);
        var big = WorkSize.Resize(small, 32, 32);
        Check(Builders.Px(big, 17, 5)[0] == 10 && Builders.Px(big, 17, 5)[3] == 200, "sharp: an even texture stays the same enlarged");
        Check(ReferenceEquals(WorkSize.Base(small, TextureSize.Sharp), WorkSize.Base(small, TextureSize.Sharp)), "sharp: a texture is enlarged once");

        var pic = Builders.Solid(64, 64, 0, 0, 0, 0);
        for (var y = 0; y < 64; y++)
        {
            var o = (y * 64 + 31) * 4;
            pic.Pixels[o] = 255;
            pic.Pixels[o + 3] = 255;
        }
        var layer = new Layer { Image = pic, Mode = PlacementMode.Uv, Center = new Vector2(0.5f), Size = Vector2.One };
        var tex = Builders.Solid(16, 16, 0, 0, 0);
        var job = new TextureJob
        {
            Texture = new Body.SkinTexture { GamePath = "a.tex", Source = "a.tex", Role = Formats.TextureRole.Diffuse, Image = tex },
            Kind = LayerKind.Color, Surfaces = new List<BakeSurface> { Builders.Quad() }, Layers = new List<Layer> { layer },
        };
        var plain = job.Bake(new BakeOptions(), CancellationToken.None);
        var sharp = job.Bake(new BakeOptions { Size = TextureSize.Sharp }, CancellationToken.None);
        Check(plain.Width == 16 && sharp.Width == 4096 && sharp.Height == 4096, $"sharp: painted at {sharp.Width}×{sharp.Height}");
        var peak = 0;
        for (var x = 0; x < sharp.Width; x++)
            peak = Math.Max(peak, Builders.Px(sharp, x, 2048)[0]);
        var plainPeak = 0;
        for (var x = 0; x < 16; x++)
            plainPeak = Math.Max(plainPeak, Builders.Px(plain, x, 8)[0]);
        Check(peak >= 250 && plainPeak < peak, $"sharp: a thin line keeps its strength ({plainPeak} → {peak})");
        RunSmoothEdges();
    }

    /// <summary>Small letters: the picture has much more detail than its place on the skin.</summary>
    private static void RunSmoothEdges()
    {
        const int side = 1024, skin = 128;
        var pic = Builders.Solid(side, side, 0, 0, 0, 0);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side / 2 + (y - side / 2) / 4; x++)
                (pic.Pixels[(y * side + x) * 4], pic.Pixels[(y * side + x) * 4 + 3]) = (255, 255);
        foreach (var (name, layer) in new[]
                 {
                     ("flat", new Layer { Image = pic, Mode = PlacementMode.Uv, Center = new Vector2(0.5f), Size = Vector2.One }),
                     ("mirrored and turned", new Layer { Image = pic, Mode = PlacementMode.Uv, Center = new Vector2(0.5f), Size = Vector2.One, Mirror = true, Rotation = MathF.PI }),
                     ("bent", new Layer { Image = pic, Mode = PlacementMode.Uv, Center = new Vector2(0.5f), Size = Vector2.One, Bend = 0.05f }),
                     ("on the body", new Layer { Image = pic, Mode = PlacementMode.Projected, Origin = new Vector3(0.5f, -0.5f, 0), Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = Vector2.One, Depth = 0.5f }),
                 })
        {
            // How much of each row is painted has to go little by little from one to the next, as the edge does.
            var made = Baker.Bake(Builders.Solid(skin, skin, 0, 0, 0), LayerKind.Color, new List<BakeSurface> { Builders.Quad() }, new[] { layer }, new BakeOptions());
            float Painted(int y)
            {
                var sum = 0f;
                for (var x = 0; x < skin; x++)
                    sum += Builders.Px(made, x, y)[0] / 255f;
                return sum;
            }
            var worst = 0f;
            for (var y = 24; y < skin - 24; y++)
                worst = Math.Max(worst, Math.Abs(Math.Abs(Painted(y + 1) - Painted(y)) - 0.25f));
            // Bent, the slope itself changes a little.
            Check(worst < (layer.Bend != 0 ? 0.18f : 0.12f), $"smooth: a slanted edge painted 8 times smaller has no steps, {name} ({worst:0.000})");
        }
    }
}
