using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Your character's look in 3D: eyes, hair, piercings, skin tone, lips and face paint.</summary>
public static class LookTests
{
    private sealed class Files : IGameFiles
    {
        public Dictionary<string, string> LoadedMap { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> Data { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> Loaded => LoadedMap;
        public string Resolve(string gamePath) => gamePath;
        public byte[]? Read(string source) => Data.TryGetValue(source, out var b) ? b : null;
    }

    private static bool Near(byte a, int b, int tol = 3) => Math.Abs(a - b) <= tol;

    private static RgbaImage Image(int w, int h, Func<int, int, (byte, byte, byte, byte)> f)
    {
        var img = Builders.Solid(w, h, 0, 0, 0);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (r, g, b, a) = f(x, y);
                var o = (y * w + x) * 4;
                (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]) = (r, g, b, a);
            }
        return img;
    }

    public static void Run()
    {
        RunColours();
        RunSkin();
        RunFacePaint();
        RunTable();
        RunRender();
        RunLoad();
    }

    private static void RunColours()
    {
        var c = new CharacterColors { LeftEye = new Vector3(0, 0, 1), RightEye = new Vector3(1, 0, 0), Hair = new Vector3(0.5f, 0, 0), Highlight = new Vector3(0, 0.5f, 0),
                                      Feature = new Vector3(0, 0, 0.5f), Highlights = true };
        Check(CharacterLook.ToSrgb(CharacterLook.ToLinear(200)) == 200 && CharacterLook.ToSrgb(0.5f) == 188, "colours: sRGB and linear go both ways");

        // Eyes: the diffuse (white) takes the eye colour where the mask's blue says (left half), stays white elsewhere.
        var iris = new LookMaterial
        {
            Shader = "iris.shpk", Diffuse = Builders.Solid(4, 4, 255, 255, 255),
            Mask = Image(4, 4, (x, _) => (0, 0, x < 2 ? (byte)255 : (byte)0, 255)),
        };
        var left = CharacterLook.Albedo(iris, c, EyeSide.Left);
        var right = CharacterLook.Albedo(iris, c, EyeSide.Right);
        Check(Builders.Px(left, 0, 0) is [0, 0, 255, 255] && Builders.Px(left, 3, 0) is [255, 255, 255, 255], "eyes: the eye colour only inside the iris");
        Check(Builders.Px(right, 0, 0) is [255, 0, 0, 255], "eyes: each eye its own colour");

        // Hair: hair colour, highlights where the normal's blue says, cut out where the normal's alpha is low.
        var hair = new LookMaterial
        {
            Shader = "hair.shpk", Normal = Image(4, 1, (x, _) => (128, 128, x == 1 ? (byte)255 : (byte)0, x == 3 ? (byte)0 : (byte)255)),
        };
        var h = CharacterLook.Albedo(hair, c);
        Check(Builders.Px(h, 0, 0) is [188, 0, 0, 255] && Builders.Px(h, 1, 0) is [0, 188, 0, 255] && Builders.Px(h, 3, 0)[3] == 0,
              $"hair: colour, highlights and cut-out ({string.Join(",", Builders.Px(h, 0, 0))} / {string.Join(",", Builders.Px(h, 1, 0))})");
        var plain = CharacterLook.Albedo(hair, c with { Highlights = false });
        Check(Builders.Px(plain, 1, 0) is [188, 0, 0, 255], "hair: no highlights when they are off");
        var brows = CharacterLook.Albedo(new LookMaterial { Shader = "hair.shpk", Normal = hair.Normal, OnFace = true }, c);
        Check(Builders.Px(brows, 1, 0) is [0, 0, 188, 255], "face hair: the race feature colour where the normal's blue says");
    }

