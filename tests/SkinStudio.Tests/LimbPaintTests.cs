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

/// <summary>Painting, wrapping and moving things on round parts of the body (arms, neck, waist), as real models are made.</summary>
public static class LimbPaintTests
{
    private const float R = 0.03f;

    /// <summary>
    /// A tube along y (front +z), its texture cut at the back: u 0–1 round it from behind, v 0 at the top.
    /// <paramref name="warp"/> moves the columns (0–1 → 0–1) to make some sides denser.
    /// </summary>
    private static BakeSurface Tube(Func<float, float> radius, float y0, float y1, int around = 48, int rings = 40, Func<float, float>? warp = null, float shiftU = 0)
    {
        var pos = new List<Vector3>();
        var nrm = new List<Vector3>();
        var uv = new List<Vector2>();
        var idx = new List<int>();
        for (var r = 0; r <= rings; r++)
            for (var a = 0; a <= around; a++)
            {
                var u = warp?.Invoke(a / (float)around) ?? a / (float)around;
                var (sin, cos) = MathF.SinCos((u - 0.5f) * MathF.Tau);
                var y = y0 + (y1 - y0) * r / rings;
                var o = new Vector3(sin, 0, cos);
                pos.Add(o * radius(y) + new Vector3(0, y, 0));
                nrm.Add(o);
                uv.Add(new Vector2(u + shiftU, 1 - r / (float)rings));
                if (r == rings || a == around)
                    continue;
                int i = r * (around + 1) + a, j = i + around + 1;
                idx.AddRange(new[] { i, i + 1, j, i + 1, j + 1, j });
            }
        return new BakeSurface { Positions = pos.ToArray(), Normals = nrm.ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray() };
    }

    private static Layer Band(float w, float h, float rotation = 0, float radius = R) => new()
    {
        Mode = PlacementMode.Projected, Origin = new Vector3(0, 0, radius), Direction = -Vector3.UnitZ, Up = Vector3.UnitY, Wrap = true,
        WorldSize = new Vector2(w, h), Rotation = rotation, Image = Builders.Solid(8, 8, 255, 0, 0),
    };

    public static void Run()
    {
        // ---- finding the limb
        var dense = Tube(_ => R, -0.15f, 0.15f, warp: u => u * u * (3 - 2 * u));
        var fit = LimbFit.Fit(new Vector3(0, 0, R), -Vector3.UnitZ, new[] { dense });
        var lopsided = Tube(_ => R, -0.15f, 0.15f, warp: u => MathF.Pow(u, 2.2f));
        var fit2 = LimbFit.Fit(new Vector3(0, 0, R), -Vector3.UnitZ, new[] { lopsided });
        foreach (var (f, name) in new[] { (fit, "more vertices behind"), (fit2, "more vertices on one side") })
            Check(f is { } x && new Vector2(x.Center.X, x.Center.Z).Length() < R * 0.05f && MathF.Abs(x.Radius - R) < R * 0.05f && MathF.Abs(x.Axis.Y) > 0.995f,
                  $"limb: centred with {name} ({f})");
        var coarse = LimbFit.Fit(new Vector3(0, 0, 0.14f), -Vector3.UnitZ, new[] { Tube(_ => 0.14f, -0.3f, 0.3f, 13, 9) });
        Check(coarse is { } w && MathF.Abs(w.Radius - 0.14f) < 0.01f && MathF.Abs(w.Axis.Y) > 0.99f, $"limb: a waist of few, big triangles ({coarse})");

        // ---- a wrapped picture turned 45° is painted up to its corners
        const int size = 256;
        var arm = Tube(_ => R, -0.2f, 0.2f);
        var turned = Band(0.25f, 0.25f, MathF.PI / 4);
        var baked = Baker.Bake(Builders.Solid(size, size, 100, 100, 100), LayerKind.Color, new[] { arm }, new[] { turned });
        int Red(RgbaImage img, float y) => Builders.Px(img, size / 2, (int)((0.2f - y) / 0.4f * size))[0];
        Check(Red(baked, 0) == 255 && Red(baked, 0.171f) == 255 && Red(baked, -0.171f) == 255 && Red(baked, 0.19f) == 100,
              $"wrap: a turned picture isn't cut at its corners ({Red(baked, 0.171f)}, {Red(baked, -0.171f)})");

        Neck();
        Brush(arm);
        Move(arm);
    }

