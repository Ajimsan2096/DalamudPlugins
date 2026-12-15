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

/// <summary>0.7 features: resize handles, symmetry, height maps, shine layers and the layer limit.</summary>
public static class FeatureTests07
{
    private static bool Near2(Vector2 a, Vector2 b, float eps = 1e-3f) => Vector2.Distance(a, b) <= eps;
    private static bool Near3(Vector3 a, Vector3 b, float eps = 1e-3f) => Vector3.Distance(a, b) <= eps;

    public static void RunResize()
    {
        var c = new Vector2(0.5f);
        var s = new Vector2(0.2f, 0.1f);
        // Bottom-right corner (2) dragged out: the top-left corner stays, proportions kept.
        var (c1, s1) = UvBox.Resize(c, s, 0, 2, new Vector2(0.8f, 0.6f), ScaleMode.Anchored);
        var topLeft = c1 - s1 / 2;
        Check(Near2(topLeft, new Vector2(0.4f, 0.45f)), $"resize: the opposite corner stays put ({topLeft})");
        Check(Near(s1.X / s1.Y, 2f), "resize: a corner keeps the proportions");
        // Shift: free.
        var (_, s2) = UvBox.Resize(c, s, 0, 2, new Vector2(0.7f, 0.75f), ScaleMode.Free);
        Check(Near2(s2, new Vector2(0.3f, 0.3f)), $"resize: Shift changes width and height on their own ({s2})");
        // Ctrl+Shift: around the centre.
        var (c3, s3) = UvBox.Resize(c, s, 0, 2, new Vector2(0.7f, 0.6f), ScaleMode.CenteredFree);
        Check(Near2(c3, c) && Near2(s3, new Vector2(0.4f, 0.2f)), "resize: Ctrl keeps the centre");
        // Right edge (5): only the width, left edge stays.
        var (c4, s4) = UvBox.Resize(c, s, 0, 5, new Vector2(0.9f, 0.1f), ScaleMode.Anchored);
        Check(Near(s4.Y, 0.1f) && Near(s4.X, 0.5f) && Near(c4.X - s4.X / 2, 0.4f), "resize: an edge changes one side only");
        // Turned 90°: dragging along the texture's x changes the layer's height.
        var (_, s5) = UvBox.Resize(c, s, MathF.PI / 2, 5, c + new Vector2(0, 0.3f), ScaleMode.Anchored);
        Check(Near(s5.X, 0.4f), $"resize: works in the layer's own axes when turned ({s5})");
        // Never inside out.
        var (_, s6) = UvBox.Resize(c, s, 0, 2, new Vector2(0.1f, 0.1f), ScaleMode.Free);
        Check(s6.X >= UvBox.MinSize && s6.Y >= UvBox.MinSize, "resize: never smaller than the minimum");

        // Snapping: a right edge near the texture's middle line jumps onto it.
        var cc = new Vector2(0.4f, 0.5f);
        var ss = new Vector2(0.195f, 0.1f);
        var guides = UvBox.SnapResize(ref cc, ref ss, 0, 5, ScaleMode.Anchored, _ => new[] { 0f, 0.5f, 1f }, new Vector2(0.01f));
        Check(guides.Count == 1 && Near(cc.X + ss.X / 2, 0.5f) && Near(cc.X - ss.X / 2, 0.4f - 0.0975f), "resize: the moving edge snaps, the other stays");
        var turned = UvBox.SnapResize(ref cc, ref ss, 0.3f, 5, ScaleMode.Anchored, _ => new[] { 0.5f }, new Vector2(0.01f));
        Check(turned.Count == 0, "resize: no snapping when the layer is turned");
        Check(UvBox.Inside(new Layer { Center = c, Size = s }, c + new Vector2(0.09f, 0)), "resize: inside test");
    }

