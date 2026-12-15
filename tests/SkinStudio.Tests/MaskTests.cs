using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Numerics;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>The eraser and the brush: masks, strokes, saving them and painting through them.</summary>
public static class MaskTests
{
    public static void Run()
    {
        var m = LayerMask.For(100, 50);
        Check(m.Width == 100 && m.Height == 50 && m.IsFull && Near(m.Sample(new Vector2(0.5f)), 1f), "mask: starts showing everything");
        var (bw, bh) = LayerMask.SizeFor(8192, 4096);
        Check(bw == LayerMask.MaxSide && bh == LayerMask.MaxSide / 2, "mask: big pictures get a mask of at most 2048");

        // Erase a hard dot in the middle.
        var erase = new MaskStroke(m, true, 1f, 0.99f);
        Check(erase.To(new Vector2(0.5f, 0.5f), new Vector2(0.1f, 0.2f)), "stroke: changes the mask");
        Check(m.Sample(new Vector2(0.5f, 0.5f)) < 0.01f && Near(m.Sample(new Vector2(0.9f, 0.5f)), 1f) && !m.IsFull,
              "stroke: erases under the brush only");
        // A line from left to right at a quarter height.
        erase = new MaskStroke(m, true, 1f, 0.99f);
        erase.To(new Vector2(0.1f, 0.25f), new Vector2(0.03f, 0.06f));
        erase.To(new Vector2(0.9f, 0.25f), new Vector2(0.03f, 0.06f));
        Check(m.Sample(new Vector2(0.3f, 0.25f)) < 0.01f && m.Sample(new Vector2(0.7f, 0.25f)) < 0.01f, "stroke: dabs fill the path between points");

        // Half strength: going over the same spot in one stroke doesn't build up; a second stroke does.
        var soft = LayerMask.For(64, 64);
        var half = new MaskStroke(soft, true, 0.5f, 0.99f);
        half.To(new Vector2(0.5f), new Vector2(0.2f));
        half.To(new Vector2(0.51f), new Vector2(0.2f));
        half.To(new Vector2(0.5f), new Vector2(0.2f));
        Check(Near(soft.Sample(new Vector2(0.5f)), 0.5f, 0.02f), $"stroke: no build-up within a stroke ({soft.Sample(new Vector2(0.5f)):0.00})");
        new MaskStroke(soft, true, 0.5f, 0.99f).To(new Vector2(0.5f), new Vector2(0.2f));
        Check(Near(soft.Sample(new Vector2(0.5f)), 0.25f, 0.02f), "stroke: a second stroke erases more");

        // Soft edge: full in the centre, partial towards the edge.
        var feather = LayerMask.For(200, 200);
        new MaskStroke(feather, true, 1f, 0f).To(new Vector2(0.5f), new Vector2(0.2f));
        var mid = feather.Sample(new Vector2(0.6f, 0.5f));
        Check(feather.Sample(new Vector2(0.5f)) < 0.05f && mid > 0.1f && mid < 0.9f && Near(feather.Sample(new Vector2(0.72f, 0.5f)), 1f),
              $"stroke: soft brush fades out ({mid:0.00})");

        // The brush brings it back.
        new MaskStroke(m, false, 1f, 0.99f).To(new Vector2(0.5f, 0.5f), new Vector2(0.12f, 0.24f));
        Check(Near(m.Sample(new Vector2(0.5f, 0.5f)), 1f), "brush: brings back what was erased");

        // Saved and read back.
        var back = LayerMask.FromBytes(m.ToBytes());
        Check(back.Width == m.Width && back.Height == m.Height && back.Alpha.AsSpan().SequenceEqual(m.Alpha), "mask: saved and read back the same");
        var bad = false;
        try { LayerMask.FromBytes(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }); }
        catch (System.IO.InvalidDataException) { bad = true; }
        Check(bad, "mask: other files are refused");

        // Painting: an erased half of a picture leaves the skin as it was there.
        var skin = Builders.Solid(64, 64, 200, 150, 120);
        var layer = new Layer { Image = Builders.Solid(8, 8, 0, 0, 255), Center = new Vector2(0.5f), Size = Vector2.One };
        layer.Mask = LayerMask.For(8, 8);
        new MaskStroke(layer.Mask, true, 1f, 0.99f).To(new Vector2(0.25f, 0.5f), new Vector2(0.3f, 1f));
        var surfaces = new List<BakeSurface> { Builders.Quad() };
        var result = Baker.Bake(skin, LayerKind.Color, surfaces, new[] { layer });
        Check(Px(result, 8, 32) == (200, 150, 120) && Px(result, 56, 32) == (0, 0, 255), "paint: the erased part shows the skin, the rest the picture");

        // Normal maps follow the mask too.
        var flatN = Builders.Solid(64, 64, 128, 128, 255);
        var bump = new Layer { Kind = LayerKind.Normal, Image = Builders.Solid(8, 8, 255, 128, 128), Center = new Vector2(0.5f), Size = Vector2.One, Mask = layer.Mask };
        var nres = Baker.Bake(flatN, LayerKind.Normal, surfaces, new[] { bump });
        Check(Math.Abs(nres.Pixels[(32 * 64 + 8) * 4] - 128) <= 1 && nres.Pixels[(32 * 64 + 56) * 4] > 160, "paint: normal maps follow the mask");
    }

    private static (int, int, int) Px(RgbaImage img, int x, int y)
    {
        var o = (y * img.Width + x) * 4;
        return (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2]);
    }
}
