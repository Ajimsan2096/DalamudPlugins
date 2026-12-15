using DalamudPlugins.Shared.Textures;
using System;
using System.Numerics;
using SkinStudio.Formats;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class FormatTests
{
    public static void Run()
    {
        var pos = new[] { new Vector3(0, 1, 2), new Vector3(3, 4, 5), new Vector3(-1, 0.5f, 0.25f) };
        var nrm = new[] { Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY };
        var uv = new[] { new Vector2(0.25f, 0.5f), new Vector2(1f, 0f), new Vector2(0.5f, -0.75f) };
        foreach (var extra in new[] { false, true })
        {
            var mdl = MdlReader.Read(Builders.Mdl(pos, nrm, uv, new ushort[] { 0, 1, 2 }, "/mt_c0201b0001_a.mtrl", extra));
            var tag = extra ? " (with extra LODs)" : string.Empty;
            Check(mdl.Meshes.Count == 1, "model: one mesh" + tag);
            Check(mdl.MaterialNames.Length == 1 && mdl.MaterialNames[0] == "/mt_c0201b0001_a.mtrl", "model: material name" + tag);
            var m = mdl.Meshes[0];
            Check(m.Positions[1] == new Vector3(3, 4, 5) && m.Positions[2] == new Vector3(-1, 0.5f, 0.25f), "model: positions" + tag);
            Check(Near(m.Normals[1].X, 1) && Near(m.Normals[2].Y, -1), "model: normals" + tag);
            Check(Near(m.Uvs[0].X, 0.25f) && Near(m.Uvs[0].Y, 0.5f) && Near(m.Uvs[2].Y, -0.75f), "model: texture coordinates" + tag);
            Check(m.Indices.Length == 3 && m.Indices[1] == 1, "model: indices" + tag);
        }

        var mtrl = MtrlReader.Read(Builders.Mtrl("skin.shpk",
            ("chara/human/c0201/obj/body/b0001/texture/c0201b0001_base.tex", MtrlReader.SamplerDiffuse, false),
            ("chara/human/c0201/obj/body/b0001/texture/c0201b0001_norm.tex", MtrlReader.SamplerNormal, false),
            ("chara/human/c0201/obj/body/b0001/texture/c0201b0001_mask.tex", 0, true)));
        Check(mtrl.IsSkin, "material: skin shader");
        Check(mtrl.Textures.Count == 3 && mtrl.Textures[0].Role == TextureRole.Diffuse && mtrl.Textures[1].Role == TextureRole.Normal,
              "material: roles from samplers");
        Check(mtrl.Textures[2].Role == TextureRole.Mask && mtrl.Textures[2].GamePath.EndsWith("/--c0201b0001_mask.tex"),
              "material: role from the name, DX11 flag adds --");
        Check(!MtrlReader.Read(Builders.Mtrl("character.shpk", ("a/b_d.tex", 0, false))).IsSkin, "material: other shaders are not skin");

        // Texture writer: read back with the shared reader, mip chain sizes in the header.
        var img = new RgbaImage { Width = 8, Height = 4, Pixels = new byte[8 * 4 * 4] };
        for (var i = 0; i < img.Pixels.Length; i++) img.Pixels[i] = (byte)(i * 7);
        var bytes = TexWriter.ToBytes(img);
        var back = TexReader.Read(bytes);
        Check(back.Width == 8 && back.Height == 4 && back.Pixels.AsSpan().SequenceEqual(img.Pixels), "texture: written and read back the same");
        Check(bytes[14] == 4, "texture: 4 mip levels for 8×4");
        Check(bytes.Length == 80 + (8 * 4 + 4 * 2 + 2 * 1 + 1 * 1) * 4, "texture: file size with mips");
    }
}
