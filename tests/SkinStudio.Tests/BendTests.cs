using System;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Bending a layer into an arc and making it thinner (<see cref="Bender"/>), placed or painted.</summary>
internal static class BendTests
{
    private const int Size = 200;

    public static void Run()
    {
        // The arc itself.
        var ok = true;
        foreach (var tall in new[] { false, true })
            foreach (var deg in new[] { -300f, -90f, 20f, 180f, 300f })
            {
                var b = new Bender(deg * MathF.PI / 180f, 1f, tall);
                foreach (var p in new[] { new Vector2(0, 0), new Vector2(0.45f, 0.05f), new Vector2(-0.4f, -0.1f), new Vector2(0.1f, 0.12f) })
                {
                    var q = tall ? new Vector2(p.Y, p.X) : p;
                    ok &= Vector2.Distance(b.Unbend(b.Bend(q)), q) < 1e-3f;
                }
            }
        Check(ok, "bend: undoing it gives back the place, both ways, wide and tall, up to 300°");
        var half = new Bender(MathF.PI, 1f, false);
        var end = half.Bend(new Vector2(0.5f, 0));
        Check(half.Bend(Vector2.Zero).Length() < 1e-6f && MathF.Abs(end.X - 1 / MathF.PI) < 1e-3f && MathF.Abs(end.Y - 1 / MathF.PI) < 1e-3f,
              $"bend: 180° is half a circle of the same length, its middle in place and its ends down ({end})");
        Check(!new Bender(0, 1, false).Active && new Bender(0, 1, false).Bend(new Vector2(0.3f, 0.2f)) == new Vector2(0.3f, 0.2f), "bend: none at 0°");

        RunFlat();
        RunBody();
        RunRelief();
        RunPainted();
    }

    private static RgbaImage Solid(int w, int h, byte r = 255, byte g = 0, byte b = 0) =>
        new() { Width = w, Height = h, Pixels = Enumerable.Range(0, w * h).SelectMany(_ => new[] { r, g, b, (byte)255 }).ToArray() };

