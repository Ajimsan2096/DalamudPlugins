using System;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>
/// The brush in 3D on a flat layer (<see cref="SurfaceFootprint"/>): a dab paints every piece of the texture it covers
/// on the body, so a stroke over a seam of the texture (the two halves of the chest) is not cut.
/// </summary>
internal static class SurfacePaintTests
{
    private const int Size = 200;

    /// <summary>
    /// A chest of two halves facing +z, x −0.2…0 and 0…0.2, y −0.2…0.2, laid out on the texture like a torso: the
    /// left half at u 0.05…0.45 (pixels 10…90, its middle edge at 90), the right half mirrored at u 0.95…0.55 (pixels
    /// 190…110, its middle edge at 190), with a gap between them on the texture (pixels 90…110). 400 pixels of a 200²
    /// picture per body unit.
    /// </summary>
    private static BakeSurface[] Chest()
    {
        BakeSurface Half(float x0, float x1, float u0, float u1) => new()
        {
            Positions = new[] { new Vector3(x0, 0.2f, 0), new Vector3(x1, 0.2f, 0), new Vector3(x1, -0.2f, 0), new Vector3(x0, -0.2f, 0) },
            Normals = Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            Uvs = new[] { new Vector2(u0, 0.1f), new Vector2(u1, 0.1f), new Vector2(u1, 0.9f), new Vector2(u0, 0.9f) },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
        };
        return new[] { Half(-0.2f, 0f, 0.05f, 0.45f), Half(0f, 0.2f, 0.95f, 0.55f) };
    }

    private static SurfaceDab DabAt(float x, float y, float radius) =>
        SurfaceDab.At(new Vector3(x, y, 0), Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY, radius)!.Value;

    private static byte A(RgbaImage img, int x, int y) => img.Pixels[(y * img.Width + x) * 4 + 3];

    private static int Painted(RgbaImage img, int x0, int x1, int y) => Enumerable.Range(x0, x1 - x0).Count(x => A(img, x, y) > 0);

