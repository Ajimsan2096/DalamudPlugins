using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Smudge and blur: the tools that work with the paint a layer already has.</summary>
internal static class BlendTests
{
    private const int Side = 128;

    private static RgbaImage Picture(Func<int, int, (byte, byte, byte, byte)> at, int side = Side)
    {
        var px = new byte[side * side * 4];
        for (var i = 0; i < side * side; i++)
            (px[i * 4], px[i * 4 + 1], px[i * 4 + 2], px[i * 4 + 3]) = at(i % side, i / side);
        return new RgbaImage { Width = side, Height = side, Pixels = px };
    }

    private static RgbaImage RedBlue() => Picture((x, _) => x < Side / 2 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)0, (byte)255, (byte)255));

    private static byte[] At(RgbaImage img, int x, int y) => img.Pixels[((y * img.Width + x) * 4)..((y * img.Width + x) * 4 + 4)];

    private static BrushSettings Round(float strength, float hardness = 0.5f) => new(BrushTip.Round, hardness, strength);

    private static void Drag(ICanvasStroke s, float x0, float x1, float radius, float y = 0.5f, int side = Side)
    {
        for (var i = 0; i <= 20; i++)
            s.To(new Vector2(x0 + (x1 - x0) * i / 20, y), new Vector2(radius / side));
    }

    public static void Run()
    {
        Blur();
        Smudge();
        OnSkin();
        Tips();
        Speed();
    }

    private static void Blur()
    {
        var img = RedBlue();
        var s = new BlendStroke(img, Round(0.5f), BlendTool.Blur);
        Drag(s, 0.4f, 0.6f, 16);
        byte[] left = At(img, 62, 64), right = At(img, 65, 64);
        Check(left[2] > 60 && right[0] > 60 && left[0] > left[2] && right[2] > right[0],
              $"blur: the edge between two colours becomes a gradient ({left[0]},{left[2]} | {right[0]},{right[2]})");
        Check(Enumerable.Range(0, Side * Side).All(i => img.Pixels[i * 4 + 3] == 255), "blur: solid paint stays solid");
        Check(At(img, 64, 20).SequenceEqual(new byte[] { 0, 0, 255, 255 }), "blur: only under the brush");

        var before = (byte[])img.Pixels.Clone();
        Drag(s, 0.6f, 0.4f, 16);
        Check(img.Pixels.Zip(before).Max(p => Math.Abs(p.First - p.Second)) <= 40 && At(img, 62, 64).SequenceEqual(left),
              "blur: going over it in the same stroke doesn't add up");
        Drag(new BlendStroke(img, Round(0.5f), BlendTool.Blur), 0.4f, 0.6f, 16);
        Check(At(img, 58, 64)[2] > before[(64 * Side + 58) * 4 + 2], "blur: another stroke softens more");

        var line = Picture((x, _) => (255, 0, 0, (byte)(x is >= 60 and < 68 ? 255 : 0)));
        Drag(new BlendStroke(line, Round(0.6f), BlendTool.Blur), 0.4f, 0.6f, 16);
        var row = Enumerable.Range(44, 40).Select(x => At(line, x, 64)).ToArray();
        Check(row.Where(p => p[3] > 8).All(p => p[0] > 245 && p[1] < 10 && p[2] < 10), "blur: fading into nothing keeps the colour, with no dark edge");
        Check(At(line, 57, 64)[3] is > 20 and < 235 && At(line, 63, 64)[3] < 255, $"blur: the line's edge is soft ({At(line, 57, 64)[3]})");

        int Edge(float strength)
        {
            var e = RedBlue();
            Drag(new BlendStroke(e, Round(strength), BlendTool.Blur), 0.4f, 0.6f, 16);
            return Enumerable.Range(0, Side).Count(x => At(e, x, 64)[0] is > 12 and < 243);
        }
        int low = Edge(0.1f), high = Edge(1f);
        Check(low > 0 && high > low * 2, $"blur: more strength, wider blur ({low} px, {high} px)");

        var flat = Picture((_, _) => (90, 140, 33, 77));
        var same = (byte[])flat.Pixels.Clone();
        Drag(new BlendStroke(flat, Round(1), BlendTool.Blur), 0f, 1f, 20);
        Drag(new BlendStroke(flat, Round(1), BlendTool.Smudge), 0f, 1f, 20);
        Check(flat.Pixels.Zip(same).Max(p => Math.Abs(p.First - p.Second)) <= 1, "blur and smudge: an even colour stays as it is, also at the picture's edge");

        var held = RedBlue();
        var h = new BlendStroke(held, Round(1, 0f), BlendTool.Blur);
        h.To(new Vector2(0.42f, 0.5f), new Vector2(16f / Side));
        var once = At(held, 62, 64)[2];
        for (var i = 0; i < 40; i++)
            h.Hold();
        Check(At(held, 62, 64)[2] > once, $"blur: held still, its soft edge fills in ({once} to {At(held, 62, 64)[2]})");
    }

    private static void Smudge()
    {
        int Reach(float strength)
        {
            var img = RedBlue();
            Drag(new BlendStroke(img, Round(strength), BlendTool.Smudge), 0.35f, 0.9f, 10);
            return Enumerable.Range(Side / 2, Side / 2).Count(x => At(img, x, 64)[0] > 50);
        }
        int gentle = Reach(0.2f), strong = Reach(0.9f);
        Check(gentle >= 1 && strong > gentle * 2, $"smudge: the colour is dragged the way the brush goes, further with more strength ({gentle} px, {strong} px)");

        var one = RedBlue();
        Drag(new BlendStroke(one, Round(0.8f), BlendTool.Smudge), 0.35f, 0.7f, 10);
        Check(At(one, 60, 64)[2] < 40, "smudge: nothing is dragged backwards");
        Check(At(one, 70, 20)[0] == 0, "smudge: only under the brush");
        Check(Enumerable.Range(64, 40).Count(x => At(one, x, 64) is var p && p[0] > 40 && p[2] > 40) >= 5, "smudge: the colours mix");

        var still = RedBlue();
        var untouched = (byte[])still.Pixels.Clone();
        var click = new BlendStroke(still, Round(1), BlendTool.Smudge);
        click.To(new Vector2(0.5f), new Vector2(0.1f));
        click.Hold();
        Check(still.Pixels.SequenceEqual(untouched), "smudge: a click without moving changes nothing");

        var lifted = RedBlue();
        var l = new BlendStroke(lifted, Round(1), BlendTool.Smudge);
        l.To(new Vector2(0.2f, 0.5f), new Vector2(8f / Side));
        l.Lift(0);
        Drag(l, 0.7f, 0.9f, 8);
        Check(Enumerable.Range(70, 50).All(x => At(lifted, x, 64)[0] == 0), "smudge: lifted and put down elsewhere, the finger is clean");

        var paint = Picture((x, _) => (200, 30, 90, (byte)(x < Side / 2 ? 255 : 0)));
        Drag(new BlendStroke(paint, Round(0.9f), BlendTool.Smudge), 0.35f, 0.8f, 10);
        var pulled = At(paint, 74, 64);
        Check(pulled[3] > 30 && Math.Abs(pulled[0] - 200) <= 3 && Math.Abs(pulled[2] - 90) <= 3, $"smudge: paint pulled over bare skin keeps its colour ({string.Join(",", pulled)})");

        var both = RedBlue();
        var m = new BlendStroke(both, Round(0.9f), BlendTool.Smudge);
        for (var i = 0; i <= 20; i++)
        {
            m.To(new Vector2(0.4f + i * 0.01f, 0.25f), new Vector2(8f / Side));
            m.To(new Vector2(0.6f - i * 0.01f, 0.75f), new Vector2(8f / Side), 1);
        }
        Check(At(both, 70, 32)[0] > 60 && At(both, 57, 96)[2] > 60, "smudge: with mirror strokes each side drags its own colours");

        var relief = PaintCanvas.Blank(LayerKind.Normal, Side, Side);
        for (var i = 0; i < Side * Side; i++)
            if (i % Side < Side / 2)
                relief.Pixels[i * 4] = relief.Pixels[i * 4 + 1] = relief.Pixels[i * 4 + 2] = 255;
        Drag(new BlendStroke(relief, Round(0.6f), BlendTool.Blur), 0.4f, 0.6f, 12);
        Check(At(relief, 64, 64) is var slope && slope[0] is > 135 and < 250 && slope[0] == slope[1] && slope[3] == 255, "blur: a painted relief gets a slope and stays a height");
    }

    /// <summary>Two halves that meet on the body and are apart, one of them flipped, on the texture.</summary>
    private static void OnSkin()
    {
        const int side = 200;
        BakeSurface Half(float x0, float x1, float u0, float u1) => new()
        {
            Positions = new[] { new Vector3(x0, 0.2f, 0), new Vector3(x1, 0.2f, 0), new Vector3(x1, -0.2f, 0), new Vector3(x0, -0.2f, 0) },
            Normals = Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            Uvs = new[] { new Vector2(u0, 0.1f), new Vector2(u1, 0.1f), new Vector2(u1, 0.9f), new Vector2(u0, 0.9f) },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
        };
        var skin = SurfaceFootprint.Build(new[] { Half(-0.2f, 0f, 0.05f, 0.45f), Half(0f, 0.2f, 0.95f, 0.55f) });
        // Red on the left half, blue on the right one, nothing between them on the texture.
        RgbaImage Halves() => Picture((x, _) => x < 92 ? ((byte)255, (byte)0, (byte)0, (byte)255) : x >= 108 ? ((byte)0, (byte)0, (byte)255, (byte)255) : default, side);
        void Across(BlendStroke s, float from, float to)
        {
            for (var i = 0; i <= 20; i++)
                s.OnSurface(skin, Matrix3x2.Identity, SurfaceDab.At(new Vector3(from + (to - from) * i / 20, 0, 0), Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY, 0.04f)!.Value);
        }

        var img = Halves();
        Across(new BlendStroke(img, Round(0.8f), BlendTool.Blur), -0.02f, 0.02f);
        byte[] a = At(img, 88, 100), b = At(img, 191, 100);
        Check(a[2] > 60 && b[0] > 60 && a[3] > 250 && b[3] > 250, $"blur in 3D: the two sides of a seam melt into each other and don't fade ({a[0]},{a[2]},{a[3]} | {b[0]},{b[2]},{b[3]})");

        img = Halves();
        Across(new BlendStroke(img, Round(0.95f), BlendTool.Smudge), -0.05f, 0.08f);
        var over = At(img, 180, 100);
        Check(over[0] > 60 && over[3] > 250, $"smudge in 3D: the colour is dragged across the seam ({over[0]},{over[2]},{over[3]})");
        Check(At(img, 80, 100)[2] < 30, "smudge in 3D: and not the other way");
    }

    private static void Tips()
    {
        var grain = new BrushStamp { Width = 8, Height = 8, Alpha = Enumerable.Range(0, 64).Select(i => (byte)((i + i / 8) % 2 * 255)).ToArray(), Scatter = 0.5f, Count = 2 };
        foreach (var tool in Enum.GetValues<BlendTool>())
        {
            var made = Enum.GetValues<BrushTip>().Select(tip =>
            {
                var img = RedBlue();
                Drag(new BlendStroke(img, new BrushSettings(tip, 0.5f, 0.8f, 0.3f, 3, grain), tool), 0.3f, 0.7f, 14);
                return img.Pixels;
            }).ToArray();
            var clean = RedBlue().Pixels;
            Check(made.All(p => !p.SequenceEqual(clean)), $"{tool}: works with every tip");
            Check(made.Select((p, i) => made.Skip(i + 1).All(o => !o.SequenceEqual(p))).All(x => x), $"{tool}: and each tip leaves its own texture");
        }
        var tiny = RedBlue();
        Drag(new BlendStroke(tiny, Round(1), BlendTool.Blur), 0.4f, 0.6f, 0.1f);
        Drag(new BlendStroke(tiny, Round(1), BlendTool.Smudge), 0.4f, 0.6f, 0.1f);
        new BlendStroke(tiny, Round(0.05f), BlendTool.Blur).To(new Vector2(-3, 5), new Vector2(0.01f));
        Check(true, "blur and smudge: a brush thinner than a pixel, or off the picture, is no problem");
    }

    private static void Speed()
    {
        const int side = 2048;
        foreach (var tool in Enum.GetValues<BlendTool>())
        {
            var img = Picture((x, y) => ((byte)x, (byte)y, 0, 255), side);
            var s = new BlendStroke(img, Round(0.6f), tool);
            var clock = Stopwatch.StartNew();
            Drag(s, 0.3f, 0.7f, 150, 0.5f, side);
            Check(clock.ElapsedMilliseconds < 6000, $"{tool}: a 300 px brush over 800 px takes {clock.ElapsedMilliseconds} ms");
        }
    }
}
