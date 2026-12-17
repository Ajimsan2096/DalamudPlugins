using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>0.9.7: relief stickers on curves, stickers kept off the face, the paint brush and its tips.</summary>
public static class FeatureTests097
{
    /// <summary>A flat square like <see cref="Builders.Quad"/>, turned <paramref name="degrees"/> about the vertical axis.</summary>
    private static BakeSurface TurnedQuad(float degrees)
    {
        var q = Builders.Quad();
        var rot = Matrix4x4.CreateRotationY(degrees * MathF.PI / 180f);
        return new BakeSurface
        {
            Positions = q.Positions.Select(p => Vector3.Transform(p - new Vector3(0.5f, -0.5f, 0), rot)).ToArray(),
            Normals = q.Normals.Select(n => Vector3.TransformNormal(n, rot)).ToArray(),
            Uvs = q.Uvs,
            Indices = q.Indices,
        };
    }

    public static void RunFlatOnCurves()
    {
        // A sticker seen from the front, laid on skin turned 40° away: a flat pixel stays flat in the skin's frame.
        var l = new Layer { Mode = PlacementMode.Projected, Origin = Vector3.Zero, Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(2, 2), Depth = 1f, MaxAngle = 85 };
        var p = new Projection(l);
        var n = Vector3.Normalize(new Vector3(MathF.Sin(0.7f), 0, MathF.Cos(0.7f)));
        var t = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, n));
        var b = -Vector3.UnitY;
        var flat = p.ToSkinTangent(new Vector3(0, 0, 1), t, b, n);
        Check(Near(flat.X, 0) && Near(flat.Y, 0) && Near(flat.Z, 1), $"relief on a curve: a flat pixel stays flat ({flat})");
        var right = p.ToSkinTangent(new Vector3(1, 0, 0), t, b, n);
        Check(right.X > 0.99f && MathF.Abs(right.Z) < 1e-3f, $"relief on a curve: the picture's right lies along the skin ({right})");

        // Baked: an opaque flat-blue normal map projected on a turned quad leaves its normal map as it was.
        var baseN = Builders.Solid(32, 32, 140, 120, 250);
        var layer = new Layer
        {
            Kind = LayerKind.Normal, Mode = PlacementMode.Projected, Image = Builders.Solid(16, 16, 128, 128, 255),
            Origin = Vector3.Zero, Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(2, 2), Depth = 1f, MaxAngle = 85,
        };
        var outN = Baker.Bake(baseN, LayerKind.Normal, new[] { TurnedQuad(40) }, new[] { layer });
        var worst = 0;
        for (var i = 0; i < outN.Pixels.Length; i += 4)
            worst = Math.Max(worst, Math.Max(Math.Abs(outN.Pixels[i] - baseN.Pixels[i]), Math.Abs(outN.Pixels[i + 1] - baseN.Pixels[i + 1])));
        Check(worst <= 2, $"relief on a curve: a flat background leaves no rectangle (largest change {worst})");
    }

    private static SkinGroup Group(string key, BodySlot slot, Vector3 shift) => new()
    {
        Key = key,
        Diffuse = new SkinTexture { GamePath = key + ".tex", Source = key + ".tex", Role = Formats.TextureRole.Diffuse, Image = Builders.Solid(8, 8, 0, 0, 0) },
        Parts = new()
        {
            new SkinPart
            {
                Slot = slot, ModelGamePath = "", ModelSource = "",
                Surfaces = new() { new BakeSurface { Positions = Builders.Quad().Positions.Select(p => p + shift).ToArray(), Normals = Builders.Quad().Normals, Uvs = Builders.Quad().Uvs, Indices = Builders.Quad().Indices } },
            },
        },
    };

    public static void RunReach()
    {
        var body = Group("body", BodySlot.Body, Vector3.Zero);
        var face = Group("face", BodySlot.Face, new Vector3(0, 1.5f, 0));
        var groups = new[] { body, face };
        var img = Builders.Solid(4, 4, 255, 0, 0);
        Layer Sticker(Vector3 at, SkinReach reach) => new() { Image = img, Mode = PlacementMode.Projected, Origin = at, Direction = -Vector3.UnitZ, WorldSize = new Vector2(3, 3), Depth = 1, Reach = reach };
        string Painted(Layer l) => string.Join(",", TextureJob.Plan(groups, new[] { l }).Select(j => j.Texture.GamePath).OrderBy(s => s));

        Check(Painted(Sticker(new Vector3(0.5f, -0.5f, 0), SkinReach.Auto)) == "body.tex", "reach: a big sticker on the chest stays off the face");
        Check(Painted(Sticker(new Vector3(0.5f, 1f, 0), SkinReach.Auto)) == "face.tex", "reach: a sticker centred on the face paints the face only");
        Check(Painted(Sticker(new Vector3(0.5f, -0.5f, 0), SkinReach.Both)) == "body.tex,face.tex", "reach: both crosses the neck");
        Check(Painted(Sticker(new Vector3(0.5f, -0.5f, 0), SkinReach.Face)) == "face.tex", "reach: face only, by choice");
        Check(TextureJob.Plan(new[] { body }, new[] { Sticker(new Vector3(0.5f, 1f, 0), SkinReach.Face) }).Count == 1, "reach: without a face every sticker is on the body");
    }

    public static void RunPaint()
    {
        // Colour on a transparent canvas: the middle takes the colour, the corner stays empty.
        var canvas = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        Check(canvas.Width == 64 && canvas.Pixels.All(b => b == 0), "paint: a blank colour canvas is transparent");
        var s = new PaintStroke(canvas, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(1, 0, 0, 1), false);
        Check(s.To(new Vector2(0.5f, 0.5f), new Vector2(0.1f)), "paint: a dab changes the canvas");
        var mid = Builders.Px(canvas, 32, 32);
        Check(mid[0] == 255 && mid[1] == 0 && mid[3] == 255 && Builders.Px(canvas, 2, 2)[3] == 0, "paint: hard round paints the colour inside only");
        // Going over the same spot in one stroke doesn't build up; half strength stays half.
        var half = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        var h = new PaintStroke(half, new BrushSettings(BrushTip.Round, 1f, 0.5f), new Vector4(0, 0, 1, 1), false);
        for (var i = 0; i < 5; i++)
            h.To(new Vector2(0.5f, 0.5f), new Vector2(0.1f));
        Check(Math.Abs(Builders.Px(half, 32, 32)[3] - 128) <= 1, "paint: one stroke doesn't build up");
        // The airbrush builds up as it passes over the same spot.
        var air = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        var a = new PaintStroke(air, new BrushSettings(BrushTip.Airbrush, 0f, 1f, 0.1f), new Vector4(0, 1, 0, 1), false);
        a.To(new Vector2(0.5f, 0.5f), new Vector2(0.2f));
        var first = Builders.Px(air, 32, 32)[3];
        for (var i = 0; i < 10; i++)
            a.To(new Vector2(0.5f, 0.5f), new Vector2(0.2f));
        Check(first < 60 && Builders.Px(air, 32, 32)[3] > first * 3, $"paint: the airbrush builds up ({first} → {Builders.Px(air, 32, 32)[3]})");
        // The eraser takes it away again.
        var e = new PaintStroke(canvas, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, true);
        e.To(new Vector2(0.5f, 0.5f), new Vector2(0.05f));
        Check(Builders.Px(canvas, 32, 32)[3] == 0 && Builders.Px(canvas, 32, 32 + 5)[3] == 255, "paint: the eraser clears where it passes");

        // Spray: speckles, part of the circle; chalk: grainy, part of it; pencil: all of it.
        int Covered(BrushTip tip)
        {
            var c = PaintCanvas.Blank(LayerKind.Color, 128, 128);
            new PaintStroke(c, new BrushSettings(tip, 1f, 1f, 0.15f, 7), Vector4.One, false).To(new Vector2(0.5f), new Vector2(0.2f));
            var n = 0;
            for (var i = 3; i < c.Pixels.Length; i += 4)
                if (c.Pixels[i] > 0)
                    n++;
            return n;
        }
        int pencil = Covered(BrushTip.Pencil), spray = Covered(BrushTip.Spray), chalk = Covered(BrushTip.Chalk);
        var disc = MathF.PI * 25.6f * 25.6f;
        Check(MathF.Abs(pencil - disc) < disc * 0.05f, $"paint: the pencil fills its circle ({pencil} of {disc:0})");
        Check(spray > 0 && spray < pencil * 0.5f, $"paint: spray scatters speckles ({spray})");
        Check(chalk > pencil * 0.2f && chalk < pencil * 0.95f, $"paint: chalk is broken ({chalk})");

        // Relief: an opaque grey height map; raising makes it lighter, the eraser flattens it back, the alpha stays.
        var relief = PaintCanvas.Blank(LayerKind.Normal, 64, 64);
        Check(Builders.Px(relief, 5, 5) is [128, 128, 128, 255], "paint: a relief canvas is flat grey");
        new PaintStroke(relief, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false, true).To(new Vector2(0.5f), new Vector2(0.1f));
        Check(Builders.Px(relief, 32, 32) is [255, 255, 255, 255], "paint: raising paints the height up");
        new PaintStroke(relief, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, true, true).To(new Vector2(0.5f), new Vector2(0.1f));
        Check(Builders.Px(relief, 32, 32) is [128, 128, 128, 255], "paint: erasing a relief flattens it");
        // A flat relief canvas over the whole texture leaves the skin's normal map alone.
        var baseN = Builders.Solid(32, 32, 140, 120, 250);
        var paintedRelief = new Layer { Kind = LayerKind.Normal, Painted = true, FromHeight = true, Image = PaintCanvas.Blank(LayerKind.Normal, 32, 32), Center = new Vector2(0.5f), Size = Vector2.One };
        var unchanged = Baker.Bake(baseN, LayerKind.Normal, new[] { Builders.Quad() }, new[] { paintedRelief });
        Check(unchanged.Pixels.Zip(baseN.Pixels).All(p => Math.Abs(p.First - p.Second) <= 1), "paint: an untouched relief layer changes nothing");

        // Mask strokes take the tips too (the old round brush is unchanged).
        var mask = LayerMask.For(64, 64);
        new MaskStroke(mask, true, new BrushSettings(BrushTip.Spray, 1f, 1f, 0.15f, 3)).To(new Vector2(0.5f), new Vector2(0.2f));
        var hidden = mask.Alpha.Count(v => v < 255);
        Check(hidden > 0 && hidden < MathF.PI * 12.8f * 12.8f * 0.5f, $"eraser: the spray tip hides speckles ({hidden})");

        // Undo sees a stroke on a painted picture (a new copy of it), not a picture that finished loading.
        var before = new Layer { Painted = true, Image = canvas, ImagePath = "x.tex" };
        var after = before.Snapshot();
        after.Image = PaintCanvas.Copy(canvas);
        Check(!UndoStack.Same(new List<Layer> { before }, new List<Layer> { after }), "undo: a stroke on a painted picture is a change");
        var loaded = new Layer { ImagePath = "y.png" };
        var loadedNow = loaded.Snapshot();
        loadedNow.Image = canvas;
        Check(UndoStack.Same(new List<Layer> { loaded }, new List<Layer> { loadedNow }), "undo: a picture that finished loading is not");
        // Every stroke keeps a copy of the picture: the history keeps only the latest few.
        var history = new UndoStack();
        var live = new List<Layer> { new() { Painted = true, Image = PaintCanvas.Blank(LayerKind.Color, 16, 16) } };
        for (var i = 0; i < 30; i++)
        {
            history.Push(live);
            live[0].Image = PaintCanvas.Copy(live[0].Image!);
        }
        var steps = 0;
        while (history.Undo(live) is { } back)
        {
            live = back;
            steps++;
        }
        Check(steps is > 0 and <= UndoStack.MaxPaintedCopies, $"undo: only the latest strokes on a painted picture are kept ({steps})");
        Check(new Layer { Painted = true }.Fixed, "paint: a painted layer covers its skin and is not moved by hand");
    }
}
