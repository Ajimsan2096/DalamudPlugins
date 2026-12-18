using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Sharp textures: small skin textures are painted enlarged, so layers keep their detail.</summary>
public static class QualityTests
{
    public static void Run()
    {
        Check(WorkSize.For(1024, 2048, true) == (2048, 4096) && WorkSize.For(512, 1024, true) == (2048, 4096) && WorkSize.For(256, 512, true) == (2048, 4096),
              "sharp: a face's textures are painted at 2048×4096");
        Check(WorkSize.For(4096, 4096, true) == (4096, 4096) && WorkSize.For(8192, 8192, true) == (8192, 8192) && WorkSize.For(2048, 2048, true) == (4096, 4096),
              "sharp: never smaller, body textures up to 4096");
        Check(WorkSize.For(512, 1024, false) == (512, 1024), "sharp: off keeps the size");

        var small = Builders.Solid(8, 8, 10, 20, 30, 200);
        var big = WorkSize.Resize(small, 32, 32);
        Check(Builders.Px(big, 17, 5)[0] == 10 && Builders.Px(big, 17, 5)[3] == 200, "sharp: an even texture stays the same enlarged");
        Check(ReferenceEquals(WorkSize.Base(small, true), WorkSize.Base(small, true)), "sharp: a texture is enlarged once");

        // A one-texel line in a 64×64 picture over a 16×16 texture: lost at 16, kept enlarged.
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
        var sharp = job.Bake(new BakeOptions { Sharp = true }, CancellationToken.None);
        Check(plain.Width == 16 && sharp.Width == 4096 && sharp.Height == 4096, $"sharp: painted at {sharp.Width}×{sharp.Height}");
        var peak = 0;
        for (var x = 0; x < sharp.Width; x++)
            peak = Math.Max(peak, Builders.Px(sharp, x, 2048)[0]);
        var plainPeak = 0;
        for (var x = 0; x < 16; x++)
            plainPeak = Math.Max(plainPeak, Builders.Px(plain, x, 8)[0]);
        Check(peak >= 250 && plainPeak < peak, $"sharp: a thin line keeps its strength ({plainPeak} → {peak})");
    }
}