    private static BakeSurface Sheet() => new()
    {
        Positions = new[] { new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, -0.5f, 0) },
        Normals = Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
        Uvs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
        Indices = new[] { 0, 1, 2, 0, 2, 3 },
    };

    private static bool Red(RgbaImage img, float u, float v) => img.Pixels[((int)(v * Size) * Size + (int)(u * Size)) * 4] > 128;

    private static Layer Band() => new() { Image = Solid(60, 6), Center = new Vector2(0.5f), Size = new Vector2(0.6f, 0.06f) };

    private static RgbaImage Bake(Layer l) => Baker.Bake(Solid(Size, Size, 0), l.Kind, new[] { Sheet() }, new[] { l });

    private static void RunFlat()
    {
        var l = Band();
        l.Bend = MathF.PI;
        var baked = Bake(l);
        // Half a circle of radius 0.6/π = 0.191 with its top at the centre.
        Check(Red(baked, 0.5f, 0.5f) && Red(baked, 0.5f - 0.186f, 0.67f) && Red(baked, 0.5f + 0.186f, 0.67f) && !Red(baked, 0.25f, 0.5f),
              "bend: a flat layer is painted as an arc, also outside its box");
        Check(UvBox.Inside(l, new Vector2(0.686f, 0.67f)) && !UvBox.Inside(l, new Vector2(0.5f, 0.67f)), "bend: the arc can be clicked where it left the box");
        Check(Projection.BentUvOutline(l).All(p => p.Y > 0.46f) && Vector2.Distance(new Projection(l).ToUv(new Vector2(0.5f)), l.Center) < 1e-5f, "bend: its outline follows it");

        var upright = new Layer { Image = Solid(6, 60), Center = new Vector2(0.5f), Size = new Vector2(0.06f, 0.6f), Bend = MathF.PI };
        Check(Projection.BentUvOutline(upright).All(p => p.X > 0.46f) && Projection.BentUvOutline(upright).Max(p => p.X) > 0.68f,
              "bend: a tall picture bends along its height, its ends to the right");

        // The mirror image of a tall one bends the other way: reflecting its outline gives the mirrored layer's.
        var tall = new Layer { Mode = PlacementMode.Projected, Image = Solid(6, 60), WorldSize = new Vector2(0.03f, 0.3f), Bend = 1.5f, Rotation = 0.4f, Origin = new Vector3(0.2f, 0, 0) };
        var a = Projection.BentWorldOutline(tall).Select(Symmetry.Reflect).ToArray();
        var b = Projection.BentWorldOutline(Symmetry.Mirrored(tall));
        Check(a.All(p => b.Min(q => Vector3.Distance(p, q)) < 2e-3f), "bend: “Both sides” is the exact reflection of a bent picture");
    }

    private static void RunBody()
    {
        var l = Band();
        l.Mode = PlacementMode.Projected;
        l.WorldSize = new Vector2(0.6f, 0.06f);
        l.Bend = -MathF.PI;
        l.Depth = 0.05f;
        var baked = Bake(l);
        Check(Red(baked, 0.5f, 0.5f) && Red(baked, 0.5f - 0.186f, 0.33f) && Red(baked, 0.5f + 0.186f, 0.33f) && !Red(baked, 0.25f, 0.5f),
              "bend: a sticker on the body too, the other way with a negative bend");
    }

    private static void RunRelief()
    {
        // A relief leaning right everywhere: at the ends of half a circle it leans down and up.
        var l = Band();
        l.Kind = LayerKind.Normal;
        l.Image = Solid(60, 6, 200, 128, 230);
        l.Bend = MathF.PI;
        var baked = Baker.Bake(Solid(Size, Size, 128, 128, 255), LayerKind.Normal, new[] { Sheet() }, new[] { l });
        (int R, int G) At(float u, float v)
        {
            var o = ((int)(v * Size) * Size + (int)(u * Size)) * 4;
            return (baked.Pixels[o], baked.Pixels[o + 1]);
        }
        var mid = At(0.5f, 0.5f);
        var right = At(0.5f + 0.19f, 0.68f);
        var left = At(0.5f - 0.19f, 0.68f);
        Check(mid.R > 180 && Math.Abs(mid.G - 128) < 12 && right.G > 180 && Math.Abs(right.R - 128) < 25 && left.G < 76,
              $"bend: a relief turns with the arc (middle {mid}, right end {right}, left end {left})");
    }

    private static void RunPainted()
    {
        var skin = SurfaceFootprint.Build(new[] { Sheet() });
        // A slanted scar, 45° down to the right, 0.3 long and 0.04 thick.
        var scar = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var stroke = new PaintStroke(scar, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(1, 0, 0, 1), false);
        for (var i = 0; i <= 40; i++)
        {
            var d = (i / 40f - 0.5f) * 0.26f / MathF.Sqrt(2);
            stroke.OnSurface(skin, Matrix3x2.Identity, SurfaceDab.At(new Vector3(d, -d, 0), Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY, 0.02f)!.Value);
        }
        int A(RgbaImage img, float x, float y) => img.Pixels[((int)((0.5f - y) * Size) * Size + (int)((x + 0.5f) * Size)) * 4 + 3];
        float Extent(RgbaImage img, Vector2 way)
        {
            var far = Enumerable.Range(0, Size * Size).Where(i => img.Pixels[i * 4 + 3] > 100)
                                .Select(i => Vector2.Dot(new Vector2((i % Size + 0.5f) / Size - 0.5f, (i / Size + 0.5f) / Size - 0.5f), way)).DefaultIfEmpty().ToArray();
            return far.Max() - far.Min();
        }
        var along = Vector2.Normalize(new Vector2(1, 1));
        var over = Vector2.Normalize(new Vector2(1, -1));
        var t = PaintedTransform.Start(skin, Matrix3x2.Identity, new[] { (scar, false) }, Vector3.UnitY, out _)!;
        Check(MathF.Abs(t.Axis - MathF.PI / 4) < 0.03f, $"shrink painted: the scar's own direction is found ({t.Axis * 180 / MathF.PI:F0}°)");
        t.Thickness = 0.4f;
        var thin = t.Apply()[0];
        Check(MathF.Abs(Extent(thin, along) - Extent(scar, along)) < 0.02f && MathF.Abs(Extent(thin, over) - 0.4f * Extent(scar, over)) < 0.01f,
              $"shrink painted: thinner across the scar, as long as before ({Extent(scar, over):F3} → {Extent(thin, over):F3} thick, {Extent(scar, along):F3} → {Extent(thin, along):F3} long)");
        t.Thickness = 0.1f;
        var line = t.Apply()[0];
        Check(Enumerable.Range(-20, 41).All(i => Enumerable.Range(-1, 3).Any(k => A(line, i * 0.005f / 1.5f, -i * 0.005f / 1.5f + k * 0.005f) > 0)), "shrink painted: a very thin scar has no gaps");
        t.Thickness = 1f;
        t.Bend = MathF.PI;
        var bent = t.Apply()[0];
        // Half a circle: its middle stays, its ends leave the line, and it is shorter from end to end.
        Check(A(bent, 0, 0) > 200 && A(scar, 0.08f, -0.08f) > 200 && A(bent, 0.08f, -0.08f) == 0 && Extent(bent, along) < 0.25f && Extent(bent, over) > 0.09f,
              $"bend painted: the scar curves around its middle ({Extent(bent, along):F3} × {Extent(bent, over):F3})");
        t.Bend = 0;
        t.Across = true;
        t.Thickness = 0.5f;
        var shorter = t.Apply()[0];
        Check(MathF.Abs(Extent(shorter, along) - 0.5f * Extent(scar, along)) < 0.015f, "shrink painted: the other way, it gets shorter");
        t.Across = false;
        t.Thickness = 1f;
        var back = t.Apply()[0];
        Check(Enumerable.Range(0, Size * Size).All(i => Math.Abs(back.Pixels[i * 4 + 3] - scar.Pixels[i * 4 + 3]) <= 2), "bend painted: back to 0° and 100%, it is as it was painted");
    }
}