    public static void Run()
    {
        var skin = SurfaceFootprint.Build(Chest());
        Check(skin.Triangles == 4, $"painting in 3D: the skin's triangles are found ({skin.Triangles})");
        var ppu = skin.PixelsPerUnit(Vector3.Zero, Matrix3x2.Identity, Size, Size);
        Check(MathF.Abs(ppu - 400f) < 1f, $"painting in 3D: pixels per body unit from the nearest triangle ({ppu:F1}, 400)");

        // A dab on the middle line of the chest paints both halves up to their middle edges, and nothing between
        // them on the texture beyond the thin rim.
        var canvas = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var brush = new BrushSettings(BrushTip.Round, 1f, 1f);
        var s = new PaintStroke(canvas, brush, Vector4.One, false);
        s.OnSurface(skin, Matrix3x2.Identity, DabAt(0, 0, 0.05f));
        // Left half: x = 0 is u 0.45 (pixel 90); 0.05 body units = 20 pixels.
        int left = Painted(canvas, 50, 92, Size / 2), right = Painted(canvas, 168, 200, Size / 2);
        Check(A(canvas, 88, 100) > 0 && A(canvas, 191, 100) > 0,
              "painting in 3D: a dab on the middle of the chest paints both halves of the texture at the seam");
        Check(Math.Abs(left - right) <= 3 && left is >= 18 and <= 24,
              $"painting in 3D: the same width on each half ({left} and {right} pixels, 20 expected)");
        Check(Painted(canvas, 93, 108, Size / 2) == 0, "painting in 3D: nothing between the halves on the texture (only a thin rim at each edge)");

        // A stroke across the seam: a line on each half, meeting at the edge, without a line drawn through the gap.
        var c2 = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var s2 = new PaintStroke(c2, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false);
        for (var i = 0; i <= 40; i++)
        {
            var t = i / 40f;
            s2.OnSurface(skin, Matrix3x2.Identity, DabAt(-0.15f + 0.3f * t, 0.15f - 0.3f * t, 0.01f));
        }
        var gap = 0;
        for (var y = 0; y < Size; y++)
            gap += Painted(c2, 93, 108, y);
        Check(gap == 0, $"painting in 3D: a stroke over the seam draws no line across the texture ({gap} pixels between the halves)");
        // The diagonal reaches x = 0 at y = 0: v 0.5, row 100, on both halves' middle edges.
        Check(Painted(c2, 85, 92, 100) > 0 && Painted(c2, 189, 194, 100) > 0,
              "painting in 3D: the stroke reaches the seam on both halves, so it is not cut there");

        // The eraser on a mask, the same way.
        var mask = LayerMask.For(Size, Size);
        var ms = new MaskStroke(mask, true, new BrushSettings(BrushTip.Round, 1f, 1f));
        ms.OnSurface(skin, Matrix3x2.Identity, DabAt(0, 0, 0.05f));
        int Idx(int x, int y) => y * mask.Height / Size * mask.Width + x * mask.Width / Size;
        Check(mask.Alpha[Idx(88, 100)] < 128 && mask.Alpha[Idx(191, 100)] < 128 && mask.Alpha[Idx(100, 100)] == 255,
              "painting in 3D: the eraser also works on both halves at the seam, and not between them");

        // Skin facing away (the back of a thin part, just behind) is not painted by a dab on the front.
        var back = new BakeSurface
        {
            Positions = new[] { new Vector3(-0.2f, 0.2f, -0.01f), new Vector3(0.2f, 0.2f, -0.01f), new Vector3(0.2f, -0.2f, -0.01f), new Vector3(-0.2f, -0.2f, -0.01f) },
            Normals = Enumerable.Repeat(-Vector3.UnitZ, 4).ToArray(),
            Uvs = new[] { new Vector2(0f, 0.92f), new Vector2(1f, 0.92f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
        };
        var both = SurfaceFootprint.Build(Chest().Append(back));
        var c3 = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        new PaintStroke(c3, brush, Vector4.One, false).OnSurface(both, Matrix3x2.Identity, DabAt(-0.1f, 0, 0.05f));
        Check(A(c3, 50, 100) > 0 && Painted(c3, 0, Size, 196) == 0, "painting in 3D: the skin facing away (behind) is left alone");

        // A layer placed elsewhere on the texture: its own picture, through the texture → picture map.
        var half = Matrix3x2.CreateScale(2f) * Matrix3x2.CreateTranslation(-0.5f, -0.5f); // picture = the texture's middle half, enlarged
        var c4 = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        new PaintStroke(c4, brush, Vector4.One, false).OnSurface(skin, half, DabAt(-0.1f, 0, 0.02f));
        // x −0.1 → u 0.25 → picture 0 (its left edge); v 0.5 → picture 0.5.
        Check(A(c4, 3, 100) > 0 && A(c4, 60, 100) == 0, "painting in 3D: a layer's own picture is painted through its place on the texture");

        // A picture tip painting its left half: on the left of the dab, and on the right in the mirror image.
        var tip = new BrushStamp { Width = 8, Height = 8, Alpha = new byte[64] };
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 4; x++)
                tip.Alpha[y * 8 + x] = 255;
        var stamped = new BrushSettings(BrushTip.Image, 1f, 1f, Stamp: tip);
        var c5 = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var s5 = new PaintStroke(c5, stamped, Vector4.One, false);
        var dab = DabAt(-0.1f, 0, 0.03f);
        s5.OnSurface(skin, Matrix3x2.Identity, dab);
        s5.OnSurface(skin, Matrix3x2.Identity, dab.Reflected(new Vector3(0.1f, 0, 0)), 1);
        // Left half: body x −0.1 is pixel 50, body left is texture left. Right half: body x 0.1 is pixel 150, and the
        // mirror image paints body x > 0.1, which is texture left there (that half is mirrored).
        int leftOfCentre = Painted(c5, 30, 49, 100), rightOfCentre = Painted(c5, 52, 70, 100);
        int mirrorOuter = Painted(c5, 130, 149, 100), mirrorInner = Painted(c5, 152, 170, 100);
        Check(leftOfCentre > 10 && rightOfCentre == 0, $"painting in 3D: a picture tip keeps its shape on the skin ({leftOfCentre} left, {rightOfCentre} right)");
        Check(mirrorOuter > 10 && mirrorInner == 0, $"painting in 3D: and is mirrored on the other side ({mirrorOuter} outer, {mirrorInner} inner)");

        // Tapered ends on the body: thinner at the ends than in the middle.
        var c6 = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var s6 = new PaintStroke(c6, new BrushSettings(BrushTip.Round, 1f, 1f, Taper: 0.5f), Vector4.One, false);
        for (var i = 0; i <= 30; i++)
            s6.OnSurface(skin, Matrix3x2.Identity, DabAt(-0.18f + 0.15f * i / 30f, 0, 0.02f));
        var finished = s6.Finish();
        int Column(int x) => Enumerable.Range(0, Size).Count(y => A(c6, x, y) > 0);
        // x −0.18 → pixel 14, x −0.03 → pixel 74; the middle at pixel 44.
        int end = Column(18), middle = Column(44);
        Check(finished && middle > end + 4, $"painting in 3D: tapered ends narrow on the body ({end} px at the end, {middle} px in the middle)");

        // A brush thinner than a pixel still leaves a (fainter) line.
        var c7 = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var s7 = new PaintStroke(c7, brush, Vector4.One, false);
        s7.OnSurface(skin, Matrix3x2.Identity, DabAt(-0.15f, 0, 0.0001f));
        s7.OnSurface(skin, Matrix3x2.Identity, DabAt(-0.05f, 0, 0.0001f));
        var line = Painted(c7, 25, 75, 100);
        Check(line >= 40 && Enumerable.Range(25, 50).All(x => A(c7, x, 100) < 255),
              $"painting in 3D: a hairline brush leaves a fainter line one pixel wide ({line} pixels)");

        RunTransform(skin);
    }

    /// <summary>A disc of paint of <paramref name="radius"/> (body units) on the chest at (x, y).</summary>
    private static void Disc(RgbaImage canvas, SurfaceFootprint skin, float x, float y, float radius, bool opaque = false)
    {
        var s = new PaintStroke(canvas, new BrushSettings(BrushTip.Round, 1f, 1f), opaque ? Vector4.One : new Vector4(1, 0, 0, 1), false, opaque);
        s.OnSurface(skin, Matrix3x2.Identity, DabAt(x, y, radius));
    }

    /// <summary>Moving, turning, resizing and flipping what is painted (<see cref="PaintedTransform"/>), on the body.</summary>
    private static void RunTransform(SurfaceFootprint skin)
    {
        var none = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        Check(PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (none, false) }, Vector3.UnitY, out var p0) == null && p0 == PaintedTransform.Problem.Empty,
              "transform painted: nothing painted, nothing to move");

