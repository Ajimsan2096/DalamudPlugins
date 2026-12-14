using System.Collections.Generic;
using System.Numerics;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Colour, fades, a colour made transparent and aged ink.</summary>
public static class AdjustTests
{
    public static void Run()
    {
        var plain = new Adjust(new Layer());
        Check(plain.None, "adjust: a new layer has none");
        var red = new Vector3(1, 0, 0);
        Check(Vector3.Distance(plain.Colour(red), red) < 1e-4f, "adjust: none keeps the colour");

        var turned = new Adjust(new Layer { Hue = 120 }).Colour(red);
        Check(turned.Y > turned.X && turned.Y > turned.Z, $"hue: red turned 120° is green-ish ({turned})");
        var grey = new Adjust(new Layer { Saturation = -1 }).Colour(new Vector3(0.8f, 0.2f, 0.2f));
        Check(Near(grey.X, grey.Y, 0.01f) && Near(grey.Y, grey.Z, 0.01f), "saturation: −1 is grey");
        Check(new Adjust(new Layer { Brightness = 1 }).Colour(new Vector3(0.2f)).X > 0.5f, "brightness: lighter");
        var flat = new Adjust(new Layer { Contrast = -1 }).Colour(new Vector3(0.1f));
        Check(Near(flat.X, 0.5f, 0.01f), "contrast: −1 is flat grey");
        Check(new Adjust(new Layer { Hue = 50, Kind = LayerKind.Normal }).Colour(red) == red, "colour adjustments don't touch normal maps");

        var edge = new Adjust(new Layer { EdgeFade = 0.2f });
        var px = new Vector4(0, 0, 0, 1);
        Check(Near(edge.Alpha(new Vector2(0.5f), px), 1f) && edge.Alpha(new Vector2(0.01f, 0.5f), px) < 0.05f
              && edge.Alpha(new Vector2(0.1f, 0.5f), px) is > 0.2f and < 0.8f, "soft edges: fade towards the border");

        var down = new Adjust(new Layer { FadeAmount = 1, FadeAngle = 0 });
        Check(down.Alpha(new Vector2(0.5f, 0.02f), px) > 0.95f && down.Alpha(new Vector2(0.5f, 0.98f), px) < 0.05f, "fade: 0° fades towards the bottom");
        var left = new Adjust(new Layer { FadeAmount = 1, FadeAngle = 90 });
        Check(left.Alpha(new Vector2(0.98f, 0.5f), px) > 0.95f && left.Alpha(new Vector2(0.02f, 0.5f), px) < 0.05f, "fade: 90° fades towards the left");

        var key = new Adjust(new Layer { RemoveColor = true, KeyColor = Vector3.One, KeyTolerance = 0.15f });
        Check(key.Alpha(new Vector2(0.5f), new Vector4(1, 1, 1, 1)) < 0.01f && key.Alpha(new Vector2(0.5f), new Vector4(0.97f, 0.97f, 0.96f, 1)) < 0.01f,
              "remove colour: white and near-white go");
        Check(Near(key.Alpha(new Vector2(0.5f), new Vector4(0.1f, 0.1f, 0.1f, 1)), 1f), "remove colour: the ink stays");

        // Aged ink: a hard edge becomes soft, and the colour greyer.
        var pic = Builders.Solid(64, 64, 0, 0, 0);
        for (var y = 0; y < 64; y++)
            for (var x = 32; x < 64; x++)
                pic.Pixels[(y * 64 + x) * 4 + 3] = 0;
        var aged = new Adjust(new Layer { Age = 1 });
        var atEdge = aged.Sample(pic, new Vector2(0.5f, 0.5f)).W;
        Check(atEdge is > 0.2f and < 0.8f && Near(aged.Sample(pic, new Vector2(0.1f, 0.5f)).W, 1f), $"aged ink: the edge softens ({atEdge:0.00})");
        var old = aged.Colour(new Vector3(0.9f, 0.1f, 0.1f));
        Check(old.X - old.Y < 0.8f * 0.8f, "aged ink: colours fade");

        // Painting: a tattoo on a white background, with the white removed, leaves the skin around it.
        var skin = Builders.Solid(32, 32, 200, 150, 120);
        var sheet = Builders.Solid(16, 16, 255, 255, 255);
        for (var y = 6; y < 10; y++)
            for (var x = 6; x < 10; x++)
            {
                var o = (y * 16 + x) * 4;
                sheet.Pixels[o] = sheet.Pixels[o + 1] = sheet.Pixels[o + 2] = 10;
            }
        var layer = new Layer { Image = sheet, Center = new Vector2(0.5f), Size = Vector2.One, RemoveColor = true };
        var result = Baker.Bake(skin, LayerKind.Color, new List<BakeSurface> { Builders.Quad() }, new[] { layer });
        int Px(int x, int y) => result.Pixels[(y * 32 + x) * 4];
        Check(Px(2, 2) == 200 && Px(16, 16) < 40, $"paint: the white background is gone, the ink stays ({Px(2, 2)}, {Px(16, 16)})");
    }
}
