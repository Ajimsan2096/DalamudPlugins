using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Wet or oily skin through the skin's material: the .mtrl editor, the finishes' values and which materials change.</summary>
public static class MaterialTests
{
    private const uint ShaderKey = 0x380CAED0, Diffuse = 0x2C2A34DD, Lip = 0x3632401A;

    /// <summary>
    /// A small skin material as the game writes them: three textures, a shader key, some constants (the drops' detail
    /// among them when <paramref name="withDrops"/>), three samplers and a colour table's worth of data set.
    /// </summary>
    public static byte[] Mtrl(bool withDrops, byte[]? dataSet = null)
    {
        dataSet ??= Array.Empty<byte>();
        var names = new[] { "chara/bibo_mid_base.tex", "chara/bibo_mid_norm.tex", "chara/bibo_mid_mask.tex", "skin.shpk" };
        var strings = new MemoryStream();
        var offsets = new List<int>();
        foreach (var n in names)
        {
            offsets.Add((int)strings.Length);
            strings.Write(System.Text.Encoding.UTF8.GetBytes(n));
            strings.WriteByte(0);
        }
        while (strings.Length % 4 != 0)
            strings.WriteByte(0);
        var constants = new List<(uint Id, float[] V)> { (Diffuse, new[] { 1.4f, 1.4f, 1.4f }), (Lip, new[] { 0.7f }) };
        if (withDrops)
            constants.Add((SkinFinish.TileIndex, new[] { 63f }));
        constants.Add((SkinFinish.TileScale, new[] { 200f, 200f }));
        constants.Add((SkinFinish.TileAlpha, new[] { 0.5f }));

        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x01030000u);
        w.Write((ushort)0); // file size, set at the end
        w.Write((ushort)dataSet.Length);
        w.Write((ushort)strings.Length);
        w.Write((ushort)offsets[3]);
        w.Write((byte)3); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        for (var i = 0; i < 3; i++)
        {
            w.Write((ushort)offsets[i]);
            w.Write((ushort)0);
        }
        w.Write(strings.ToArray());
        w.Write(dataSet);
        w.Write((ushort)(constants.Sum(c => c.V.Length) * 4));
        w.Write((ushort)1); w.Write((ushort)constants.Count); w.Write((ushort)3);
        w.Write(0x00000004u); // material flags
        w.Write(ShaderKey); w.Write(0x2BDB45F1u);
        var off = 0;
        foreach (var (id, v) in constants)
        {
            w.Write(id); w.Write((ushort)off); w.Write((ushort)(v.Length * 4));
            off += v.Length * 4;
        }
        foreach (var (id, t) in new[] { (MtrlReader.SamplerDiffuse, 0), (MtrlReader.SamplerNormal, 1), (MtrlReader.SamplerMask, 2) })
        {
            w.Write(id); w.Write(0x000F8340u); w.Write((byte)t); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        }
        foreach (var (_, v) in constants)
            foreach (var f in v)
                w.Write(f);
        var bytes = ms.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 2), (ushort)bytes.Length);
        return bytes;
    }

    private static Dictionary<uint, float[]> Values(byte[] mtrl) => MtrlEditor.Constants(mtrl).ToDictionary(c => c.Id, c => c.Values);

    public static void Run()
    {
        var wet = Mtrl(true, Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());
        var oily = Mtrl(false, Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());

        // ---- shader keys (the diagnostic report names the skin type)
        var keys = MtrlEditor.Keys(wet);
        Check(keys.Count == 1 && keys[0] == (ShaderKey, 0x2BDB45F1u), "material: the shader keys are read");
        Check(MtrlEditor.SkinTypeName(keys[0].Value) == "Body" && MtrlEditor.SkinTypeName(0x57FF3B64) == "Hrothgar", "material: skin types are named");
        Check(MtrlEditor.Keys(MtrlEditor.WithConstants(wet, new Dictionary<uint, float[]?> { [SkinFinish.TileIndex] = null })).SequenceEqual(keys),
              "material: changing constants keeps the shader keys");

        // ---- the editor
        Check(MtrlEditor.WithConstants(wet, new Dictionary<uint, float[]?>()).SequenceEqual(wet), "material: changing nothing gives the same file, byte for byte");
        var layer = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Oily, Opacity = 1f, DetailRepeat = 200f };
        Check(MtrlEditor.WithConstants(wet, SkinFinish.Constants(layer)).SequenceEqual(MtrlEditor.WithConstants(oily, new Dictionary<uint, float[]?> { [SkinFinish.TileAlpha] = new[] { 1f } })),
              "material: oily is wet without the drops' detail, at full strength (the mod's two materials)");
        layer.Finish = FinishKind.Wet;
        layer.Opacity = 0.5f;
        var madeWet = MtrlEditor.WithConstants(oily, SkinFinish.Constants(layer));
        var v = Values(madeWet);
        var w0 = Values(wet);
        Check(v.Count == w0.Count && w0.All(kv => v.TryGetValue(kv.Key, out var x) && x.SequenceEqual(kv.Value)), "material: wet adds the drops' detail and the mod's strength");
        Check(MtrlEditor.WithConstants(madeWet, SkinFinish.Constants(layer)).SequenceEqual(madeWet), "material: applying a finish twice changes nothing more");

        var read = MtrlReader.Read(madeWet);
        Check(read.IsSkin && read.Textures.Select(t => t.Role).SequenceEqual(new[] { TextureRole.Diffuse, TextureRole.Normal, TextureRole.Mask }) &&
              read.Textures[0].GamePath == "chara/bibo_mid_base.tex", "material: shader, textures and samplers are kept");
        Check(HeadKept(oily, madeWet), "material: the textures, strings and data set before the constants are kept");
        Check(v[Diffuse].SequenceEqual(new[] { 1.4f, 1.4f, 1.4f }) && v[Lip].SequenceEqual(new[] { 0.7f }), "material: the other constants keep their values");
        Check(BitConverter.ToUInt16(madeWet, 4) == madeWet.Length, "material: the header's file size is updated");

        // ---- the values a layer sets
        layer.DetailRepeat = 5000f;
        layer.Opacity = 3f;
        var c = SkinFinish.Constants(layer);
        Check(c[SkinFinish.TileScale]![0] == SkinFinish.RepeatMax && c[SkinFinish.TileAlpha]![0] == 1f, "material: the repeat and strength stay in range");
        Check(SkinFinish.DefaultStrength(FinishKind.Wet) == 0.5f && SkinFinish.DefaultStrength(FinishKind.Oily) == 1f && SkinFinish.DefaultRepeat == 200f,
              "material: new layers start at the mod's values");

        // ---- which materials change
        var body = new SkinGroup
        {
            Key = "body", Parts = new(),
            Materials = { new SkinMaterial("chara/human/c0201/obj/body/b0001/material/v0001/mt_c0201b0001_bibo.mtrl", "x", oily) },
        };
        var hands = new SkinGroup { Key = "hands", Parts = new(), Materials = { new SkinMaterial("chara/human/c0201/obj/body/b0001/material/v0001/mt_c0201b0001_a.mtrl", "y", oily) } };
        var groups = new[] { body, hands };
        var bottom = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Oily, Opacity = 1f, GroupKey = "body" };
        var top = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Wet, Opacity = 0.5f, GroupKey = "body" };
        var plan = MaterialJob.Plan(groups, new[] { bottom, top });
        Check(plan.Count == 1 && plan.ContainsKey(body.Materials[0].GamePath) && Values(plan[body.Materials[0].GamePath]).ContainsKey(SkinFinish.TileIndex),
              "material: a skin takes its topmost material layer; other skins are left alone");
        top.Visible = false;
        plan = MaterialJob.Plan(groups, new[] { bottom, top });
        Check(!Values(plan[body.Materials[0].GamePath]).ContainsKey(SkinFinish.TileIndex), "material: a hidden material layer is passed over");
        bottom.Visible = false;
        Check(MaterialJob.Plan(groups, new[] { bottom, top }).Count == 0, "material: no visible material layer, no material changed");
        var problems = new List<string>();
        var broken = new SkinGroup { Key = "x", Parts = new(), Materials = { new SkinMaterial("m.mtrl", "m", new byte[10]) } };
        Check(MaterialJob.Plan(new[] { broken }, new[] { new Layer { Kind = LayerKind.Material, GroupKey = "x" } }, problems).Count == 0 && problems.Count == 1,
              "material: a damaged material is left out and named");
        var picture = new Layer { Kind = LayerKind.Mask, GroupKey = "body" };
        Check(MaterialJob.Plan(groups, new[] { picture }).Count == 0 && !picture.Fixed && new Layer { Kind = LayerKind.Material }.Fixed &&
              !new Layer { Kind = LayerKind.Material }.NeedsPicture, "material: picture layers change no material; a material layer needs no picture and is not moved");

        // ---- kept in the project
        var saved = JsonConvert.DeserializeObject<Layer>(JsonConvert.SerializeObject(new Layer { Kind = LayerKind.Material, Finish = FinishKind.Oily, DetailRepeat = 333f, Opacity = 0.8f }))!;
        Check(saved.Kind == LayerKind.Material && saved.Finish == FinishKind.Oily && saved.DetailRepeat == 333f && saved.Opacity == 0.8f, "material: a material layer is saved and opened again");
        Check((int)LayerKind.Material == 3, "material: the older kinds keep their numbers in saved projects");
    }

    /// <summary>Everything before the shader info block is the same.</summary>
    private static bool HeadKept(byte[] a, byte[] b)
    {
        int strings = BitConverter.ToUInt16(a, 8), dataSet = BitConverter.ToUInt16(a, 6), tex = a[12];
        var info = 16 + tex * 4 + strings + dataSet;
        return a.AsSpan(6, info - 6).SequenceEqual(b.AsSpan(6, info - 6));
    }
}