    private static void RunSkin()
    {
        var c = new CharacterColors { Skin = new Vector3(1, 0.25f, 0.25f), Lips = new Vector3(0, 0, 1), LipOpacity = 1 };
        var color = Builders.Solid(2, 1, 255, 255, 255);
        // Left texel: full skin influence, not lips; right: no influence, lips.
        var normal = Image(2, 1, (x, _) => (128, 128, x == 0 ? (byte)255 : (byte)0, x == 0 ? (byte)0 : (byte)255));
        var body = CharacterLook.Skin(color, normal, c, false);
        Check(Builders.Px(body, 0, 0) is [255, 137, 137, 255] && Builders.Px(body, 1, 0) is [255, 255, 255, 255],
              $"skin: tinted by the skin colour where the normal's blue says ({string.Join(",", Builders.Px(body, 0, 0))})");
        var face = CharacterLook.Skin(color, normal, c, true);
        Check(Builders.Px(face, 1, 0) is [0, 0, 255, 255] && Builders.Px(face, 0, 0) is [255, 137, 137, 255], "face: lips where the normal's alpha says");
        var bare = CharacterLook.Skin(color, normal, c with { LipOpacity = 0 }, true);
        Check(Builders.Px(bare, 1, 0) is [255, 255, 255, 255], "face: no lip colour without lipstick");
        Check(Builders.Px(color, 0, 0) is [255, 255, 255, 255], "skin: the texture itself is not changed");
    }

    private static void RunFacePaint()
    {
        // The face covers the whole texture; its second coordinates put the paint's left half on the face's right.
        var surface = Builders.Quad();
        var face = new BakeSurface
        {
            Positions = surface.Positions, Normals = surface.Normals, Uvs = surface.Uvs, Indices = surface.Indices,
            Uvs2 = surface.Uvs.Select(u => new Vector2(u.X * 0.5f, u.Y)).ToArray(),
        };
        var paint = Image(8, 8, (x, _) => (255, 255, 255, x < 4 ? (byte)255 : (byte)0));
        var c = new CharacterColors { FacePaint = new Vector4(1, 0, 0, 1) };
        var color = Builders.Solid(8, 8, 128, 128, 128);
        var painted = CharacterLook.Skin(color, null, c, true, paint, new[] { face });
        Check(Builders.Px(painted, 1, 4) is [255, 0, 0, 255] && Builders.Px(painted, 6, 4) is [255, 0, 0, 255],
              $"face paint: laid by the second coordinates, in its colour ({string.Join(",", Builders.Px(painted, 6, 4))})");
        // Flipped paint (u × −1 + 1): the right half of the paint (transparent) now covers the face.
        var flipped = CharacterLook.Skin(color, null, c with { FacePaintScaleU = -1, FacePaintOffsetU = 1 }, true, paint, new[] { face });
        Check(Builders.Px(flipped, 4, 4) is [128, 128, 128, 255], "face paint: flipped by the game's offset and scale");
        // A paint texture with no alpha (one channel): the shape is its red, not the whole face.
        var opaque = Image(8, 8, (x, _) => (x < 4 ? (byte)255 : (byte)0, x < 4 ? (byte)255 : (byte)0, x < 4 ? (byte)255 : (byte)0, 255));
        var (shape, fromRed) = CharacterLook.FacePaintShape(opaque);
        var fromShape = CharacterLook.Skin(color, null, c, true, shape, new[] { face });
        Check(fromRed && Builders.Px(fromShape, 1, 4) is [255, 0, 0, 255] && Builders.Px(CharacterLook.Skin(color, null, c with { FacePaintScaleU = -1, FacePaintOffsetU = 1 }, true, shape, new[] { face }), 4, 4) is [128, 128, 128, 255],
              "face paint: an opaque texture's shape is in its red channel");
        Check(!CharacterLook.FacePaintShape(paint).FromRed, "face paint: a texture with alpha keeps it as the shape");
        // Lips: a mask over a small part of the face is lips; over most of it, it is not.
        var lipNormal = Image(8, 8, (x, y) => (128, 128, 255, x < 2 && y < 1 ? (byte)255 : (byte)0));
        var allNormal = Builders.Solid(8, 8, 128, 128, 255, 255);
        Check(CharacterLook.LipCoverage(lipNormal, new[] { face }) < CharacterLook.MaxLipCoverage && CharacterLook.LipCoverage(allNormal, new[] { face }) > 0.9f,
              "lips: how much of the face the lip mask covers");
        var off = CharacterLook.Skin(color, null, c, false, paint, new[] { face });
        Check(Builders.Px(off, 1, 4) is [128, 128, 128, 255], "face paint: only on the face");
    }

