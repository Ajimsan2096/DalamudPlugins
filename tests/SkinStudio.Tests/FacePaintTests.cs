using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

internal static class FacePaintTests
{
    private const string Decal = "chara/common/texture/decal_face/_decal_5.tex";

    private static SkinGroup Face()
    {
        BakeSurface Half(bool right) => new()
        {
            Positions = right
                ? new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, -1, 0), new Vector3(0, -1, 0) }
                : new[] { new Vector3(0, 0, 0), new Vector3(-1, 0, 0), new Vector3(-1, -1, 0), new Vector3(0, -1, 0) },
            Normals = Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            Uvs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
            Uvs2 = right
                ? new[] { new Vector2(0.5f, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0.5f, 1) }
                : new[] { new Vector2(0.5f, 0), new Vector2(0, 0), new Vector2(0, 1), new Vector2(0.5f, 1) },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
        };
        return new SkinGroup
        {
            Key = "face",
            Diffuse = new SkinTexture { GamePath = "face.tex", Source = "face.tex", Role = Formats.TextureRole.Diffuse, Image = Builders.Solid(16, 16, 200, 150, 120) },
            Parts = new() { new SkinPart { Slot = BodySlot.Face, ModelGamePath = "face.mdl", ModelSource = "face.mdl", Surfaces = new() { Half(false), Half(true) } } },
        };
    }

    public static void Run()
    {
        var loaded = new Dictionary<string, string> { ["chara/common/texture/decal_face/_decal_7.tex"] = @"C:\mods\paint.tex" };
        Check(FacePaintSkin.GamePath(Decal, loaded, null) == Decal, "face paint: a game path stays");
        Check(FacePaintSkin.GamePath(@"|abc|C:\mods\paint.tex", loaded, 3) == "chara/common/texture/decal_face/_decal_7.tex", "face paint: a mod's file is found back by its path");
        Check(FacePaintSkin.GamePath(@"|abc|D:\other.tex", loaded, 3) == FacePaintSkin.GamePathOf(3), "face paint: else the chosen number's path");
        Check(FacePaintSkin.GamePath(null, loaded, 0) == null, "face paint: none chosen, none");

        var alphaOnly = Builders.Solid(8, 8, 0, 0, 0, 0);
        alphaOnly.Pixels[3] = 255;
        var canvas = FacePaintSkin.Canvas(alphaOnly);
        Check(canvas.Pixels[0] == 255 && canvas.Pixels[3] == 255 && canvas.Pixels[7] == 0, "face paint: an alpha-only paint is white where it shows");

        var sent = FacePaintSkin.ForGame(canvas);
        Check(sent.Pixels.Take(4).All(b => b == 255) && sent.Pixels.Skip(4).All(b => b == 0) && canvas.Pixels[4] == 255,
              "face paint: the game gets nothing in any channel where there is no paint, and the canvas stays as it was");
        var soft = FacePaintSkin.ForGame(Builders.Solid(2, 2, 0, 255, 0, 128));
        Check(Builders.Px(soft, 0, 0) is [128, 128, 128, 128], "face paint: any colour, green too, is sent as shape, as soft as it is painted");

        var face = Face();
        var skin = FacePaintSkin.Build(face, Decal, Decal, Builders.Solid(16, 16, 255, 255, 255, 0), null)!;
        Check(skin != null && skin.Diffuse!.Overlay && skin.Normal == null && skin.Surfaces.First().Uvs[1] == new Vector2(0, 0),
              "face paint: a skin on the face paint coordinates, colour only");
        var flipped = FacePaintSkin.Build(face, Decal, Decal, Builders.Solid(16, 16, 255, 255, 255, 0),
                                          new CharacterColors { FacePaintScaleU = -1, FacePaintOffsetU = 1 })!;
        Check(flipped.Surfaces.First().Uvs[1] == new Vector2(1, 0), "face paint: flipped paint, flipped coordinates");

        var red = Builders.Solid(4, 4, 255, 0, 0);
        Layer Sticker(bool oneSide) => new()
        {
            Image = red, Mode = PlacementMode.Projected, Origin = new Vector3(0.5f, -0.5f, 0.5f), Direction = -Vector3.UnitZ,
            WorldSize = new Vector2(0.6f, 0.6f), Depth = 1, Reach = SkinReach.Face, OneSide = oneSide,
        };
        var groups = new[] { face, skin! };
        string Painted(Layer l) => string.Join(",", TextureJob.Plan(groups, new[] { l }).Select(j => j.Texture.GamePath).OrderBy(s => s));
        Check(Painted(Sticker(false)) == "face.tex", "face paint: a sticker on the face paints the face's texture");
        Check(Painted(Sticker(true)) == Decal, "face paint: only this side paints the face paint, not the face");
        var job = TextureJob.Plan(groups, new[] { Sticker(true) }).Single();
        var baked = job.Bake(new BakeOptions(), default);
        int w = baked.Width, h = baked.Height;
        var right = Builders.Px(baked, w * 3 / 4, h / 2);
        var left = Builders.Px(baked, w / 4, h / 2);
        Check(right[0] == 255 && right[1] == 0 && right[3] == 255, $"face paint: the right side gets the sticker, colour and alpha ({string.Join(" ", right)})");
        Check(left[3] == 0, $"face paint: the left side stays clear ({string.Join(" ", left)})");

        var paint = new Layer
        {
            Image = Builders.Solid(16, 16, 0, 0, 255, 128), Mode = PlacementMode.Uv, GroupKey = skin!.Key, Painted = true,
            Center = new Vector2(0.5f), Size = Vector2.One,
        };
        var flat = TextureJob.Plan(groups, new[] { paint }).Single().Bake(new BakeOptions(), default);
        var px = Builders.Px(flat, flat.Width / 4, flat.Height / 2);
        Check(px[2] == 255 && px[3] is >= 126 and <= 130, $"face paint: a flat layer paints colour and alpha ({string.Join(" ", px)})");

        var waiting = new Layer { Mode = PlacementMode.Uv, GroupKey = skin.Key };
        SkinRemap.Apply(null, new[] { face }, new[] { waiting });
        Check(waiting.GroupKey == skin.Key, "face paint: without a face paint its layers stay where they were");
        var other = FacePaintSkin.Build(face, FacePaintSkin.GamePathOf(9), "x", Builders.Solid(4, 4, 255, 255, 255, 0), null)!;
        SkinRemap.Apply(null, new[] { face, other }, new[] { waiting });
        Check(!waiting.CheckPlace, "face paint: every face paint is laid out the same, so there is nothing to look at");
        Check(waiting.GroupKey == other.Key, "face paint: with another face paint they go there");
        var lost = new Layer { Mode = PlacementMode.Uv, GroupKey = "gone" };
        SkinRemap.Apply(null, new[] { face, other }, new[] { lost });
        Check(lost.GroupKey == "gone" && !lost.CheckPlace, "face paint: other layers never go onto the face paint");
    }
}