    public static void RunSymmetry()
    {
        var l = new Layer
        {
            Mode = PlacementMode.Projected, Origin = new Vector3(0.12f, 1.1f, 0.1f), Direction = Vector3.Normalize(new Vector3(-0.3f, 0, -1)),
            Up = Vector3.UnitY, WorldSize = new Vector2(0.1f, 0.06f), Rotation = 0.4f, Symmetric = true,
        };
        var m = Symmetry.Mirrored(l);
        var a = Projection.WorldCorners(l);
        var b = Projection.WorldCorners(m);
        Check(Near3(b[0], Symmetry.Reflect(a[1])) && Near3(b[1], Symmetry.Reflect(a[0])) && Near3(b[2], Symmetry.Reflect(a[3])),
              "symmetry: the copy's corners are the original's reflected");
        // The same point of the picture lands on reflected points of the skin.
        var p = l.Origin + new Vector3(0.02f, -0.01f, 0);
        var n = Vector3.Normalize(new Vector3(0.3f, 0, 1));
        var ok1 = new Projection(l).Map(default, p, n, out var st1, out _);
        var ok2 = new Projection(m).Map(default, Symmetry.Reflect(p), Symmetry.Reflect(n), out var st2, out _);
        // Map already applies the Mirror flag: the same picture point on both sides.
        Check(ok1 && ok2 && Near2(st1, st2), $"symmetry: an exact reflection ({st1} vs {st2})");
        Check(m.Id == l.Id && !m.Symmetric && m.Mirror != l.Mirror, "symmetry: same id, flipped, not expanded again");

        var img = Builders.Solid(4, 4, 255, 0, 0);
        l.Image = img;
        var flat = new Layer { Image = img, GroupKey = "g|", Symmetric = true };
        var group = new SkinGroup
        {
            Key = "g|",
            Diffuse = new SkinTexture { GamePath = "a.tex", Source = "a.tex", Role = Formats.TextureRole.Diffuse, Image = Builders.Solid(8, 8, 0, 0, 0) },
            Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "", ModelSource = "", Surfaces = new() { Builders.Quad() } } },
        };
        var jobs = TextureJob.Plan(new[] { group }, new[] { l, flat });
        Check(jobs.Count == 1 && jobs[0].Layers.Count == 3, "symmetry: a symmetric sticker is painted twice; a flat layer ignores it");
    }

    public static void RunHeightAndShine()
    {
        // A steep ramp rising to the right: the relief leans left (red below the middle), green flat.
        var ramp = new RgbaImage { Width = 32, Height = 8, Pixels = new byte[32 * 8 * 4] };
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 32; x++)
            {
                var o = (y * 32 + x) * 4;
                ramp.Pixels[o] = ramp.Pixels[o + 1] = ramp.Pixels[o + 2] = (byte)Math.Clamp((x - 14) * 64, 0, 255);
                ramp.Pixels[o + 3] = 200;
            }
        var nm = NormalMath.FromHeight(ramp);
        var px = Builders.Px(nm, 16, 4);
        Check(px[0] < 120 && Math.Abs(px[1] - 128) <= 1 && px[3] == 200, $"height: a rise to the right leans the relief left, alpha kept ({px[0]},{px[1]},{px[3]})");
        Check(ReferenceEquals(nm, NormalMath.FromHeight(ramp)), "height: made once per picture");
        var flat = NormalMath.FromHeight(Builders.Solid(8, 8, 90, 90, 90));
        Check(Builders.Px(flat, 4, 4).Take(3).SequenceEqual(new byte[] { 128, 128, 255 }), "height: an even picture is flat");

        // Painted through the baker as a normal layer: the skin's normal changes.
        var quad = new List<BakeSurface> { Builders.Quad() };
        var baseN = Builders.Solid(32, 32, 128, 128, 255);
        var layer = new Layer { Image = ramp, Kind = LayerKind.Normal, FromHeight = true, Center = new Vector2(0.5f), Size = Vector2.One };
        Check(Builders.Px(Baker.Bake(baseN, LayerKind.Normal, quad, new[] { layer }), 16, 16)[0] < 125, "height: painted as relief");

        // Shine: one channel painted towards the picture's lightness, the others kept.
        var maskTex = Builders.Solid(16, 16, 10, 20, 30, 40);
        var white = Builders.Solid(4, 4, 255, 255, 255);
        var shine = new Layer { Image = white, Kind = LayerKind.Mask, Channel = MaskChannel.Green, Center = new Vector2(0.5f), Size = Vector2.One };
        var outMask = Builders.Px(Baker.Bake(maskTex, LayerKind.Mask, quad, new[] { shine }), 8, 8);
        Check(outMask.SequenceEqual(new byte[] { 10, 255, 30, 40 }), $"shine: only the chosen channel ({string.Join(",", outMask)})");
        shine.InvertMask = true;
        shine.Channel = MaskChannel.Alpha;
        shine.Opacity = 0.5f;
        outMask = Builders.Px(Baker.Bake(maskTex, LayerKind.Mask, quad, new[] { shine }), 8, 8);
        Check(outMask[3] == 20 && outMask[1] == 20, $"shine: inverted, half opacity, alpha channel ({string.Join(",", outMask)})");

        // Layer limit: the topmost ones past it are counted.
        var many = Enumerable.Range(0, Baker.MaxLayers + 3).Select(_ => new Layer { Image = white }).ToList();
        Check(Baker.Dropped(many, LayerKind.Color) == 3 && Baker.Dropped(many, LayerKind.Normal) == 0, "limit: layers past the maximum are reported");
    }

    /// <summary>A normal map with a flat blue background is recognised, and removing it keeps the relief.</summary>
    public static void RunFlatBackground()
    {
        var flat = Builders.Solid(64, 64, 128, 128, 255);
        // A scratch in the middle: tilted normals.
        for (var y = 20; y < 44; y++)
            for (var x = 30; x < 34; x++)
            {
                var o = (y * 64 + x) * 4;
                flat.Pixels[o] = 200;
            }
        Check(NormalMath.HasFlatBackground(flat), "flat background: opaque flat blue border found");
        Check(!NormalMath.HasFlatBackground(Builders.Solid(64, 64, 128, 128, 255, 0)), "flat background: a transparent one is fine");
        Check(!NormalMath.HasFlatBackground(Builders.Solid(64, 64, 255, 255, 255)), "flat background: not a white picture");

        var l = new Layer { Kind = LayerKind.Normal, RemoveColor = true, KeyColor = NormalMath.FlatColor, KeyTolerance = NormalMath.FlatTolerance };
        var adjust = new Adjust(l);
        var bg = adjust.Alpha(new System.Numerics.Vector2(0.5f), new System.Numerics.Vector4(128 / 255f, 128 / 255f, 1f, 1f));
        // A gentle slope (about 15°): red 128 + 33.
        var slope = adjust.Alpha(new System.Numerics.Vector2(0.5f), new System.Numerics.Vector4(161 / 255f, 128 / 255f, 0.97f, 1f));
        Check(bg < 0.01f, $"flat background: the flat blue goes ({bg:F3})");
        Check(slope > 0.9f, $"flat background: a gentle slope stays ({slope:F3})");
    }

    /// <summary>"Raised ink": a tattoo's ink becomes relief at its edges only, follows the layer, and skips a removed background.</summary>
    public static void RunInkRelief()
    {
        // A dark ink disc on transparency, and the same disc on a white background.
        RgbaImage Disc(bool whiteBackground)
        {
            var img = Builders.Solid(64, 64, 255, 255, 255, whiteBackground ? (byte)255 : (byte)0);
            for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                    if ((x - 32) * (x - 32) + (y - 32) * (y - 32) <= 16 * 16)
                    {
                        var o = (y * 64 + x) * 4;
                        img.Pixels[o] = img.Pixels[o + 1] = img.Pixels[o + 2] = 20;
                        img.Pixels[o + 3] = 255;
                    }
            return img;
        }
        var disc = Disc(false);
        var ink = NormalMath.FromInk(disc);
        var centre = Builders.Px(ink, 32, 32);
        var right = Builders.Px(ink, 48, 32);
        var bottom = Builders.Px(ink, 32, 48);
        var corner = Builders.Px(ink, 2, 2);
        Check(centre[3] < 10 && corner[3] < 10, $"ink relief: the flat inside and the background are left alone ({centre[3]}, {corner[3]})");
        Check(right[3] > 200 && right[0] > 150 && Math.Abs(right[1] - 128) < 8, $"ink relief: the right edge faces right ({string.Join(",", right)})");
        Check(bottom[3] > 200 && bottom[1] > 150, $"ink relief: the bottom edge faces down, green down like the game ({string.Join(",", bottom)})");
        Check(ReferenceEquals(ink, NormalMath.FromInk(disc)), "ink relief: made once per picture");

        var keyed = NormalMath.FromInk(Disc(true), Vector3.One, 0.15f);
        Check(Builders.Px(keyed, 2, 2)[3] < 10 && Builders.Px(keyed, 48, 32)[3] > 200, "ink relief: a removed white background is not raised");

        // Planned with its tattoo: a relief copy (same id) on the normal map, only while InkRelief is on.
        var tattoo = new Layer { Image = disc, Kind = LayerKind.Color, Center = new Vector2(0.5f), Size = Vector2.One };
        Check(TextureJob.WithInkRelief(new[] { tattoo }).Count() == 1, "ink relief: off by default");
        tattoo.InkRelief = 0.8f;
        var planned = TextureJob.WithInkRelief(new[] { tattoo }).ToList();
        Check(planned.Count == 2 && planned[1] is { Kind: LayerKind.Normal, FromInk: true, Strength: 0.8f } && planned[1].Id == tattoo.Id && tattoo.Kind == LayerKind.Color,
              "ink relief: a relief copy follows the tattoo, the tattoo is unchanged");

        // Baked: the normal map changes at the ink's edge, not inside it.
        var quad = new List<BakeSurface> { Builders.Quad() };
        var baked = Baker.Bake(Builders.Solid(64, 64, 128, 128, 255), LayerKind.Normal, quad, planned);
        var edge = Builders.Px(baked, 48, 32);
        var inside = Builders.Px(baked, 32, 32);
        Check(edge[0] > 140 && Math.Abs(inside[0] - 128) <= 2 && Math.Abs(inside[1] - 128) <= 2,
              $"ink relief: painted at the edge ({edge[0]}), the inside stays flat ({inside[0]},{inside[1]})");

        // Sunk: the same edge faces the other way.
        var sunk = Builders.Px(NormalMath.FromInk(disc, sinks: true), 48, 32);
        Check(sunk[3] > 200 && sunk[0] < 105, $"ink relief: sunk, the right edge faces left ({string.Join(",", sunk)})");

        // Whole picture: a wound, a dark cut across an opaque skin-coloured picture. Edges would see one flat plateau;
        // detail follows the cut, and with "dark parts sink" its sides face into it.
        var wound = Builders.Solid(64, 64, 220, 170, 150);
        for (var y = 10; y < 54; y++)
            for (var x = 30; x < 34; x++)
            {
                var o = (y * 64 + x) * 4;
                wound.Pixels[o] = 60;
                wound.Pixels[o + 1] = wound.Pixels[o + 2] = 20;
            }
        var flatEdges = Builders.Px(NormalMath.FromInk(wound), 27, 32);
        var cut = NormalMath.FromInk(wound, source: ReliefSource.Detail, sinks: true);
        var leftSide = Builders.Px(cut, 29, 32);
        var rightSide = Builders.Px(cut, 34, 32);
        var away = Builders.Px(cut, 10, 32);
        Check(flatEdges[3] < 40, $"whole picture: edges mode sees no cut inside an opaque picture ({flatEdges[3]})");
        Check(leftSide[3] > 200 && leftSide[0] > 131 && rightSide[3] > 200 && rightSide[0] < 125 && away[3] < 10,
              $"whole picture: the cut's sides face into it, the rest untouched ({leftSide[0]}/{leftSide[3]}, {rightSide[0]}/{rightSide[3]}, {away[3]})");

        // The slider's range: its low end barely tilts the edge, its high end tilts it far more than 1.
        byte EdgeAt(float height)
        {
            tattoo.InkRelief = height;
            return Builders.Px(Baker.Bake(Builders.Solid(64, 64, 128, 128, 255), LayerKind.Normal, quad, TextureJob.WithInkRelief(new[] { tattoo }).ToList()), 48, 32)[0];
        }
        var low = EdgeAt(Layer.InkReliefMin);
        var one = EdgeAt(1f);
        var high = EdgeAt(Layer.InkReliefMax);
        Check(low <= 131 && high > one + 30, $"ink relief: range from barely there ({low}) to deep ({one} at 1, {high} at the top)");
    }
}