    private static void RunTable()
    {
        // A Dawntrail colour table: row 2 red, row 3 blue; the index picks pair 1 and goes half way.
        var set = new byte[2048];
        void Row(int r, float red, float green, float blue)
        {
            BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)red)).CopyTo(set, r * 64);
            BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)green)).CopyTo(set, r * 64 + 2);
            BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)blue)).CopyTo(set, r * 64 + 4);
        }
        Row(2, 1, 0, 0);
        Row(3, 0, 0, 1);
        var mtrl = MtrlReader.Read(Builders.Mtrl("character.shpk", set, ("x_id.tex", MtrlReader.SamplerIndex, false), ("x_mask.tex", MtrlReader.SamplerMask, false)));
        Check(mtrl.RowColors.Length == 32 && mtrl.RowColors[2] == new Vector3(1, 0, 0) && mtrl.RowColors[3] == new Vector3(0, 0, 1),
              "materials: the colour table's row colours are read");
        Check(mtrl.Textures.Any(t => t.Role == TextureRole.Index), "materials: the index texture is known");
        var piercing = new LookMaterial
        {
            Shader = "character.shpk", Rows = mtrl.RowColors,
            Index = Image(2, 1, (x, _) => (17, x == 0 ? (byte)0 : (byte)255, 0, 255)),
        };
        var a = CharacterLook.Albedo(piercing, CharacterColors.Neutral);
        Check(Builders.Px(a, 0, 0) is [255, 0, 0, 255] && Builders.Px(a, 1, 0) is [0, 0, 255, 255], "piercings and gear: coloured by their colour table rows");
        Check(a.Width == 2, "piercings: sized by their largest texture");
    }

    private static void RunRender()
    {
        // The skin square, and hair in front of half of it: the hair hides it but can't be picked.
        var skin = Builders.Quad();
        var hairQuad = Builders.Quad();
        var hair = new BakeSurface
        {
            Positions = hairQuad.Positions.Select(p => new Vector3(p.X * 0.5f, p.Y, 0.1f)).ToArray(),
            Normals = hairQuad.Normals, Uvs = hairQuad.Uvs, Indices = hairQuad.Indices,
        };
        var scene = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)new[] { skin }, 0) }, new[] { ((IEnumerable<BakeSurface>)new[] { hair }, 1) });
        Check(scene.Meshes.Count == 2 && !scene.Meshes[1].Pickable && scene.Max.Z < 0.05f, "3D: what is around the skin is drawn, not picked, and not in the bounds");
        var cam = OrbitCamera.Fit(scene.Min, scene.Max);
        var colors = new List<RgbaImage?> { Builders.Solid(4, 4, 200, 200, 200), Builders.Solid(4, 4, 0, 0, 255) };
        var normals = new List<RgbaImage?> { null, null };
        var f = SoftRenderer.Render(scene, colors, normals, false, cam, 64, 64);
        var onScreen = cam.ToScreen(new Vector3(0.25f, -0.5f, 0.1f), 64, 64, out var hp, out _);
        onScreen &= cam.ToScreen(new Vector3(0.75f, -0.5f, 0), 64, 64, out var sp, out _);
        Check(onScreen, "3D: points on screen");
        int Ho(Vector2 p) => ((int)p.Y * 64 + (int)p.X);
        Check(!f.Hit[Ho(hp)] && f.Rgba[Ho(hp) * 4 + 2] > f.Rgba[Ho(hp) * 4], "3D: the hair hides the skin and is not picked");
        Check(f.Hit[Ho(sp)], "3D: the skin beside it is picked");
        // A cut-out hair texture: the skin shows (and is picked) through it.
        colors[1] = Builders.Solid(4, 4, 0, 0, 255, 0);
        var cut = SoftRenderer.Render(scene, colors, normals, false, cam, 64, 64);
        Check(cut.Hit[Ho(hp)], "3D: through the hair's cut-outs the skin shows and is picked");
    }

    private static void RunLoad()
    {
        const string face = "chara/human/c1801/obj/face/f0001";
        const string hairDir = "chara/human/c1801/obj/hair/h0101";
        var f = new Files();
        // A face model drawn only with the eye shader: both eyes, one on each side.
        var pos = new[] { new Vector3(0.03f, 0, 0), new Vector3(0.04f, 0, 0), new Vector3(0.03f, 0.01f, 0), new Vector3(-0.03f, 0, 0), new Vector3(-0.04f, 0, 0), new Vector3(-0.03f, 0.01f, 0) };
        var nrm = Enumerable.Repeat(Vector3.UnitZ, 6).ToArray();
        var uv = new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.Zero, Vector2.UnitX, Vector2.UnitY };
        f.LoadedMap[$"{face}/model/c1801f0001_fac.mdl"] = $"{face}/model/c1801f0001_fac.mdl";
        f.Data[$"{face}/model/c1801f0001_fac.mdl"] = Builders.Mdl(pos, nrm, uv, new ushort[] { 0, 1, 2, 3, 4, 5 }, "/mt_c1801f0001_iri_a.mtrl", uv2: uv);
        f.Data[$"{face}/material/mt_c1801f0001_iri_a.mtrl"] = Builders.Mtrl("iris.shpk",
            ($"{face}/texture/c1801f0001_iri_base.tex", MtrlReader.SamplerDiffuse, false), ($"{face}/texture/c1801f0001_iri_mask.tex", MtrlReader.SamplerMask, false));
        foreach (var t in new[] { "base", "mask" })
            f.Data[$"{face}/texture/c1801f0001_iri_{t}.tex"] = TexWriter.ToBytes(Builders.Solid(4, 4, 255, 255, 255));
        // Hair, and its shadow material (left out).
        f.LoadedMap[$"{hairDir}/model/c1801h0101_hir.mdl"] = $"{hairDir}/model/c1801h0101_hir.mdl";
        f.Data[$"{hairDir}/model/c1801h0101_hir.mdl"] = Builders.Mdl(pos[..3], nrm[..3], uv[..3], new ushort[] { 0, 1, 2 }, $"{hairDir}/material/v0001/mt_c1801h0101_hir_a.mtrl");
        f.Data[$"{hairDir}/material/v0001/mt_c1801h0101_hir_a.mtrl"] = Builders.Mtrl("hair.shpk", ($"{hairDir}/texture/c1801h0101_hir_norm.tex", MtrlReader.SamplerNormal, false));
        f.Data[$"{hairDir}/texture/c1801h0101_hir_norm.tex"] = TexWriter.ToBytes(Builders.Solid(4, 4, 128, 128, 0));

        var look = new List<LookPart>();
        var details = new List<string>();
        var groups = BodyLoader.Load(f, new List<string>(), details, null, look);
        Check(groups.Count == 0, "look: the eyes are not a skin to paint");
        var eyes = look.Where(l => l.Source == LookSource.Face).ToList();
        Check(eyes.Count == 2 && eyes.Any(e => e.Side == EyeSide.Left && e.Surfaces.Single().Positions[e.Surfaces.Single().Indices[0]].X > 0)
                              && eyes.Any(e => e.Side == EyeSide.Right) && eyes.All(e => e.Material.Kind == "iris" && e.Material.Diffuse != null && e.Material.Mask != null),
              "look: the face's eyes, each on its own side, with their textures:\n" + string.Join("\n", details));
        Check(eyes[0].Surfaces.Single().Uvs2 != null, "look: the second texture coordinates are read");
        var hair = look.SingleOrDefault(l => l.Source == LookSource.Hair);
        Check(hair != null && hair.Material.Kind == "hair" && hair.Material.Normal != null && hair.Surfaces.Single().Indices.Length == 3, "look: the hair you loaded");
        Check(BodyLoader.Load(f, new List<string>(), null, null).Count == 0, "look: reading without asking for it still works");
    }
}
