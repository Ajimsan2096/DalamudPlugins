using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>The design without the skin: put back on the skin it must look the same, and it must hold nothing of it.</summary>
public static class DesignTests
{
    private const int N = 128;

    public static void Run()
    {
        SameAgain();
        NothingOfTheSkin();
        Blending();
        LeftOut();
        Files();
    }

    private static RgbaImage Picture(int w, int h, Func<float, float, Vector4> at)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var c = at((x + 0.5f) / w, (y + 0.5f) / h);
                for (var i = 0; i < 4; i++)
                    px[(y * w + x) * 4 + i] = (byte)Math.Clamp(MathF.Round(c[i] * 255), 0, 255);
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static SkinGroup Skin(int seed, string key = "skin")
    {
        SkinTexture Texture(string end, TextureRole role) => new()
        {
            GamePath = key + end, Source = "", Role = role,
            Image = Picture(N, N, (u, v) => role == TextureRole.Normal
                                      ? new Vector4(0.5f + 0.1f * MathF.Sin(u * 20 + seed), 0.5f + 0.1f * MathF.Cos(v * 17 + seed), 0.8f, 1)
                                      : new Vector4(0.6f + 0.3f * MathF.Sin(u * 9 + seed), 0.5f + 0.2f * MathF.Cos(v * 7 + seed), 0.4f + 0.3f * u, 1)),
        };
        return new SkinGroup
        {
            Key = key, Diffuse = Texture("_d.tex", TextureRole.Diffuse), Normal = Texture("_n.tex", TextureRole.Normal), Mask = Texture("_s.tex", TextureRole.Mask),
            Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "", ModelSource = "", Surfaces = new() { Builders.Quad() } } },
        };
    }

    private static Layer Flat(LayerKind kind, RgbaImage image, float x = 0.5f, float y = 0.5f, float size = 0.5f, float turn = 0) => new()
    {
        Kind = kind, GroupKey = "skin", Mode = PlacementMode.Uv, Center = new(x, y), Size = new(size), Rotation = turn, Image = image, Blend = BlendMode.Normal,
    };

    private static RgbaImage Soft(Vector3 colour) => Picture(48, 48, (u, v) => new Vector4(colour, Math.Clamp(1.4f - 2.6f * Vector2.Distance(new(u, v), new(0.5f)), 0, 1)));

    private static RgbaImage Bumps(float tilt) => Picture(64, 64, (u, v) => new Vector4(0.5f + tilt * MathF.Sin(u * 12), 0.5f + tilt * MathF.Cos(v * 9), 1, u < 0.2f ? 0 : 1));

    private static List<Layer> Work()
    {
        var erased = Flat(LayerKind.Color, Soft(new(0.1f, 0.7f, 0.2f)), 0.7f, 0.3f, 0.6f);
        erased.Mask = LayerMask.For(48, 48);
        new MaskStroke(erased.Mask, true, new BrushSettings(BrushTip.Round, 0.5f, 1f)).To(new(0.4f), new(0.2f));
        var see = Flat(LayerKind.Color, Soft(new(0.9f, 0.1f, 0.4f)), 0.4f, 0.4f, 0.6f, 30);
        see.Opacity = 0.6f;
        var sticker = new Layer
        {
            Kind = LayerKind.Color, Mode = PlacementMode.Projected, Image = Soft(new(0.1f, 0.2f, 0.9f)), Origin = new(0.6f, -0.6f, 0), WorldSize = new(0.5f), Depth = 0.2f, InkRelief = 0.5f,
        };
        var green = Flat(LayerKind.Mask, Soft(new(0.8f)), 0.35f, 0.6f);
        green.Channel = MaskChannel.Green;
        green.Paint = MaskPaint.Channel;
        var wet = Flat(LayerKind.Mask, Soft(Vector3.One), 0.6f, 0.4f, 0.7f);
        wet.Paint = MaskPaint.Wet;
        wet.WetGloss = 0.7f;
        wet.WetDarken = 0.5f;
        var openGl = Flat(LayerKind.Normal, Bumps(0.2f), 0.6f, 0.6f, 0.5f, 45);
        openGl.OpenGlNormal = true;
        return new() { erased, see, sticker, Flat(LayerKind.Normal, Bumps(0.04f), 0.3f, 0.3f), openGl, green, wet };
    }

    /// <summary>The pictures as someone else would add them: each on a layer of its kind that fills the texture.</summary>
    private static List<Layer> Again(IEnumerable<DesignPicture> pictures) => pictures.Select(p =>
    {
        var layer = Flat(p.Kind, p.Image, size: 1f);
        layer.Paint = MaskPaint.Channel;
        layer.Channel = p.Channel ?? MaskChannel.Red;
        return layer;
    }).ToList();

    private static List<DesignPicture> Paint(SkinGroup skin, params Layer[] layers) => Design.Paint(new[] { skin }, layers, TextureSize.Original).ToList();

    private static Dictionary<string, RgbaImage> Bake(SkinGroup skin, IReadOnlyList<Layer> layers, bool greenDown) =>
        TextureJob.Plan(new[] { skin }, layers).ToDictionary(j => j.Texture.GamePath, j => j.Bake(new BakeOptions { GameNormalGreenDown = greenDown }, CancellationToken.None));

    private static int Apart(RgbaImage a, RgbaImage b) => a.Pixels.Zip(b.Pixels, (x, y) => Math.Abs(x - y)).Max();

    private static void SameAgain()
    {
        var skin = Skin(1);
        var layers = Work();
        var pictures = Paint(skin, layers.ToArray());
        Check(pictures.Select(p => (p.Kind, p.Channel)).SequenceEqual(new (LayerKind, MaskChannel?)[]
              {
                  (LayerKind.Color, null), (LayerKind.Normal, null), (LayerKind.Mask, MaskChannel.Red), (LayerKind.Mask, MaskChannel.Green), (LayerKind.Mask, MaskChannel.Blue),
              }), "design: a picture for the colour, one for the relief and one for each channel of the shine");
        foreach (var greenDown in new[] { true, false })
        {
            Dictionary<string, RgbaImage> mine = Bake(skin, layers, greenDown), theirs = Bake(skin, Again(pictures), greenDown);
            foreach (var (path, image) in mine)
            {
                var original = new[] { skin.Diffuse!, skin.Normal!, skin.Mask! }.Single(t => t.GamePath == path).Image;
                var apart = theirs.TryGetValue(path, out var again) ? Apart(image, again) : 255;
                Check(apart <= 3 && Apart(image, original) > 25, $"design: put back on the skin, {path} is the same (green {(greenDown ? "down" : "up")}, {apart} apart)");
            }
        }
        var faint = new List<Layer> { Flat(LayerKind.Normal, Builders.Solid(8, 8, 131, 124, 255)) };
        var soft = Paint(skin, faint[0]);
        Check(soft.Count == 1 && Builders.Px(soft[0].Image, N / 2, N / 2)[3] is > 100 and < 200
              && Apart(Bake(skin, faint, true)["skin_n.tex"], Bake(skin, Again(soft), true)["skin_n.tex"]) <= 2, "design: weak relief is a fainter picture, and as strong once painted");
        var big = Design.Paint(new[] { skin }, layers, TextureSize.Balanced).ToList();
        Check(big.Count == pictures.Count && big.All(p => p.Image.Width == N * 2), "design: as big as the textures of the mod");
    }

    private static void NothingOfTheSkin()
    {
        var layers = Work().ToArray();
        List<DesignPicture> one = Paint(Skin(1), layers), other = Paint(Skin(5), layers);
        Check(one.Count == other.Count && one.Zip(other).All(p => p.First.Image.Pixels.AsSpan().SequenceEqual(p.Second.Image.Pixels)), "design: the same over any skin");
        Check(one.All(p => Builders.Px(p.Image, 1, N - 2)[3] == 0 && Enumerable.Range(0, N * N).Any(i => p.Image.Pixels[i * 4 + 3] > 100)), "design: transparent where nothing is painted");
    }

    private static void Blending()
    {
        var skin = Skin(1);
        var multiply = Flat(LayerKind.Color, Builders.Solid(8, 8, 200, 100, 50));
        multiply.Blend = BlendMode.Multiply;
        byte[] Middle(params Layer[] layers) => Builders.Px(Paint(skin, layers).Single().Image, N / 2, N / 2);
        Check(Middle(multiply).SequenceEqual(new byte[] { 200, 100, 50, 255 }) && Design.NeedsSkin(multiply), "design: with nothing under it, a layer that multiplies keeps its own colour");
        var under = Flat(LayerKind.Color, Builders.Solid(8, 8, 128, 128, 128));
        Check(Middle(under, multiply) is [>= 99 and <= 101, >= 49 and <= 51, >= 24 and <= 26, 255] && !Design.NeedsSkin(under), "design: over another layer it multiplies");

        var overlay = new SkinTexture { GamePath = "paint.tex", Source = "", Role = TextureRole.Diffuse, Image = Builders.Solid(16, 16, 0, 0, 0, 0), Overlay = true };
        var job = new TextureJob { Texture = overlay, Kind = LayerKind.Color, Surfaces = new() { Builders.Quad() }, Layers = new() { multiply } };
        Check(Builders.Px(job.Bake(new BakeOptions(), CancellationToken.None), 8, 8) is [0, 0, 0, 255], "face paint: painted as before");
    }

    private static void LeftOut()
    {
        var skin = Skin(1);
        Layer One(Action<Layer> change)
        {
            var layer = Flat(LayerKind.Color, Soft(new(1, 0, 0)));
            change(layer);
            return layer;
        }
        var wet = Flat(LayerKind.Mask, Soft(Vector3.One));
        wet.PatternId = WetSkin.Patterns[0].Id;
        var left = new[] { One(l => l.Visible = false), One(l => l.Guide = true), One(l => l.Image = null), One(l => l.Kind = LayerKind.Material), One(l => l.Opacity = 0), wet };
        Check(Paint(skin, left).Count == 0, "design: no hidden layers, guides, materials or Drenched patterns");
        Check(!left.Take(4).Append(wet).Any(Design.Holds), "design: and it is known before painting");
    }

    private static void Files()
    {
        var root = Path.Combine(Path.GetTempPath(), "bodystudio-design-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var skin = Skin(1);
            var pictures = Paint(skin, Work().ToArray());
            var (folder, count) = DesignFiles.Write(root, "My: skin - design", pictures, p => p.Kind.ToString());
            var names = Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(count == 5 && names.SequenceEqual(new[] { "Color.png", "Mask (2).png", "Mask (3).png", "Mask.png", "Normal.png" }), "design files: one each, none over another: " + string.Join(", ", names));
            Check(Path.GetDirectoryName(folder) == root && File.ReadAllBytes(Path.Combine(folder, "Color.png")).AsSpan().SequenceEqual(PngWriter.Encode(pictures[0].Image)), "design files: transparent PNG, in a folder of its own");
            var second = DesignFiles.Write(root, "My: skin - design", pictures.Take(1), p => p.Kind.ToString());
            Check(second.Folder == folder + " (2)" && Directory.GetFiles(folder).Length == 5, "design files: another export doesn't touch the first");
            Check(DesignFiles.Write(root, "Empty", Array.Empty<DesignPicture>(), _ => "x").Count == 0 && !Directory.Exists(Path.Combine(root, "Empty")), "design files: no folder when there is nothing");

            IEnumerable<DesignPicture> Fails()
            {
                yield return pictures[0];
                throw new IOException("disk full");
            }
            var failed = false;
            try
            {
                DesignFiles.Write(root, "Half", Fails(), _ => "x");
            }
            catch (IOException)
            {
                failed = true;
            }
            Check(failed && !Directory.Exists(Path.Combine(root, "Half")), "design files: nothing half done is left");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
