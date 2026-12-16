using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SkinStudio.Formats;

/// <summary>What a texture is for in a material (from the sampler that reads it).</summary>
public enum TextureRole
{
    Other,
    Diffuse,
    Normal,
    Mask,
    /// <summary>Gear's index texture: which colour table row each texel uses (red: the pair of rows, green: between them).</summary>
    Index,
}

/// <summary>A texture a material uses: its game path and what it is for.</summary>
public sealed record MtrlTexture(string GamePath, TextureRole Role);

/// <summary>A material file (.mtrl): its shader package and textures.</summary>
public sealed class MtrlData
{
    public required string ShaderPackage { get; init; }
    public required List<MtrlTexture> Textures { get; init; }
    /// <summary>The file as read, to write a changed copy (<see cref="MtrlEditor"/>).</summary>
    public byte[] Raw { get; init; } = Array.Empty<byte>();
    /// <summary>The diffuse colour of each colour table row (linear, as the game stores it); empty without a table.</summary>
    public System.Numerics.Vector3[] RowColors { get; init; } = Array.Empty<System.Numerics.Vector3>();

    /// <summary>True for the skin shader (body, hands, legs, feet and the skin parts of gear).</summary>
    public bool IsSkin => ShaderPackage.Equals("skin.shpk", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads the shader package name and the textures of a material, with their roles.</summary>
public static class MtrlReader
{
    public const uint SamplerNormal = 0x0C5EC1F1;
    public const uint SamplerDiffuse = 0x115306BE;
    public const uint SamplerMask = 0x8A4E82B6;
    public const uint SamplerIndex = 0x565F8FD8;

    public static MtrlData Read(byte[] data)
    {
        var r = new BinaryReader(new MemoryStream(data, false));
        r.ReadUInt32(); // version
        r.ReadUInt16(); // file size
        int dataSetSize = r.ReadUInt16();
        int stringTableSize = r.ReadUInt16();
        int shaderNameOffset = r.ReadUInt16();
        int textureCount = r.ReadByte(), uvSetCount = r.ReadByte(), colorSetCount = r.ReadByte(), additionalSize = r.ReadByte();

        var texOffsets = new (int Offset, int Flags)[textureCount];
        for (var i = 0; i < textureCount; i++)
            texOffsets[i] = (r.ReadUInt16(), r.ReadUInt16());
        r.BaseStream.Position += (uvSetCount + colorSetCount) * 4;
        var strings = r.ReadBytes(stringTableSize);
        r.BaseStream.Position += additionalSize;
        var rowColors = RowColorsOf(r.ReadBytes(dataSetSize));

        // Material header, then shader keys, constants and samplers.
        r.ReadUInt16(); // shader value list size
        int keyCount = r.ReadUInt16(), constantCount = r.ReadUInt16(), samplerCount = r.ReadUInt16();
        r.ReadUInt16();
        r.ReadUInt16();
        r.BaseStream.Position += keyCount * 8 + constantCount * 8;
        var roles = new TextureRole[textureCount];
        for (var i = 0; i < samplerCount; i++)
        {
            var id = r.ReadUInt32();
            r.ReadUInt32();
            int tex = r.ReadByte();
            r.BaseStream.Position += 3;
            if (tex < textureCount)
                roles[tex] = id switch
                {
                    SamplerDiffuse => TextureRole.Diffuse,
                    SamplerNormal => TextureRole.Normal,
                    SamplerMask => TextureRole.Mask,
                    SamplerIndex => TextureRole.Index,
                    _ => roles[tex],
                };
        }

        var textures = new List<MtrlTexture>();
        for (var i = 0; i < textureCount; i++)
        {
            var path = ReadString(strings, texOffsets[i].Offset);
            // Flag 0x8000: the game loads the "--" variant of the file name (the DX11 version).
            if ((texOffsets[i].Flags & 0x8000) != 0)
            {
                var slash = path.LastIndexOf('/') + 1;
                path = path[..slash] + "--" + path[slash..];
            }
            if (path.Length > 0)
                textures.Add(new MtrlTexture(path, roles[i] != TextureRole.Other ? roles[i] : RoleFromName(path)));
        }
        return new MtrlData { ShaderPackage = ReadString(strings, shaderNameOffset), Textures = textures, Raw = data, RowColors = rowColors };
    }

    /// <summary>
    /// The diffuse colour of each row of the colour table at the start of the data set: Dawntrail's 32 rows of 32
    /// half floats (2048 bytes), or the older 16 rows of 16 (512 bytes); a dye table may follow. Each row starts with
    /// its diffuse red, green and blue.
    /// </summary>
    private static System.Numerics.Vector3[] RowColorsOf(byte[] set)
    {
        var (rows, halves) = set.Length >= 2048 ? (32, 32) : set.Length >= 512 ? (16, 16) : (0, 0);
        var result = new System.Numerics.Vector3[rows];
        for (var i = 0; i < rows; i++)
        {
            var at = i * halves * 2;
            float H(int k) => (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(set, at + k * 2));
            result[i] = new System.Numerics.Vector3(H(0), H(1), H(2));
        }
        return result;
    }

    /// <summary>The role from the file name when no sampler says it (_base/_d, _norm/_n, _mask/_m).</summary>
    public static TextureRole RoleFromName(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (name.EndsWith("_base") || name.EndsWith("_d"))
            return TextureRole.Diffuse;
        if (name.EndsWith("_norm") || name.EndsWith("_n"))
            return TextureRole.Normal;
        if (name.EndsWith("_mask") || name.EndsWith("_m"))
            return TextureRole.Mask;
        if (name.EndsWith("_id"))
            return TextureRole.Index;
        return TextureRole.Other;
    }

    private static string ReadString(byte[] strings, int offset)
    {
        if (offset < 0 || offset >= strings.Length)
            return string.Empty;
        var end = Array.IndexOf(strings, (byte)0, offset);
        return Encoding.UTF8.GetString(strings, offset, (end < 0 ? strings.Length : end) - offset);
    }
}
