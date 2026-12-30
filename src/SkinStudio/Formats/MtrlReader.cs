using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace SkinStudio.Formats;

public enum TextureRole
{
    Other,
    Diffuse,
    Normal,
    Mask,
    Index,
}

public sealed record MtrlTexture(string GamePath, TextureRole Role);

public sealed class MtrlData
{
    public required string ShaderPackage { get; init; }
    public required List<MtrlTexture> Textures { get; init; }
    public byte[] Raw { get; init; } = Array.Empty<byte>();
    public Vector3[] RowColors { get; init; } = Array.Empty<Vector3>();

    public bool IsSkin => ShaderPackage.Equals("skin.shpk", StringComparison.OrdinalIgnoreCase);
}

public static class MtrlReader
{
    public const uint SamplerNormal = 0x0C5EC1F1;
    public const uint SamplerDiffuse = 0x115306BE;
    public const uint SamplerMask = 0x8A4E82B6;
    public const uint SamplerIndex = 0x565F8FD8;

    public static MtrlData Read(byte[] data)
    {
        var r = new BinaryReader(new MemoryStream(data, false));
        r.ReadUInt32();
        r.ReadUInt16();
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

        r.ReadUInt16();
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

    private static Vector3[] RowColorsOf(byte[] set)
    {
        var (rows, halves) = set.Length >= 2048 ? (32, 32) : set.Length >= 512 ? (16, 16) : (0, 0);
        var result = new Vector3[rows];
        for (var i = 0; i < rows; i++)
        {
            var at = i * halves * 2;
            float H(int k) => (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(set, at + k * 2));
            result[i] = new Vector3(H(0), H(1), H(2));
        }
        return result;
    }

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
