using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class FaceTests
{
    private static readonly Vector3 HeadAt = new(0, 1.5f, 0);
    private static readonly Vector3 JawOffset = new(0, -0.05f, 0.05f);

    private sealed class Files : IGameFiles
    {
        public Dictionary<string, string> LoadedMap { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> Data { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> Loaded => LoadedMap;
        public string Resolve(string gamePath) => gamePath;
        public byte[]? Read(string source) => Data.TryGetValue(source, out var b) ? b : null;
    }

    private static bool Close(Vector3 a, Vector3 b, float tol = 1e-4f) => Vector3.Distance(a, b) < tol;

    private static BoneTransform T(Vector3 t) => new(t, Quaternion.Identity, Vector3.One);

    private static BoneTransform Of(Matrix4x4 m)
    {
        Matrix4x4.Decompose(m, out var s, out var r, out var t);
        return new BoneTransform(t, r, s);
    }

    private static CharacterPose Pose(Matrix4x4 jawAnim, Matrix4x4? jawLive, bool cplus = true, bool localsSynced = false, float bodyScale = 1, float headScale = 1)
    {
        var head = Matrix4x4.CreateFromAxisAngle(Vector3.UnitY, 0.5f) * Matrix4x4.CreateTranslation(0.3f, 1.4f, 0.2f);
        var all = Matrix4x4.CreateScale(bodyScale);
        var headLive = Matrix4x4.CreateScale(headScale) * head * all;
        var body = new PosePartial("skl_body", new List<PoseBone>
        {
            new("n_root", -1, BoneTransform.Identity, BoneTransform.Identity, Of(all)),
            new("j_kao", 0, T(HeadAt), Of(head), Of(headLive)),
        });
        var live = (jawLive ?? jawAnim) * headLive;
        var face = new PosePartial("skl_face", new List<PoseBone>
        {
            new("j_kao", -1, BoneTransform.Identity, Of(head), Of(headLive)),
            new("j_f_ago", 0, T(JawOffset), Of(localsSynced ? jawLive ?? jawAnim : jawAnim), Of(live)),
        });
        return new CharacterPose { Partials = new() { body, face }, CustomizePlus = cplus };
    }

    public static void Run()
    {
        RunModel();
        RunPose();
        RunLoad();
        RunPieces();
    }

    private static void RunPieces()
    {
        var pos = Enumerable.Range(0, 12).Select(i => new Vector3(i, 1.5f, 0.1f)).ToArray();
        var idx = Enumerable.Range(0, 12).Select(i => (ushort)i).ToArray();
        byte[] Model(params (string, int)[] pieces) =>
            Builders.SkinnedMdl(pos, pos.Select(_ => Vector3.UnitZ).ToArray(), new Vector2[12], idx, "/mt_c1801f0001_fac_a.mtrl", new[] { "j_kao" }, new byte[48], new byte[48], 6, false, pieces);
        var mesh = MdlReader.Read(Model(("atr_kao", 3), ("atr_fv_a", 3), ("atr_fv_e", 3), ("atrx_horns", 3))).Meshes.Single();
        Check(mesh.Pieces.Select(p => (p.Start, p.Attributes.Single())).SequenceEqual(new[] { (0, "atr_kao"), (3, "atr_fv_a"), (6, "atr_fv_e"), (9, "atrx_horns") }), "face pieces: read with their attributes");
        string Shown(FaceExtras e) => string.Join(",", mesh.IndicesWithout(e.Hidden).Where((_, i) => i % 3 == 0));
        Check(Shown(new FaceExtras { Features = 0x11 }) == "0,3,6,9", "face pieces: the features chosen are shown");
        Check(Shown(new FaceExtras { Features = 0x01 }) == "0,3,9" && Shown(new FaceExtras()) == "0,9", "face pieces: the others are not");
        Check(Shown(new FaceExtras { Features = 0x01, Live = new Dictionary<string, bool> { ["atr_kao"] = false, ["atr_fv_a"] = false, ["atr_fv_e"] = true, ["atrx_horns"] = false } }) == "0,6",
              "face pieces: what the game draws now comes first, and what a hat hides stays");
        var odd = MdlReader.Read(Model(("atr_fv_a", 3), ("atr_fv_b", 3))).Meshes.Single();
        Check(odd.Pieces.Count == 0 && odd.IndicesWithout(_ => true).Length == 12, "face pieces: a mesh they don't cover is drawn whole");
    }

    private static void RunModel()
    {
        var pos = new[] { new Vector3(0, 1.5f, 0.1f), new Vector3(0, 1.45f, 0.15f), new Vector3(0.1f, 1.5f, 0.1f) };
        var nrm = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uv = new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY };
        var bones = new[] { "j_kao", "j_f_ago", "j_f_hoho_l" };
        var idx4 = new byte[] { 0, 0, 0, 0, 1, 0, 0, 0, 2, 1, 0, 0 };
        var w4 = new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 128, 127, 0, 0 };
        foreach (var version in new[] { 5, 6 })
        {
            var mdl = MdlReader.Read(Builders.SkinnedMdl(pos, nrm, uv, new ushort[] { 0, 1, 2 }, "/mt_c1801f0001_fac_a.mtrl", bones, idx4, w4, version));
            var mesh = mdl.Meshes.Single();
            Check(mdl.BoneNames.SequenceEqual(bones), $"face model v{version}: bone names ({string.Join(",", mdl.BoneNames)})");
            Check(mdl.MaterialNames.Single() == "/mt_c1801f0001_fac_a.mtrl" && Close(mesh.Positions[1], pos[1]) && Close(mesh.Normals[0], Vector3.UnitZ, 1e-2f),
                  $"face model v{version}: geometry still read with weights in the vertex");
            var skin = mesh.Skin;
            Check(skin != null && skin.Influences == 4 && skin.Bones.SequenceEqual(bones) && skin.Indices.SequenceEqual(idx4) &&
                  MathF.Abs(skin.Weights[8] - 128 / 255f) < 1e-6f && skin.Weights[0] == 1f,
                  $"face model v{version}: the bones and weights of each vertex");
        }
        var idx8 = new byte[24];
        var w8 = new byte[24];
        for (var v = 0; v < 3; v++)
        {
            idx8[v * 8] = (byte)v; w8[v * 8] = 200;
            idx8[v * 8 + 5] = 1; w8[v * 8 + 5] = 55;
        }
        var eight = MdlReader.Read(Builders.SkinnedMdl(pos, nrm, uv, new ushort[] { 0, 1, 2 }, "/mt_c1801f0001_fac_a.mtrl", bones, idx8, w8, 6, true)).Meshes.Single();
        Check(eight.Skin is { Influences: 8 } s8 && s8.Indices[13] == 1 && MathF.Abs(s8.Weights[13] - 55 / 255f) < 1e-6f && s8.Indices[16] == 2,
              "face model: eight bones per vertex");
        var plain = MdlReader.Read(Builders.Mdl(pos, nrm, uv, new ushort[] { 0, 1, 2 }, "/mt_a.mtrl"));
        Check(plain.BoneNames.Length == 0 && plain.Meshes.Single().Skin == null, "model without bones: no skin, still read");
    }

    private static void RunPose()
    {
        var bones = new[] { "j_kao", "j_f_ago" };
        var jawRest = Matrix4x4.CreateTranslation(JawOffset);
        var jawMesh = HeadAt + JawOffset;
        var surface = new BakeSurface
        {
            Positions = new[] { HeadAt + new Vector3(0, 0.1f, 0.1f), jawMesh + new Vector3(0, 0, 0.1f), jawMesh + new Vector3(0, 0.05f, 0.1f) },
            Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
            Uvs = new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY },
            Indices = new[] { 0, 1, 2 },
        };
        var skin = new VertexSkin { Bones = bones, Influences = 4, Indices = new byte[] { 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0 }, Weights = new[] { 1f, 0, 0, 0, 1f, 0, 0, 0, 0.5f, 0.5f, 0, 0 } };

        var (none, noneShape) = FacePose.Solve(Pose(jawRest, null), bones);
        Check(none.Count == 0 && noneShape == FaceShape.AsModelled, "face pose: nothing changed, the face as modelled (wherever the head is)");
        Check(FacePose.Solve(null, bones).Shape == FaceShape.AsModelled, "face pose: no pose, as modelled");
        Check(ReferenceEquals(FacePose.Apply(surface, skin, none), surface), "face pose: nothing to move, the same surface");

        var bigJaw = Matrix4x4.CreateScale(1.5f) * jawRest;
        var (cplus, shape) = FacePose.Solve(Pose(jawRest, bigJaw), bones);
        var moved = FacePose.Apply(surface, skin, cplus);
        Check(shape == FaceShape.CustomizePlus, $"face pose: changes over the animation are Customize+'s ({shape})");
        Check(Close(moved.Positions[0], surface.Positions[0]), $"face pose: the head's vertices stay ({moved.Positions[0]})");
        Check(Close(moved.Positions[1], jawMesh + new Vector3(0, 0, 0.15f)), $"face pose: the jaw grows around its bone ({moved.Positions[1]})");
        Check(Close(moved.Positions[2], (surface.Positions[2] + jawMesh + new Vector3(0, 0.075f, 0.15f)) / 2),
              $"face pose: shared vertices blend by weight ({moved.Positions[2]})");
        Check(moved.Normals.All(n => MathF.Abs(n.Length() - 1) < 1e-4f) && Close(moved.Normals[1], Vector3.UnitZ), "face pose: normals kept unit length");
        Check(moved.Uvs == surface.Uvs && moved.Indices == surface.Indices && moved.Skin == skin, "face pose: same texture layout and triangles");

        Check(FacePose.Solve(Pose(jawRest, null, bodyScale: 1.2f), bones).Shape == FaceShape.AsModelled,
              "face pose: a size given to the whole character is left out");
        var (bigHead, _) = FacePose.Solve(Pose(jawRest, null, bodyScale: 1.2f, headScale: 1.1f), bones);
        var headMoved = FacePose.Apply(surface, skin, bigHead);
        Check(Close(headMoved.Positions[0], HeadAt + new Vector3(0, 0.11f, 0.11f)) && Close(headMoved.Positions[1], HeadAt + (JawOffset + new Vector3(0, 0, 0.1f)) * 1.1f),
              $"face pose: the head's own size stays ({headMoved.Positions[0]}, {headMoved.Positions[1]})");

        var open = Matrix4x4.CreateRotationX(0.4f) * jawRest;
        var (expr, exprShape) = FacePose.Solve(Pose(open, Matrix4x4.CreateScale(1.5f) * open), bones);
        var exprMoved = FacePose.Apply(surface, skin, expr);
        Check(exprShape == FaceShape.CustomizePlus && exprMoved.Positions.Zip(moved.Positions).All(p => Close(p.First, p.Second, 1e-3f)),
              "face pose: an open mouth in the animation does not change the result");

        var (live, liveShape) = FacePose.Solve(Pose(bigJaw, bigJaw, true, true), bones);
        Check(liveShape == FaceShape.Live && Close(FacePose.Apply(surface, skin, live).Positions[1], jawMesh + new Vector3(0, 0, 0.15f)),
              "face pose: changes in the animation's pose, with Customize+ loaded: the whole pose");
        Check(FacePose.Solve(Pose(bigJaw, bigJaw, false, true), bones).Shape == FaceShape.AsModelled,
              "face pose: without Customize+, the animation's pose is not used");

        var pose3 = Pose(jawRest, bigJaw);
        pose3.Partials[1].Bones.Add(new PoseBone("j_f_hana", 0, T(new Vector3(0, 0, 0.1f)), T(new Vector3(0, 0, 0.1f)), T(new Vector3(5, 9, 3))));
        var notes = new List<string>();
        var (wild, wildShape) = FacePose.Solve(pose3, new[] { "j_kao", "j_f_ago", "j_f_hana" }, notes);
        Check(wildShape == FaceShape.CustomizePlus && !wild.ContainsKey("j_f_hana") && wild.ContainsKey("j_f_ago") && notes.Any(n => n.Contains("j_f_hana")),
              "face pose: a bone that would tear the face is left out and reported:\n" + string.Join("\n", notes));
        var pose4 = Pose(jawRest, Matrix4x4.CreateTranslation(0, 3, 0) * jawRest);
        Check(FacePose.Solve(pose4, new[] { "j_f_ago" }).Skinning.Count == 0, "face pose: when most bones are wrong, none is used");

        var flat = Matrix4x4.CreateScale(1, 1, 1.8f) * jawRest;
        var (squash, _) = FacePose.Solve(Pose(jawRest, flat), bones);
        var tilted = new BakeSurface { Positions = surface.Positions, Normals = new[] { Vector3.Normalize(new Vector3(0, 1, 1)), Vector3.Normalize(new Vector3(0, 1, 1)), Vector3.UnitY },
                                       Uvs = surface.Uvs, Indices = surface.Indices };
        var n = FacePose.Apply(tilted, skin, squash).Normals[1];
        Check(Close(n, Vector3.Normalize(new Vector3(0, 1, 1f / 1.8f)), 1e-3f), $"face pose: normals of a stretched bone ({n})");
    }

    private static void RunLoad()
    {
        const string face = "chara/human/c1801/obj/face/f0001";
        var f = new Files();
        var pos = new[] { HeadAt + new Vector3(0, 0.1f, 0.1f), HeadAt + JawOffset + new Vector3(0, 0, 0.1f), HeadAt + new Vector3(0.1f, 0, 0.1f) };
        var nrm = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uv = new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY };
        var sculpt = Builders.SkinnedMdl(pos, nrm, uv, new ushort[] { 0, 1, 2 }, "/mt_c1801f0001_fac_a.mtrl", new[] { "j_kao", "j_f_ago" },
                                         new byte[] { 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 }, new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0 });
        f.LoadedMap[$"{face}/model/c1801f0001_fac.mdl"] = @"C:\mods\sculpt\face.mdl";
        f.Data[@"C:\mods\sculpt\face.mdl"] = sculpt;
        f.Data[$"{face}/material/mt_c1801f0001_fac_a.mtrl"] = Builders.Mtrl("skin.shpk",
            ($"{face}/texture/c1801f0001_fac_base.tex", MtrlReader.SamplerDiffuse, false), ($"{face}/texture/c1801f0001_fac_norm.tex", MtrlReader.SamplerNormal, false),
            ($"{face}/texture/c1801f0001_fac_mask.tex", MtrlReader.SamplerMask, false));
        foreach (var t in new[] { "base", "norm", "mask" })
            f.Data[$"{face}/texture/c1801f0001_fac_{t}.tex"] = TexWriter.ToBytes(Builders.Solid(8, 8, 200, 150, 120));

        Check(BodyLoader.MaterialPath(f, "/mt_c1801f0001_fac_a.mtrl") == $"{face}/material/mt_c1801f0001_fac_a.mtrl",
              "face material: built path (no variant folder)");
        var notes = new List<string>();
        var details = new List<string>();
        var groups = BodyLoader.Load(f, notes, details);
        var g = groups.SingleOrDefault();
        Check(g != null && g.IsFace && g.Slots.SequenceEqual(new[] { BodySlot.Face }) && g.Mask != null && g.Diffuse!.GamePath.EndsWith("fac_base.tex"),
              "face: its own skin, with colour, normal and mask textures:\n" + string.Join("\n", details.Concat(notes)));
        var part = g!.Parts.Single();
        Check(part.ModelSource == @"C:\mods\sculpt\face.mdl" && part.Shape == FaceShape.AsModelled && part.Surfaces.Single().Skin != null,
              "face: the sculpt mod's model, as modelled without a pose, its weights kept");
        Check(g.Materials.Single().GamePath == $"{face}/material/mt_c1801f0001_fac_a.mtrl", "face: its material, for wet or oily skin");

        var posed = BodyLoader.Load(f, new List<string>(), null, Pose(Matrix4x4.CreateTranslation(JawOffset), Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(JawOffset)));
        var pp = posed.Single().Parts.Single();
        Check(pp.Shape == FaceShape.CustomizePlus && Close(pp.Surfaces[0].Positions[1], HeadAt + JawOffset + new Vector3(0, 0, 0.2f)) && Close(pp.Surfaces[0].Positions[0], pos[0]),
              "face: shaped with Customize+ when a pose is given");
        Check(posed.Single().Key == g.Key, "face: the same skin key with and without Customize+ (layers stay on it)");

        Check(SkinFinish.RepeatFor(true) == 20 && SkinFinish.RepeatFor(false) == SkinFinish.DefaultRepeat, "face: the material's detail repeat is the mod's face value");
    }
}