        // A dot on the left half moved 6 cm right: across the middle of the chest onto the other half of the texture.
        var colour = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        Disc(colour, skin, -0.03f, 0.05f, 0.01f);
        var relief = PaintCanvas.Blank(LayerKind.Normal, Size, Size);
        Disc(relief, skin, -0.03f, 0.05f, 0.01f, opaque: true);
        var t = PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (colour, false), (relief, true) }, Vector3.UnitY, out var p1);
        Check(t != null && p1 == PaintedTransform.Problem.None && MathF.Abs(t.Frame.Point.X + 0.03f) < 0.002f && MathF.Abs(t.Frame.Point.Y - 0.05f) < 0.002f,
              $"transform painted: its middle is found on the body ({t?.Frame.Point})");
        t!.Offset = new Vector2(0.06f, 0);
        var moved = t.Apply();
        // Before: body x −0.03 → pixel 78 (left half), y 0.05 → v 0.4 → row 80. After: body x 0.03 → right half,
        // u 0.95 − 0.03 × 2 = 0.89 → pixel 178.
        Check(A(moved[0], 78, 80) == 0 && A(moved[0], 178, 80) > 200, "transform painted: moved across the seam onto the other half of the texture");
        Check(A(colour, 78, 80) > 200, "transform painted: the pictures at the start stay as they were (undo keeps them)");
        var rl = moved[1].Pixels;
        int R(int x, int y) => rl[(y * Size + x) * 4];
        Check(R(78, 80) == PaintCanvas.FlatHeight && R(178, 80) > 200 && rl[(78 * Size + 80) * 4 + 3] == 255,
              "transform painted: the relief moves with it and is flat (not transparent) where it was");

        // A bar 6 cm wide and 1 cm tall turned 90°: now tall.
        var bar = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var bs = new PaintStroke(bar, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(1, 0, 0, 1), false);
        for (var i = 0; i <= 20; i++)
            bs.OnSurface(skin, Matrix3x2.Identity, DabAt(-0.13f + 0.06f * i / 20f, 0, 0.005f));
        var tb = PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (bar, false) }, Vector3.UnitY, out _)!;
        int Wide(RgbaImage img) => Enumerable.Range(0, Size).Count(x => A(img, x, 100) > 0);
        int Tall(RgbaImage img) => Enumerable.Range(0, Size).Count(y => A(img, 50, y) > 0);
        tb.Angle = MathF.PI / 2;
        var turned = tb.Apply()[0];
        Check(Wide(bar) > 20 && Tall(bar) < 8 && Tall(turned) > 20 && Wide(turned) < 8,
              $"transform painted: turned 90° (wide {Wide(bar)}→{Wide(turned)} px, tall {Tall(bar)}→{Tall(turned)} px)");
        tb.Angle = 0;
        tb.Scale = 0.5f;
        var smaller = tb.Apply()[0];
        Check(Math.Abs(Wide(smaller) - Wide(bar) / 2) <= 3, $"transform painted: half the size ({Wide(bar)} → {Wide(smaller)} px)");

        // Flipped: a dot left of the middle goes to the right of it.
        var two = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        Disc(two, skin, -0.14f, 0, 0.01f);
        Disc(two, skin, -0.10f, 0, 0.004f);
        var tf = PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (two, false) }, Vector3.UnitY, out _)!;
        tf.Flip = true;
        var flipped = tf.Apply()[0];
        // The middle is near x −0.134 (mostly the big dot): the small dot at −0.10 (pixel 50) goes to about −0.169
        // (pixel 22), on the other side of the big one.
        Check(A(two, 50, 100) > 0 && A(two, 22, 100) == 0 && A(flipped, 22, 100) > 0 && A(flipped, 50, 100) == 0,
              "transform painted: flipped left to right around its middle");

        // Paint on both sides of a thin part (front and back) can't be laid on one plane.
        var back = new BakeSurface
        {
            Positions = new[] { new Vector3(-0.2f, 0.2f, -0.01f), new Vector3(0.2f, 0.2f, -0.01f), new Vector3(0.2f, -0.2f, -0.01f), new Vector3(-0.2f, -0.2f, -0.01f) },
            Normals = Enumerable.Repeat(-Vector3.UnitZ, 4).ToArray(),
            Uvs = new[] { new Vector2(0f, 0.92f), new Vector2(1f, 0.92f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
        };
        var both = SurfaceFootprint.Build(Chest().Append(back));
        var round = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        Disc(round, both, -0.1f, 0, 0.02f);
        for (var x = 20; x < 180; x++)
            for (var y = 186; y < 198; y++)
                round.Pixels[(y * Size + x) * 4 + 3] = 255;
        Check(PaintedTransform.Start(both, Matrix3x2.Identity, new[] { (round, false) }, Vector3.UnitY, out var p2) == null && p2 == PaintedTransform.Problem.Spread,
              "transform painted: paint all round a part is refused, with why");
    }
}
