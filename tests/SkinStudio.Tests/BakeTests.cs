using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class BakeTests
{
    private static Layer Uv(RgbaImage img, Vector2 center, Vector2 size, LayerKind kind = LayerKind.Color) =>
        new() { Image = img, Kind = kind, Center = center, Size = size, GroupKey = "g" };

    public static void RunColor()
    {
        var gray = Builders.Solid(64, 64, 100, 100, 100);
        var red = Builders.Solid(4, 4, 255, 0, 0);
        var quad = new List<BakeSurface> { Builders.Quad() };

        var outImg = Baker.Bake(gray, LayerKind.Color, quad, new[] { Uv(red, new Vector2(0.5f), new Vector2(0.5f)) });
        Check(Builders.Px(outImg, 32, 32).Take(3).SequenceEqual(new byte[] { 255, 0, 0 }), "colour: painted in the middle");
        Check(Builders.Px(outImg, 2, 2)[0] == 100, "colour: untouched outside the picture");
        Check(Builders.Px(outImg, 32, 32)[3] == 255, "colour: alpha of the skin texture kept");
        Check(gray.Pixels[32 * 64 * 4 + 32 * 4] == 100, "colour: the base texture is not changed");

        // Half-transparent layer over the diagonal shared by both triangles: blended exactly once everywhere.
        var half = Builders.Solid(4, 4, 200, 200, 200, 128);
        outImg = Baker.Bake(gray, LayerKind.Color, quad, new[] { Uv(half, new Vector2(0.5f), new Vector2(1f)) });
        var values = new HashSet<byte>();
        for (var y = 0; y < 64; y++) for (var x = 0; x < 64; x++) values.Add(outImg.Pixels[(y * 64 + x) * 4]);
        Check(values.Count == 1, $"colour: every texel blended once (values: {string.Join(",", values)})");

        // Multiply keeps the shading: white does nothing, black ink makes it black.
        var white = Builders.Solid(4, 4, 255, 255, 255);
        var mul = Uv(white, new Vector2(0.5f), new Vector2(1f));
        mul.Blend = BlendMode.Multiply;
        Check(Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { mul }), 10, 10)[0] == 100, "colour: multiply by white keeps the skin");

        // Opacity and tint
        var tinted = Uv(white, new Vector2(0.5f), new Vector2(1f));
        tinted.Tint = new Vector4(0, 0, 1, 1);
        tinted.Opacity = 0.5f;
        var px = Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { tinted }), 10, 10);
        Check(px[0] == 50 && px[2] == 178, $"colour: tint and opacity ({px[0]},{px[2]})");

        // One colour: the tint replaces the picture's own colours (dark ink turns pure red), its shape is kept.
        var ink = Builders.Solid(4, 4, 30, 25, 25);
        var multiplied = Uv(ink, new Vector2(0.5f), new Vector2(1f));
        multiplied.Tint = new Vector4(1, 0, 0, 1);
        var mpx = Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { multiplied }), 10, 10);
        var recoloured = Uv(ink, new Vector2(0.5f), new Vector2(1f));
        recoloured.Tint = new Vector4(1, 0, 0, 1);
        recoloured.TintMode = TintMode.Replace;
        var rpx = Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { recoloured }), 10, 10);
        Check(mpx[0] == 30 && rpx[0] == 255 && rpx[1] == 0 && rpx[2] == 0, $"colour: a red tint barely shows on dark ink, “one colour” paints it pure red ({mpx[0]} → {rpx[0]},{rpx[1]},{rpx[2]})");
        recoloured.Tint = new Vector4(0, 0, 0, 1);
        Check(Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { recoloured }), 10, 10)[0] == 0, "colour: “one colour” black is pure black");

        // Solidity: a faint stroke becomes nearly solid; clear stays clear.
        var faint = Builders.Solid(4, 4, 0, 0, 0, 64);
        var solid = Uv(faint, new Vector2(0.5f), new Vector2(1f));
        var before = Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { solid }), 10, 10)[0];
        solid.Solidity = 6f;
        var after = Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { solid }), 10, 10)[0];
        Check(before > 70 && after < 25 && Math.Abs(Layer.Solidify(0f, 8f)) < 1e-6f && Math.Abs(Layer.Solidify(1f, 8f) - 1f) < 1e-6f,
              $"colour: solidity turns a faint stroke solid ({before} → {after}), clear stays clear");

        // Hidden and other-kind layers do nothing.
        var hidden = Uv(red, new Vector2(0.5f), new Vector2(1f));
        hidden.Visible = false;
        Check(Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { hidden, Uv(red, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal) }), 32, 32)[0] == 100,
              "colour: hidden and normal-map layers skipped");

        // Only texels of the mesh (plus a thin rim) are painted: a triangle covering the top-left half.
        var tri = new BakeSurface
        {
            Positions = new[] { Vector3.Zero, Vector3.UnitX, -Vector3.UnitY },
            Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
            Uvs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1) },
            Indices = new[] { 0, 1, 2 },
        };
        outImg = Baker.Bake(gray, LayerKind.Color, new[] { tri }, new[] { Uv(red, new Vector2(0.5f), new Vector2(1f)) });
        Check(Builders.Px(outImg, 10, 10)[0] == 255, "rim: inside the triangle");
        Check(Builders.Px(outImg, 32, 32)[0] == 255, "rim: texel just past the edge is painted");
        Check(Builders.Px(outImg, 40, 40)[0] == 100, "rim: far outside the triangle is not");
        var reached = new HashSet<Guid>();
        var onSkin = Uv(red, new Vector2(0.2f), new Vector2(0.1f));
        var offSkin = Uv(red, new Vector2(0.85f), new Vector2(0.1f));
        Baker.Bake(gray, LayerKind.Color, new[] { tri }, new[] { onSkin, offSkin }, reached);
        Check(reached.Contains(onSkin.Id) && !reached.Contains(offSkin.Id), "reach: a layer where the mesh has no surface is reported");

        // Texture coordinates outside 0–1 wrap like the game's sampler.
        outImg = Baker.Bake(gray, LayerKind.Color, new List<BakeSurface> { Builders.Quad(0, -1) }, new[] { Uv(red, new Vector2(0.5f), new Vector2(0.5f)) });
        Check(Builders.Px(outImg, 32, 32)[0] == 255 && Builders.Px(outImg, 2, 2)[0] == 100, "wrap: v in -1..0 paints like 0..1");

        // Same picture projected in 3D on the front-facing quad lands in the same place.
        var proj = new Layer
        {
            Image = red, Mode = PlacementMode.Projected, Origin = new Vector3(0.5f, -0.5f, 0), Direction = -Vector3.UnitZ, Up = Vector3.UnitY,
            WorldSize = new Vector2(0.5f, 0.5f), Depth = 0.1f,
        };
        outImg = Baker.Bake(gray, LayerKind.Color, quad, new[] { proj });
        Check(Builders.Px(outImg, 32, 32)[0] == 255 && Builders.Px(outImg, 4, 4)[0] == 100, "3D: projected onto the quad");
        proj.Direction = Vector3.UnitZ; // from behind: the quad faces away
        Check(Builders.Px(Baker.Bake(gray, LayerKind.Color, quad, new[] { proj }), 32, 32)[0] == 100, "3D: not painted through the back");
    }

    public static void RunNormal()
    {
        var flat = Builders.Solid(32, 32, 128, 128, 255);
        var quad = new List<BakeSurface> { Builders.Quad() };
        var flatPic = Builders.Solid(4, 4, 128, 128, 255);
        var outImg = Baker.Bake(flat, LayerKind.Normal, quad, new[] { Uv(flatPic, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal) });
        var px = Builders.Px(outImg, 16, 16);
        Check(Math.Abs(px[0] - 128) <= 1 && Math.Abs(px[1] - 128) <= 1, "normal: a flat map changes nothing");
        Check(px[2] == 255, "normal: blue and alpha of the skin's normal map kept");

        // A picture tilted to the right (+x): the skin tilts to +u.
        var right = Builders.Solid(4, 4, 218, 128, 255); // x ≈ 0.71
        outImg = Baker.Bake(flat, LayerKind.Normal, quad, new[] { Uv(right, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal) });
        px = Builders.Px(outImg, 16, 16);
        Check(px[0] > 200 && Math.Abs(px[1] - 128) <= 1, $"normal: tilt copied ({px[0]},{px[1]})");

        // Rotated 90°: the tilt goes along +v.
        var rotated = Uv(right, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal);
        rotated.Rotation = MathF.PI / 2;
        px = Builders.Px(Baker.Bake(flat, LayerKind.Normal, quad, new[] { rotated }), 16, 16);
        Check(Math.Abs(px[0] - 128) <= 1 && px[1] > 200, $"normal: tilt turned with the picture ({px[0]},{px[1]})");

        // Strength 0 = flat; OpenGL flips green.
        var weak = Uv(right, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal);
        weak.Strength = 0;
        px = Builders.Px(Baker.Bake(flat, LayerKind.Normal, quad, new[] { weak }), 16, 16);
        Check(Math.Abs(px[0] - 128) <= 1, "normal: strength 0 is flat");
        var up = Builders.Solid(4, 4, 128, 218, 255);
        var gl = Uv(up, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal);
        gl.OpenGlNormal = true;
        px = Builders.Px(Baker.Bake(flat, LayerKind.Normal, quad, new[] { gl }), 16, 16);
        Check(px[1] < 60, $"normal: OpenGL green flipped ({px[1]})");

        // Detail on top of the skin's own relief (RNM): a tilted base + a flat detail stays the base.
        var tiltedBase = Builders.Solid(32, 32, 160, 128, 255);
        px = Builders.Px(Baker.Bake(tiltedBase, LayerKind.Normal, quad, new[] { Uv(flatPic, new Vector2(0.5f), new Vector2(1f), LayerKind.Normal) }), 16, 16);
        Check(Math.Abs(px[0] - 160) <= 1, "normal: the skin's relief stays under a flat detail");
        var rnm = NormalMath.Rnm(Vector3.UnitZ, Vector3.Normalize(new Vector3(0.3f, -0.2f, 1)));
        Check(Near(rnm.X, Vector3.Normalize(new Vector3(0.3f, -0.2f, 1)).X), "normal: RNM over a flat base is the detail");

        // 3D projection: picture "right" = +x world = +u on the quad.
        var proj = new Layer
        {
            Image = right, Kind = LayerKind.Normal, Mode = PlacementMode.Projected, Origin = new Vector3(0.5f, -0.5f, 0),
            Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(1, 1), Depth = 0.1f,
        };
        px = Builders.Px(Baker.Bake(flat, LayerKind.Normal, quad, new[] { proj }), 16, 16);
        Check(px[0] > 200 && Math.Abs(px[1] - 128) <= 2, $"normal 3D: tilt along +u ({px[0]},{px[1]})");
        var downPic = Builders.Solid(4, 4, 128, 218, 255);
        proj.Image = downPic;
        px = Builders.Px(Baker.Bake(flat, LayerKind.Normal, quad, new[] { proj }), 16, 16);
        Check(px[1] > 200, $"normal 3D: picture down = +v ({px[1]})");
    }
}
