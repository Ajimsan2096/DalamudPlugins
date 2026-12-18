using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>
/// Left ↔ right: the other side of a skin point and of a texture position, a flat layer moved to the other side,
/// strokes with a mirror line, and deleting layers from the list.
/// </summary>
public static class MirrorTests
{
    /// <summary>A flat patch of skin facing +z, from x0 to x1 and y0 to y1, with texture positions from <paramref name="uvOf"/>.</summary>
    private static BakeSurface Grid(float x0, float x1, float y0, float y1, int n, Func<Vector3, Vector2> uvOf)
    {
        var pos = new List<Vector3>();
        var idx = new List<int>();
        for (var j = 0; j <= n; j++)
            for (var i = 0; i <= n; i++)
                pos.Add(new Vector3(x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * j / n, 0.1f));
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, d = c + 1;
                idx.AddRange(new[] { a, b, d, a, d, c });
            }
        return new BakeSurface
        {
            Positions = pos.ToArray(),
            Normals = pos.Select(_ => Vector3.UnitZ).ToArray(),
            Uvs = pos.Select(uvOf).ToArray(),
            Indices = idx.ToArray(),
        };
    }

    private static float V(Vector3 p) => 0.25f + (1.4f - p.Y) * 1.25f;

    private static bool Near2(Vector2 a, Vector2 b, float eps = 2e-3f) => Vector2.Distance(a, b) <= eps;

    public static void Run()
    {
        // ---- thin strokes and scars
        var thin = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        var line = new PaintStroke(thin, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false);
        line.To(new Vector2(0.1f, 0.5f), new Vector2(1e-5f));
        line.To(new Vector2(0.9f, 0.5f), new Vector2(1e-5f));
        var gaps = 0;
        for (var x = 8; x < 56; x++)
            if (thin.Pixels[(32 * 64 + x) * 4 + 3] == 0 && thin.Pixels[(31 * 64 + x) * 4 + 3] == 0)
                gaps++;
        var wide = 0;
        for (var y = 0; y < 64; y++)
            if (thin.Pixels[(y * 64 + 30) * 4 + 3] > 0)
                wide++;
        Check(gaps == 0 && wide <= 2, $"thin strokes: the finest line is unbroken and one or two pixels wide ({gaps} gaps, {wide} wide)");
        var scarLayer = new Layer { LinkId = "scar", PaintValue = new Vector4(1, 0, 0, 0.5f) };
        var copy = scarLayer.Clone();
        Check(copy.LinkId.Length == 0 && copy.PaintValue == scarLayer.PaintValue && new Layer().PaintValue == null,
              "scars: a copy keeps its paint but is painted on its own; plain layers use the brush's paint");
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(scarLayer);
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<Layer>(json)!;
        Check(back.LinkId == "scar" && back.PaintValue == scarLayer.PaintValue, "scars: the link and the paint are saved with the project");

        // One piece laid out like most bodies: the texture's left half is the body's left, mirrored (u = 1 − u).
        var halves = MirrorMap.Build(new[] { Grid(-0.2f, 0.2f, 1.0f, 1.4f, 16, p => new Vector2(0.5f + p.X * 1.25f, V(p))) })!;
        Check(halves.Other(new Vector3(0.1f, 1.2f, 0.12f), out var op, out var on, out var ouv) &&
              Vector3.Distance(op, new Vector3(-0.1f, 1.2f, 0.1f)) < 1e-3f && Vector3.Distance(on, Vector3.UnitZ) < 1e-3f,
              $"mirror: a point's other side is its reflection put back on the skin ({op})");
        Check(Near2(ouv, new Vector2(0.375f, V(op))), $"mirror: and its texture position ({ouv})");
        Check(halves.OtherUv(new Vector2(0.625f, 0.5f), out var o2) && Near2(o2, new Vector2(0.375f, 0.5f)), $"mirror: a texture position's other side ({o2})");
        Check(!halves.OtherUv(new Vector2(0.1f, 0.5f), out _), "mirror: a texture position off the body has no other side");
        Check(!halves.Other(new Vector3(0.1f, 1.2f, 0.3f), out _, out _, out _), "mirror: a point far from the skin has no other side");

        CheckMoved(halves, "halves", expectFlip: true);

        // Two pieces laid out alike: the left side's piece is the right side's, moved over and drawn mirrored.
        var pieces = MirrorMap.Build(new[]
        {
            Grid(0f, 0.2f, 1.0f, 1.4f, 8, p => new Vector2(0.55f + p.X * 2f, V(p))),
            Grid(-0.2f, 0f, 1.0f, 1.4f, 8, p => new Vector2(0.05f - p.X * 2f, V(p))),
        })!;
        Check(pieces.OtherUv(new Vector2(0.75f, 0.5f), out var o3) && Near2(o3, new Vector2(0.25f, 0.5f)), $"mirror: across pieces of the texture ({o3})");
        CheckMoved(pieces, "pieces", expectFlip: false);

        Check(!halves.SidesShareTexture && !pieces.SidesShareTexture, "mirror: a body with each side on its own part of the texture");
        // A face: the texture holds one half and the model draws it on both (u from the distance to the middle).
        var face = MirrorMap.Build(new[] { Grid(-0.08f, 0.08f, 1.5f, 1.7f, 16, p => new Vector2(0.1f + MathF.Abs(p.X) * 5f, V(p))) })!;
        Check(face.SidesShareTexture, "mirror: a face whose two halves share the texture is told apart");

        RunStrokes();
        RunDelete();
        RunFixes();
    }

    /// <summary>Wet skin seen in the 3D view, a material layer at no strength, a skin already wet from a mod.</summary>
    private static void RunFixes()
    {
        var half = Vector3.UnitZ;
        var plain = SoftRenderer.Highlight(new Vector4(165, 119, 153, 255), Vector3.UnitZ, half);
        var wet = SoftRenderer.Highlight(new Vector4(255, 38, 153, 255), Vector3.UnitZ, half);
        Check(wet > 0.5f && plain < wet * 0.5f && SoftRenderer.Highlight(new Vector4(0, 0, 0, 255), Vector3.UnitZ, half) == 0f,
              $"3D view: wet skin shines, plain skin a little, no shine none ({plain:0.00} / {wet:0.00})");

        var layer = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Oily, Opacity = 0f, FinishStrength = 0f };
        Check(SkinFinish.Constants(layer, 1f).Count == 0, "material: at no strength nothing changes (the detail is not taken away)");
        layer.FinishStrength = 0.5f;
        Check(Near(SkinFinish.Constants(layer, 1f)[SkinFinish.TileAlpha]![0], 0.5f), "material: half strength goes halfway from the material's own detail");
        layer.FinishStrength = 1f;
        Check(SkinFinish.Constants(layer, 1f)[SkinFinish.TileAlpha]![0] == 0f, "material: full strength is the finish's value");
        Check(new Layer().FinishStrength == 1f, "material: layers saved before (no strength in the file) keep their look");

        Check(WetSkin.FromWetMod(@"E:\PenumbraMods\Drenched Wet Skin TBSE 7.0\common\11\c0101b0001_b_s.tex") &&
              !WetSkin.FromWetMod(@"E:\PenumbraMods\The Body SE\common\15\c0101b0001_s.tex") && !WetSkin.FromWetMod(null),
              "wet: a mask from a wet-skin mod is recognised");
    }

    /// <summary>A flat layer moved to the other side shows the same picture point at every reflected point of the skin.</summary>
    private static void CheckMoved(MirrorMap map, string layout, bool expectFlip)
    {
        var l = new Layer { Mode = PlacementMode.Uv, Center = new Vector2(0.7f, 0.5f), Size = new Vector2(0.08f, 0.05f), Rotation = 0.3f };
        Check(map.MirrorFlat(l, out var c, out var size, out var rot, out var flip), $"mirror ({layout}): the layer has another side");
        var m = new Layer { Mode = PlacementMode.Uv, Center = c, Size = size, Rotation = rot, Mirror = flip };
        Check(flip == expectFlip && Near(size.X, l.Size.X, 0.01f) && Near(size.Y, l.Size.Y, 0.01f),
              $"mirror ({layout}): flipped {flip}, size {size}, turned {rot:0.00}");
        var worst = 0f;
        foreach (var d in new[] { new Vector2(0.02f, 0.01f), new Vector2(-0.03f, 0.015f), new Vector2(0.01f, -0.02f) })
        {
            var uv = l.Center + d;
            new Projection(l).Map(uv, default, default, out var st1, out _);
            map.OtherUv(uv, out var uv2);
            new Projection(m).Map(uv2, default, default, out var st2, out _);
            worst = MathF.Max(worst, Vector2.Distance(st1, st2));
        }
        Check(worst < 0.01f, $"mirror ({layout}): the same picture point lands on reflected points (worst {worst:0.0000})");
    }

    private static void RunStrokes()
    {
        // The brush on the left, its mirror line on the right: both erased, nothing in between.
        var mask = LayerMask.For(64, 64);
        var s = new MaskStroke(mask, true, new BrushSettings(BrushTip.Pencil, 1f, 1f));
        var r = new Vector2(0.03f);
        s.To(new Vector2(0.2f, 0.5f), r);
        s.To(new Vector2(0.8f, 0.5f), r, 1);
        s.To(new Vector2(0.3f, 0.5f), r);
        s.To(new Vector2(0.7f, 0.5f), r, 1);
        Check(mask.Sample(new Vector2(0.25f, 0.5f)) < 0.05f && mask.Sample(new Vector2(0.75f, 0.5f)) < 0.05f,
              "mirror strokes: the brush's line and its mirror line are both erased");
        Check(mask.Sample(new Vector2(0.5f, 0.5f)) > 0.95f, "mirror strokes: the two lines are not joined");
        s.Lift(1);
        s.To(new Vector2(0.7f, 0.15f), r, 1);
        Check(mask.Sample(new Vector2(0.7f, 0.33f)) > 0.95f && mask.Sample(new Vector2(0.7f, 0.15f)) < 0.05f,
              "mirror strokes: a lifted line starts afresh");

        // Where the two lines cross (the middle of the body), a pixel still changes once.
        var m2 = LayerMask.For(32, 32);
        var half = new MaskStroke(m2, true, new BrushSettings(BrushTip.Pencil, 1f, 0.5f));
        half.To(new Vector2(0.5f, 0.5f), new Vector2(0.1f));
        half.To(new Vector2(0.5f, 0.5f), new Vector2(0.1f), 1);
        Check(Near(m2.Sample(new Vector2(0.5f, 0.5f)), 0.5f, 0.02f), $"mirror strokes: crossing lines don't erase twice ({m2.Sample(new Vector2(0.5f, 0.5f)):0.00})");

        // The same on a painted picture.
        var canvas = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        var p = new PaintStroke(canvas, new BrushSettings(BrushTip.Pencil, 1f, 1f), new Vector4(1, 0, 0, 1), false);
        p.To(new Vector2(0.25f, 0.5f), r);
        p.To(new Vector2(0.75f, 0.5f), r, 1);
        Check(Builders.Px(canvas, 16, 32)[3] == 255 && Builders.Px(canvas, 48, 32)[3] == 255 && Builders.Px(canvas, 32, 32)[3] == 0,
              "mirror strokes: a painted picture gets both dabs and no line between them");
    }

    private sealed class Host : IProjectHost
    {
        public int Saves;
        public void Repaint() { }
        public void Save() => Saves++;
        public void Reloaded() { }
    }

    private static void RunDelete()
    {
        var list = new List<Layer>();
        var ed = new ProjectEditor(list, new Host());
        var a = new Layer { Name = "a" };
        var b = new Layer { Name = "b", Visible = false };
        var c = new Layer { Name = "c", Visible = false };
        ed.Add(new[] { a, b, c });
        ed.DeleteAll(list.Where(l => !l.Visible).ToList());
        Check(list.Count == 1 && list[0] == a && ed.SelectedId == null, "delete: the hidden layers go at once and the selection with them");
        ed.Undo();
        Check(list.Count == 3 && list.Select(l => l.Name).SequenceEqual(new[] { "a", "b", "c" }), "delete: one undo brings them all back, in order");
        var copy = a.Clone();
        ed.InsertAbove(list[0], copy);
        Check(list.IndexOf(copy) == 1 && ed.SelectedId == copy.Id, "other side: a copy goes just above its layer and is selected");
        ed.Undo();
        Check(list.Count == 3 && !list.Contains(copy), "other side: undone in one step");
    }
}