    /// <summary>A band round the neck, over two skins (face and body) of different girth: its picture goes on across the join.</summary>
    private static void Neck()
    {
        const int size = 256;
        SkinGroup Skin(string name, BodySlot slot, BakeSurface s) => new()
        {
            Key = name, Normal = null, Mask = null, Materials = new(),
            Diffuse = new SkinTexture { GamePath = name, Source = name, Role = Formats.TextureRole.Diffuse, Image = Builders.Solid(size, size, 0, 0, 0) },
            Parts = new() { new SkinPart { Slot = slot, ModelGamePath = name, ModelSource = name, Surfaces = new() { s } } },
        };
        float Girth(float y) => 0.05f - y * 0.25f;
        var head = Skin("head", BodySlot.Face, Tube(Girth, 0, 0.08f, 40, 16, u => u * u * (3 - 2 * u)));
        var body = Skin("body", BodySlot.Body, Tube(Girth, -0.12f, 0, 52, 24));
        // The picture's red grows to the right and its green down.
        var picture = Builders.Solid(256, 256, 0, 0, 0);
        for (var y = 0; y < 256; y++)
            for (var x = 0; x < 256; x++)
                (picture.Pixels[(y * 256 + x) * 4], picture.Pixels[(y * 256 + x) * 4 + 1]) = ((byte)x, (byte)y);
        var band = Band(0.3f, 0.06f, radius: 0.05f);
        band.Image = picture;
        band.Reach = SkinReach.Both;
        var jobs = TextureJob.Plan(new[] { head, body }, new[] { band }).ToDictionary(j => j.Texture.GamePath, j => j.Bake(new BakeOptions(), default));
        var worst = 0;
        foreach (var u in new[] { 0.15f, 0.3f, 0.5f, 0.65f, 0.85f })
        {
            var a = Builders.Px(jobs["head"], (int)(u * size), size - 1);
            var b = Builders.Px(jobs["body"], (int)(u * size), 0);
            worst = Math.Max(worst, Math.Max(Math.Abs(a[0] - b[0]), Math.Abs(a[1] - b[1])));
        }
        Check(worst <= 6, $"wrap: a band over two skins (the neck) matches at the join (off by {worst} of 255)");
    }

    private static RgbaImage Empty() => new() { Width = 400, Height = 400, Pixels = new byte[400 * 400 * 4] };

    /// <summary>Painted degrees round the arm at the middle row, right and left of the front.</summary>
    private static (float Left, float Right) Reached(RgbaImage img, int row = 200)
    {
        var on = Enumerable.Range(0, 400).Where(x => img.Pixels[(row * 400 + x) * 4 + 3] > 0).ToList();
        return on.Count == 0 ? (0, 0) : ((on.Min() / 400f - 0.5f) * 360, ((on.Max() + 1) / 400f - 0.5f) * 360);
    }

    private static RgbaImage Dot(SurfaceFootprint skin, float radius, float degrees = 0)
    {
        var img = Empty();
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        var o = new Vector3(sin, 0, cos);
        var stroke = new PaintStroke(img, new BrushSettings { Hardness = 1, Strength = 1 }, Vector4.One, false, false);
        stroke.OnSurface(skin, Matrix3x2.Identity, SurfaceDab.At(o * R, o, new Vector3(cos, 0, -sin), -Vector3.UnitY, radius)!.Value);
        return img;
    }

    /// <summary>A dab is as long round the arm as along it, and goes on past the side seen from the front.</summary>
    private static void Brush(BakeSurface arm)
    {
        var skin = SurfaceFootprint.Build(new[] { arm });
        foreach (var part in new[] { 0.5f, 0.9f, 1.2f, 1.5f })
        {
            var (l, r) = Reached(Dot(skin, R * part));
            var wanted = part * 180 / MathF.PI;
            Check(MathF.Abs(r - wanted) < 4 && MathF.Abs(l + wanted) < 4, $"brush: {part} radii reach {wanted:0}° round the arm ({l:0}°, {r:0}°)");
        }
        // Models laid out one texture to the side (their coordinates repeat): the same paint.
        var aside = Dot(SurfaceFootprint.Build(new[] { Tube(_ => R, -0.2f, 0.2f, shiftU: 1) }), R * 0.5f);
        Check(aside.Pixels.SequenceEqual(Dot(skin, R * 0.5f).Pixels), "brush: paints on a skin whose texture coordinates are past 1");
    }

    /// <summary>What is painted keeps its size when it is moved round the arm.</summary>
    private static void Move(BakeSurface arm)
    {
        var skin = SurfaceFootprint.Build(new[] { arm });
        var dot = Dot(skin, R * 0.4f);
        var (l0, r0) = Reached(dot);
        var t = PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (dot, false) }, Vector3.UnitY, out _)!;
        t.Offset = new Vector2(R, 0);
        var (l1, r1) = Reached(t.Apply()[0]);
        Check(MathF.Abs((l1 + r1) / 2 - 57.3f) < 4 && MathF.Abs(r1 - l1 - (r0 - l0)) < 4, $"move: 1 radius round the arm is 57°, the same size ({l0:0}…{r0:0}° -> {l1:0}…{r1:0}°)");
        t.Offset = Vector2.Zero;
        var (l2, r2) = Reached(t.Apply()[0]);
        Check(MathF.Abs(l2 - l0) < 1.5f && MathF.Abs(r2 - r0) < 1.5f, "move: back where it was");
        // A long mark round the front of the arm, wider than one side shows.
        var wide = Dot(skin, R * 1.5f);
        var tw = PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (wide, false) }, Vector3.UnitY, out var problem);
        Check(tw != null, $"move: a mark {Reached(wide)} round the arm can be moved ({problem})");
        if (tw != null)
        {
            tw.Scale = 0.5f;
            var (l3, r3) = Reached(tw.Apply()[0]);
            Check(MathF.Abs(r3 - 43) < 4 && MathF.Abs(l3 + 43) < 4, $"move: …and halved, with nothing left behind ({l3:0}…{r3:0}°)");
        }
    }
}
