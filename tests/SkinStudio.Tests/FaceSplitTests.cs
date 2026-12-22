using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Each side of the face on its own: the split model, its materials and textures, painting one side, old layers.</summary>
public static class FaceSplitTests
{
    private const string Model = "chara/human/c0101/obj/face/f0001/model/c0101f0001_fac.mdl";
    private const string Folder = "chara/human/c0101/obj/face/f0001/";
    private const string Skin = Folder + "material/mt_c0101f0001_fac_a.mtrl", Teeth = Folder + "material/mt_c0101f0001_fac_b.mtrl";
    private const string Base = Folder + "texture/c0101f0001_fac_base.tex", Norm = Folder + "texture/c0101f0001_fac_norm.tex", Mask = Folder + "texture/c0101f0001_fac_mask.tex";
    private const int Cols = 9, Rows = 9; // columns −4…4: the middle one is on x = 0, shared by both sides

    private sealed class Files : IGameFiles
    {
        public Dictionary<string, string> LoadedMap { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> Data { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> Loaded => LoadedMap;
        public string Resolve(string gamePath) => gamePath;
        public byte[]? Read(string source) => Data.GetValueOrDefault(source);
    }

    /// <summary>
    /// A face like the game's: three levels of detail, each with a skin mesh (half a face in the texture, drawn on
    /// both sides, the middle vertices shared) and a teeth mesh; positions and weights in stream 0, normal, tangent and
    /// both texture coordinates (Half4) in stream 1; one bone table; and a shape that moves four of the skin mesh's
    /// indices (two on each side, one on the middle line) to other vertices.
    /// </summary>
    private static byte[] Face(int version, bool middleAtOne = false, bool ownLayout = false)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        void Patch(long at, uint v) { var back = ms.Position; ms.Position = at; w.Write(v); ms.Position = back; }
        w.Write((uint)(0x01000000 | version)); w.Write(0u); w.Write(0u);
        w.Write((ushort)6); w.Write((ushort)2);
        w.Write(new byte[48]);
        w.Write((byte)3); w.Write(new byte[3]);
        for (var m = 0; m < 6; m++)
        {
            void El(byte stream, byte off, byte type, byte usage) { w.Write(stream); w.Write(off); w.Write(type); w.Write(usage); w.Write(new byte[4]); }
            El(0, 0, 2, 0); El(0, 12, 8, 1); El(0, 16, 5, 2);            // position, weights, bones
            El(1, 0, 14, 3); El(1, 8, 8, 6); El(1, 12, 14, 4);           // normal, tangent, both UVs
            El(0xFF, 0, 0, 0);
            w.Write(new byte[10 * 8]);
        }
        string names = "atr\0/mt_c0101f0001_fac_a.mtrl\0/mt_c0101f0001_fac_b.mtrl\0j_kao\0shp_brw_a\0";
        uint At(string s) => (uint)names.IndexOf(s, StringComparison.Ordinal);
        var str = Encoding.UTF8.GetBytes(names.PadRight((names.Length + 3) / 4 * 4, '\0'));
        w.Write((ushort)5); w.Write((ushort)0); w.Write((uint)str.Length); w.Write(str);
        w.Write(1f);
        foreach (var n in new[] { 6, 1, 6, 2, 1, 1, 1, 3, 12 }) w.Write((ushort)n); // meshes … bone tables, shapes, shape meshes, values
        w.Write((byte)3); w.Write((byte)0); w.Write((ushort)0); w.Write((byte)0); w.Write((byte)0);
        w.Write(new byte[56 - 4 - 18 - 6]);
        var lods = ms.Position;
        for (var l = 0; l < 3; l++) { w.Write((ushort)(l * 2)); w.Write((ushort)2); w.Write(new byte[56]); }
        var meshAt = ms.Position;
        w.Write(new byte[6 * 36]);
        w.Write(0u);                                                                        // attribute
        for (var m = 0; m < 6; m++) w.Write(new byte[16]);                                   // submeshes
        w.Write(At("/mt_c0101f0001_fac_a")); w.Write(At("/mt_c0101f0001_fac_b")); w.Write(At("j_kao"));
        if (version == 5) { w.Write(new byte[128]); w.Write((byte)1); w.Write(new byte[3]); }
        else { w.Write((ushort)1); w.Write((ushort)1); w.Write((ushort)0); w.Write((ushort)0); }
        w.Write(At("shp_brw_a"));
        for (var l = 0; l < 3; l++) w.Write((ushort)l);
        for (var l = 0; l < 3; l++) w.Write((ushort)1);
        for (var l = 0; l < 3; l++) { w.Write(0u); w.Write(4u); w.Write((uint)(l * 4)); }     // the skin mesh starts at index 0 of each level
        var cells = (Cols - 1) * 6;
        for (var l = 0; l < 3; l++)
        {
            // Extra vertices after the grid: 0 used on both sides (left triangle 0 of the row, right one), 1 on the middle.
            var row = 2 * cells;
            foreach (var (index, extra) in new[] { (row + 0, 0), (row + 42, 0), (row + 18 + 1, 1), (row + 24, 1) })
            { w.Write((ushort)index); w.Write((ushort)(Cols * Rows + extra)); }
        }
        w.Write(0u);                                                                        // submesh bone map
        w.Write((byte)3); w.Write(new byte[3]);                                             // padding
        w.Write(new byte[5 * 32]);                                                          // bounding boxes

        for (var l = 0; l < 3; l++)
        {
            var vertexStart = ms.Position;
            uint start = 0;
            var indices = new List<ushort>();
            for (var part = 0; part < 2; part++)
            {
                var (pos, uv, idx) = part == 0 ? Grid(0.08f, 1.6f, middleAtOne, ownLayout) : Grid(0.02f, 1.55f, false, false);
                if (part == 0) { pos.Add(new(0.07f, 1.7f, 0)); uv.Add(new(0.9f, 0.3f)); pos.Add(new(0, 1.7f, 0.1f)); uv.Add(new(middleAtOne ? 1 : 0, 0.3f)); }
                var s0 = (uint)(ms.Position - vertexStart);
                foreach (var p in pos) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); w.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 }); }
                var s1 = (uint)(ms.Position - vertexStart);
                for (var v = 0; v < pos.Count; v++)
                {
                    foreach (var n in new[] { pos[v].X * 5, 0, 1f, 0 }) w.Write((Half)n);
                    w.Write(new byte[] { (byte)v, 1, 2, 255 });
                    foreach (var n in new[] { uv[v].X, uv[v].Y, 0.5f + pos[v].X, uv[v].Y }) w.Write((Half)n);
                }
                var at = meshAt + (l * 2 + part) * 36;
                var back = ms.Position;
                ms.Position = at;
                w.Write((ushort)pos.Count); w.Write((ushort)0); w.Write((uint)idx.Count); w.Write((ushort)part);
                w.Write((ushort)(l * 2 + part)); w.Write((ushort)1); w.Write((ushort)0); w.Write(start);
                w.Write(s0); w.Write(s1); w.Write(0u); w.Write((byte)20); w.Write((byte)20); w.Write((byte)0); w.Write((byte)2);
                ms.Position = back;
                start += (uint)idx.Count;
                indices.AddRange(idx);
            }
            var indexStart = ms.Position;
            foreach (var i in indices) w.Write(i);
            uint vb = (uint)(indexStart - vertexStart), ib = (uint)(ms.Position - indexStart);
            Patch(16 + l * 4, (uint)vertexStart); Patch(28 + l * 4, (uint)indexStart); Patch(40 + l * 4, vb); Patch(52 + l * 4, ib);
            Patch(lods + l * 60 + 44, vb); Patch(lods + l * 60 + 48, ib); Patch(lods + l * 60 + 52, (uint)vertexStart); Patch(lods + l * 60 + 56, (uint)indexStart);
        }
        return ms.ToArray();
    }

    private static (List<Vector3>, List<Vector2>, List<ushort>) Grid(float half, float top, bool middleAtOne, bool own)
    {
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        var idx = new List<ushort>();
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Cols; c++)
            {
                float x = (c - 4) / 4f, v = r / (Rows - 1f);
                pos.Add(new Vector3(x * half, top - v * half * 2, 0.1f - MathF.Abs(x) * half * 0.5f));
                uv.Add(new Vector2(own ? (x + 1) / 2 : middleAtOne ? 1 - MathF.Abs(x) : MathF.Abs(x), v));
            }
        for (var r = 0; r + 1 < Rows; r++)
            for (var c = 0; c + 1 < Cols; c++)
            {
                int a = r * Cols + c, b = a + 1, d = a + Cols, e = d + 1;
                foreach (var i in new[] { a, d, b, b, d, e }) idx.Add((ushort)i);
            }
        return (pos, uv, idx);
    }

    private static byte[] Texture(int w, int h, Func<int, int, byte[]> at)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                at(x, y).CopyTo(px, (y * w + x) * 4);
        return TexWriter.ToBytes(new RgbaImage { Width = w, Height = h, Pixels = px });
    }

    private static Files Character(byte[] model)
    {
        var f = new Files();
        f.Data[Model] = model;
        f.Data[Skin] = MtrlEditor.WithConstants(Builders.Mtrl("skin.shpk", (Base, MtrlReader.SamplerDiffuse, true), (Norm, MtrlReader.SamplerNormal, false), (Mask, MtrlReader.SamplerMask, false)),
                                               new Dictionary<uint, float[]?> { [SkinFinish.TileScale] = new[] { 16f, 16f } });
        f.Data[Teeth] = Builders.Mtrl("skin.shpk", (Folder + "texture/c0101f0001_teeth_base.tex", MtrlReader.SamplerDiffuse, false), (Folder + "texture/c0101f0001_teeth_norm.tex", MtrlReader.SamplerNormal, false));
        f.Data[Folder + "texture/--c0101f0001_fac_base.tex"] = Texture(64, 128, (x, y) => new[] { (byte)(x * 3), (byte)(y * 2), (byte)90, (byte)255 });
        f.Data[Norm] = Texture(32, 64, (_, _) => new byte[] { 128, 128, 200, 0 });
        f.Data[Mask] = Texture(16, 32, (_, _) => new byte[] { 60, 120, 40, 255 });
        f.Data[Folder + "texture/c0101f0001_teeth_base.tex"] = Texture(16, 16, (_, _) => new byte[] { 230, 230, 230, 255 });
        f.Data[Folder + "texture/c0101f0001_teeth_norm.tex"] = Texture(16, 16, (_, _) => new byte[] { 128, 128, 255, 255 });
        foreach (var k in f.Data.Keys.ToList())
            f.LoadedMap[k] = k;
        return f;
    }

    /// <summary>A model through Lumina, the game data library Dalamud uses: a second opinion on the file we write.</summary>
    private static Lumina.Data.Files.MdlFile Lumin(byte[] data)
    {
        var file = new Lumina.Data.Files.MdlFile();
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(Lumina.Data.FileResource).GetProperty("Data", any)!.SetValue(file, data);
        typeof(Lumina.Data.FileResource).GetProperty("Reader", any)!.SetValue(file, new Lumina.Data.LuminaBinaryReader(data));
        file.LoadFile();
        return file;
    }

    private sealed record Corner(Vector3 Position, byte[] Rest, Vector2 Uv, Vector2 Uv2);

    /// <summary>Every triangle corner of a level of detail as Lumina finds it, with the shape on or off.</summary>
    private static List<List<Corner>> Corners(byte[] data, int lod, bool shape)
    {
        var f = Lumin(data);
        var result = new List<List<Corner>>();
        for (int m = f.Lods[lod].MeshIndex; m < f.Lods[lod].MeshIndex + f.Lods[lod].MeshCount; m++)
        {
            var mesh = f.Meshes[m];
            var idx = Enumerable.Range(0, (int)mesh.IndexCount).Select(i => (int)BitConverter.ToUInt16(data, (int)(f.Lods[lod].IndexDataOffset + (mesh.StartIndex + i) * 2))).ToArray();
            if (shape)
            {
                var sm = f.ShapeMeshes[f.Shapes[0].ShapeMeshStartIndex[lod]];
                if (sm.MeshIndexOffset == mesh.StartIndex)
                    for (var v = 0; v < sm.ShapeValueCount; v++)
                        idx[f.ShapeValues[sm.ShapeValueOffset + v].BaseIndicesIndex] = f.ShapeValues[sm.ShapeValueOffset + v].ReplacingVertexIndex;
            }
            result.Add(idx.Select(i =>
            {
                if (i >= mesh.VertexCount) throw new Exception("index past the vertices");
                int a = (int)(f.Lods[lod].VertexDataOffset + mesh.VertexBufferOffset[0] + i * 20), b = (int)(f.Lods[lod].VertexDataOffset + mesh.VertexBufferOffset[1] + i * 20);
                if (b + 20 > f.Lods[lod].VertexDataOffset + f.Lods[lod].VertexBufferSize) throw new Exception("vertex past its buffer");
                float H(int at) => (float)BitConverter.ToHalf(data, at);
                return new Corner(new Vector3(BitConverter.ToSingle(data, a), BitConverter.ToSingle(data, a + 4), BitConverter.ToSingle(data, a + 8)),
                                  data[(a + 12)..(a + 20)].Concat(data[b..(b + 12)]).ToArray(), new Vector2(H(b + 12), H(b + 14)), new Vector2(H(b + 16), H(b + 18)));
            }).ToList());
        }
        return result;
    }

    public static void Run()
    {
        RunModel();
        RunRefusals();
        RunMaterial();
        RunPaint();
        RunLayers();
    }

    private static void RunModel()
    {
        foreach (var middleAtOne in new[] { false, true })
        {
            var before = Face(5, middleAtOne);
            var after = MdlSideSplitter.Split(before, new HashSet<int> { 0 });
            bool same = true, halves = true, teeth = true;
            for (var lod = 0; lod < 3; lod++)
                foreach (var shape in new[] { false, true })
                {
                    var a = Corners(before, lod, shape);
                    var b = Corners(after, lod, shape);
                    var plain = Corners(before, lod, false)[0];
                    same &= a.Count == b.Count && a.Zip(b).All(m => m.First.Count == m.Second.Count && m.First.Zip(m.Second).All(c =>
                        c.First.Position == c.Second.Position && c.First.Rest.SequenceEqual(c.Second.Rest) && c.First.Uv.Y == c.Second.Uv.Y && c.First.Uv2 == c.Second.Uv2));
                    for (var i = 0; i < a[0].Count; i++)
                    {
                        var t = i / 3 * 3;
                        var left = plain[t].Position.X + plain[t + 1].Position.X + plain[t + 2].Position.X >= 0;
                        halves &= Near(b[0][i].Uv.X, a[0][i].Uv.X / 2 + (left ? 0 : 0.5f), 0.001f);
                    }
                    teeth &= a[1].Zip(b[1]).All(c => c.First.Uv == c.Second.Uv);
                }
            var where = middleAtOne ? "middle at u = 1" : "middle at u = 0";
            Check(same, $"split face ({where}): every triangle of every level where it was, shape on or off (read by Lumina)");
            Check(halves, $"split face ({where}): the left side on the left half of the texture, the right on the right, shape on or off");
            Check(teeth, $"split face ({where}): the teeth keep their texture coordinates");
        }
        var one = Face(5);
        var two = MdlSideSplitter.Split(one, new HashSet<int> { 0 });
        // Rows of the middle line (9) and the shape's two vertices (both used on both sides), at each level.
        Check(Lumin(two).Meshes[0].VertexCount == Lumin(one).Meshes[0].VertexCount + Rows + 2, "split face: only the vertices both sides use are copied");
        Check(two.Length == one.Length + 3 * (Rows + 2) * 40 && Lumin(two).ModelBoundingBoxes.Max.Length == 4, "split face: nothing else is added");

        var six = MdlSideSplitter.Split(Face(6), new HashSet<int> { 0 });
        var read = MdlReader.Read(six);
        Check(read.Meshes.Count == 2 && read.Meshes[0].Skin != null && read.Meshes[0].Uvs.Length == Cols * Rows + 2 + Rows + 2, "split face: version 6 (Dawntrail) models, shapes included");
    }

    private static void RunRefusals()
    {
        var files = Character(Face(6, ownLayout: true));
        var split = FaceSplit.Prepare(files, null, out var problem);
        Check(split == null && problem == null, "a face that already has its own texture for each side is left alone");

        // A shape pointing nowhere: refused with a reason, never written half done.
        var broken = Face(6);
        var good = MdlSideSplitter.Split(broken, new HashSet<int> { 0 }).Length > broken.Length;
        var names = Encoding.UTF8.GetString(broken).IndexOf("shp_brw_a", StringComparison.Ordinal);
        for (var i = names + 12; i + 4 < broken.Length; i++)
            if (BitConverter.ToUInt32(broken, i) == 4u && BitConverter.ToUInt32(broken, i + 4) == 4u && BitConverter.ToUInt32(broken, i - 4) == 0u)
            {
                broken[i + 1] = 0x7F; // far more values than the model has
                break;
            }
        split = FaceSplit.Prepare(Character(broken), null, out problem);
        Check(good && split == null && problem != null, $"a model that can't be split safely is refused with a reason ({problem})");
        Check(BodyLoader.Load(Character(broken), new List<string>()).Any(g => g.IsFace), "and the face is still there, as the game has it");
    }

    private static void RunMaterial()
    {
        var files = Character(Face(6));
        var split = FaceSplit.Prepare(files, null, out _)!;
        var before = MtrlReader.Read(files.Data[Skin]);
        var after = MtrlReader.Read(split.Materials[Skin].Data);
        Check(split.Materials.Count == 1 && after.IsSkin && after.Textures.Select(t => t.Role).SequenceEqual(before.Textures.Select(t => t.Role))
              && after.Textures.All(t => t.GamePath.StartsWith(FaceSplit.TextureRoot) && split.Textures.ContainsKey(t.GamePath)),
              "split face: the skin's material reads the new textures (also from a “--” name), the teeth's is not touched");
        var tile = MtrlEditor.Constants(split.Materials[Skin].Data).First(c => c.Id == SkinFinish.TileScale).Values;
        Check(tile[0] == 32 && tile[1] == 16 && MtrlEditor.Keys(split.Materials[Skin].Data).SequenceEqual(MtrlEditor.Keys(files.Data[Skin])), "split face: the skin's fine detail stays the same size");
        Check(FaceSplit.Prepare(files, null, out _)!.Key == split.Key, "split face: the same names every time, so layers find their skin again");
    }

    private static List<SkinGroup> Load(Files files, FaceSplit? split) => BodyLoader.Load(split?.Over(files) ?? files, new List<string>());

    /// <summary>What a texture shows at a point of the face.</summary>
    private static byte[] At(SkinGroup face, RgbaImage img, Vector3 p)
    {
        MirrorMap.Build(face.Surfaces)!.Nearest(p, 0.02f, out _, out _, out var uv);
        return Builders.Px(img, Math.Clamp((int)(uv.X * img.Width), 0, img.Width - 1), Math.Clamp((int)(uv.Y * img.Height), 0, img.Height - 1));
    }

    private static readonly Vector3 Left = new(0.05f, 1.52f, 0.075f), Right = new(-0.05f, 1.52f, 0.075f);

    private static void RunPaint()
    {
        var files = Character(Face(6));
        var shared = Load(files, null).First(g => g.IsFace && !BodyLoader.IsMouth(g.Key));
        var split = FaceSplit.Prepare(files, null, out _)!;
        var groups = Load(files, split);
        var face = groups.First(g => g.Key == split.Key);
        Check(MirrorMap.Build(shared.Surfaces)!.SidesShareTexture && !MirrorMap.Build(face.Surfaces)!.SidesShareTexture, "split face: its two sides no longer share the texture");
        Check(split.SharedKey == shared.Key && face.SidesSplit && face.Mask != null, "split face: read back as one skin with colour, relief and shine");
        var alike = new[] { Left, Right, new Vector3(0.02f, 1.48f, 0.09f), new Vector3(-0.07f, 1.58f, 0.065f) }
            .All(p => At(face, face.Diffuse!.Image, p).Zip(At(shared, shared.Diffuse!.Image, p)).All(c => Math.Abs(c.First - c.Second) <= 3));
        Check(alike, "split face: with nothing painted it looks the same");

        foreach (var kind in new[] { LayerKind.Color, LayerKind.Normal, LayerKind.Mask })
        {
            // One stroke of the brush in 3D on the left cheek.
            var tex = face.TextureFor(kind)!.Image;
            var layer = new Layer { Kind = kind, GroupKey = face.Key, Painted = true, FromHeight = kind == LayerKind.Normal, Center = new(0.5f), Size = Vector2.One, Image = PaintCanvas.Blank(kind, 512, 512) };
            var stroke = new PaintStroke(layer.Image, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(1, 1, 1, 1), false, kind == LayerKind.Normal);
            var toView = Vector3.UnitZ;
            stroke.OnSurface(SurfaceFootprint.Build(face.Surfaces)!, Matrix3x2.Identity, new SurfaceDab(Left, toView, Vector3.UnitX, -Vector3.UnitY, 0.015f));
            var job = TextureJob.Plan(groups, new[] { layer }).Single();
            var baked = job.Bake(new BakeOptions(), default);
            // Relief shows on the slopes around the dab: look for any change near the point.
            bool Changed(Vector3 p)
            {
                for (var dx = -0.02f; dx <= 0.021f; dx += 0.0025f)
                    for (var dy = -0.02f; dy <= 0.021f; dy += 0.0025f)
                        if (!At(face, baked, p + new Vector3(dx, dy, 0)).SequenceEqual(At(face, tex, p + new Vector3(dx, dy, 0))))
                            return true;
                return false;
            }
            Check(Changed(Left) && !Changed(Right), $"split face: a brush stroke on the left cheek paints only the left cheek ({kind})");
            var with = split.Complete(new[] { job.Texture.GamePath }, Array.Empty<string>())!;
            Check(with.Textures.Count == 2 && !with.Textures.ContainsKey(job.Texture.GamePath) && with.Materials.ContainsKey(Skin) && with.ModelGamePath == Model,
                  $"split face: its model, material and the other textures go with it ({kind})");
        }
        var sticker = new Layer { Kind = LayerKind.Normal, Mode = PlacementMode.Projected, Origin = Right, Direction = -Vector3.UnitZ, WorldSize = new(0.03f, 0.03f), Image = Builders.Solid(8, 8, 200, 128, 230) };
        var relief = TextureJob.Plan(groups, new[] { sticker }).First(j => j.Texture == face.Normal).Bake(new BakeOptions(), default);
        Check(Math.Abs(At(face, relief, Right)[0] - 128) > 12 && At(face, relief, Left)[0] is > 124 and < 132, "split face: a relief sticker on the right cheek stays there");

        Check(split.Complete(new[] { "chara/human/c0101/obj/body/b0001/texture/x.tex" }, Array.Empty<string>()) == null, "split face: a body tattoo never touches the face");
        var wet = MaterialJob.Plan(groups, new[] { new Layer { Kind = LayerKind.Material, GroupKey = face.Key, DetailRepeat = 20 } });
        var scale = MtrlEditor.Constants(wet[Skin]).First(c => c.Id == SkinFinish.TileScale).Values;
        Check(scale[0] == 40 && scale[1] == 20 && MtrlReader.Read(wet[Skin]).Textures[0].GamePath == face.Diffuse!.GamePath && split.Complete(Array.Empty<string>(), wet.Keys)!.Materials.Count == 0,
              "split face: wet skin keeps the size of its drops and the new textures");

        // Saved and enabled: the character now loads our files.
        var saved = Character(split.Model);
        saved.Data[Skin] = split.Materials[Skin].Data;
        foreach (var (path, img) in split.Textures)
            saved.Data[path] = TexWriter.ToBytes(img);
        foreach (var make in new[] { true, false })
        {
            var again = FaceSplit.Prepare(saved, null, out var problem, make);
            Check(problem == null && again is { SharedKey: null } && again.Key == split.Key && again.Textures.Count == 3 && Load(saved, again).Any(g => g.Key == split.Key),
                  $"split face: a saved one is read as it is, not split twice (asked for: {make})");
        }
        Check(FaceSplit.Prepare(files, null, out _, false) == null, "split face: turned off, the game's face stays as it is");
    }

    private static void RunLayers()
    {
        var files = Character(Face(6));
        var shared = Load(files, null);
        var split = FaceSplit.Prepare(files, null, out _)!;
        var own = Load(files, split);
        var old = shared.First(g => g.Key == split.SharedKey);
        var face = own.First(g => g.Key == split.Key);

        // An old project: a painted layer, a turned picture and one across the middle line.
        var paint = new Layer { Name = "paint", GroupKey = old.Key, Painted = true, Center = new(0.5f), Size = Vector2.One, Image = PaintCanvas.Blank(LayerKind.Color, 128, 256) };
        new PaintStroke(paint.Image!, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(1, 0, 0, 1), false).To(new Vector2(0.6f, 0.3f), new Vector2(0.1f, 0.05f));
        var picture = new Layer { Name = "picture", GroupKey = old.Key, Center = new(0.5f, 0.7f), Size = new(0.3f, 0.1f), Rotation = 0.4f, Image = Builders.Solid(16, 16, 0, 0, 255) };
        var middle = new Layer { Name = "middle", GroupKey = old.Key, Center = new(0f, 0.1f), Size = new(0.4f, 0.1f), Image = Builders.Solid(16, 16, 0, 255, 0) };
        var project = new List<Layer> { paint, picture, middle };
        var before = TextureJob.Plan(shared, project.Select(l => l.Snapshot()).ToList()).Single().Bake(new BakeOptions(), default);

        Check(!SkinRemap.Apply(null, own, project, face.Key, split.SharedKey) && project.All(l => l.GroupKey == old.Key), "an old project's face layers wait for the face instead of going to the body");
        var pending = new Layer { GroupKey = old.Key, Painted = true, ImagePath = "still opening.tex" };
        Check(!FaceSides.Convert(new List<Layer> { pending }, own, face.Key, split.SharedKey), "a painting still being opened is left for later");
        Check(FaceSides.Convert(project, own, face.Key, split.SharedKey) && project.Count == 5 && project.All(l => l.GroupKey == face.Key), "each placed picture becomes one for each side");
        Check(!FaceSides.Convert(project, own, face.Key, split.SharedKey) && project.Count == 5, "and only once");
        var after = TextureJob.Plan(own, project).Single().Bake(new BakeOptions(), default);

        int seen = 0, off = 0;
        for (var y = 0; y < before.Height; y++)
            for (var x = 0; x < before.Width; x++)
                foreach (var half in new[] { 0, before.Width })
                {
                    seen++;
                    if (Builders.Px(before, x, y).Zip(Builders.Px(after, x + half, y)).Any(c => Math.Abs(c.First - c.Second) > 40))
                        off++;
                }
        Check(off < seen * 0.03, $"an old project looks the same on the split face, both sides ({off} of {seen} texels differ, at the edges)");

        // Deleting the copy of one side leaves the other.
        var alone = project.Where(l => l.Name != "picture" || l.Center.X > 0.5f).ToList();
        var single = TextureJob.Plan(own, alone).Single().Bake(new BakeOptions(), default);
        int px = before.Width / 2, py = (int)(before.Height * 0.7f);
        Check(Builders.Px(single, px + before.Width, py)[2] > 200 && Builders.Px(single, px, py)[2] < 120, "one side's picture can be deleted");

        // Turned off again: back on the game's face.
        Check(FaceSides.Convert(project, shared, old.Key, null) && project.All(l => l.GroupKey == old.Key), "turned off, the layers go back to the game's face");
        var back = TextureJob.Plan(shared, project).Single().Bake(new BakeOptions(), default);
        off = Enumerable.Range(0, before.Width * before.Height).Count(i => Enumerable.Range(0, 3).Any(c => Math.Abs(before.Pixels[i * 4 + c] - back.Pixels[i * 4 + c]) > 40));
        Check(off < before.Width * before.Height * 0.03, $"and look as they did ({off} texels differ)");
    }
}
