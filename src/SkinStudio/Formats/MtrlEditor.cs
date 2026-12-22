using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SkinStudio.Formats;

/// <summary>
/// Changes the shader constants of a material file (.mtrl) and keeps everything else byte for byte: textures, colour
/// table, shader keys and samplers. Used for wet or oily skin (<see cref="Core.SkinFinish"/>).
/// </summary>
public static class MtrlEditor
{
    /// <summary>A shader constant: its id and its floats.</summary>
    public readonly record struct Constant(uint Id, float[] Values);

    /// <summary>Where the shader values start, and the counts, of a material.</summary>
    private readonly record struct Layout(int Info, int ValuesSize, int Keys, int Constants, int Samplers)
    {
        /// <summary>Start of the constants' table (after the info block and the shader keys).</summary>
        public int ConstantTable => Info + 12 + Keys * 8;
        public int SamplerTable => ConstantTable + Constants * 8;
        public int Values => SamplerTable + Samplers * 12;
    }

    private static Layout Read(byte[] data)
    {
        var r = new BinaryReader(new MemoryStream(data, false));
        r.ReadUInt32(); // version
        r.ReadUInt16(); // file size
        int dataSetSize = r.ReadUInt16();
        int stringTableSize = r.ReadUInt16();
        r.ReadUInt16(); // shader package name
        int textureCount = r.ReadByte(), uvSetCount = r.ReadByte(), colorSetCount = r.ReadByte(), additionalSize = r.ReadByte();
        var info = 16 + (textureCount + uvSetCount + colorSetCount) * 4 + stringTableSize + additionalSize + dataSetSize;
        r.BaseStream.Position = info;
        int valuesSize = r.ReadUInt16(), keys = r.ReadUInt16(), constants = r.ReadUInt16(), samplers = r.ReadUInt16();
        var layout = new Layout(info, valuesSize, keys, constants, samplers);
        if (layout.Values + valuesSize > data.Length)
            throw new InvalidDataException("material file is cut short");
        return layout;
    }

    /// <summary>The shader keys of a material (category id → value id), in file order.</summary>
    public static List<(uint Key, uint Value)> Keys(byte[] data)
    {
        var l = Read(data);
        var list = new List<(uint, uint)>(l.Keys);
        for (var i = 0; i < l.Keys; i++)
        {
            var at = l.Info + 12 + i * 8;
            list.Add((BitConverter.ToUInt32(data, at), BitConverter.ToUInt32(data, at + 4)));
        }
        return list;
    }

    /// <summary>skin.shpk's skin type key (Penumbra's MaterialExporter: no key = face).</summary>
    public const uint SkinTypeKey = 0x380CAED0;

    /// <summary>The name of a skin type value, for reports: face, body, Hrothgar (also TBSE) or emissive.</summary>
    public static string SkinTypeName(uint value) => value switch
    {
        0xF5673524 => "Face",
        0x2BDB45F1 => "Body",
        0x57FF3B64 => "Hrothgar",
        0x72E697CD => "Emissive",
        _ => $"0x{value:X8}",
    };

    /// <summary>The shader constants of a material, in file order.</summary>
    public static List<Constant> Constants(byte[] data)
    {
        var l = Read(data);
        var list = new List<Constant>(l.Constants);
        for (var i = 0; i < l.Constants; i++)
        {
            var at = l.ConstantTable + i * 8;
            var id = BitConverter.ToUInt32(data, at);
            int offset = BitConverter.ToUInt16(data, at + 4), size = BitConverter.ToUInt16(data, at + 6);
            var values = new float[size / 4];
            for (var k = 0; k < values.Length; k++)
                values[k] = offset + k * 4 + 4 <= l.ValuesSize ? BitConverter.ToSingle(data, l.Values + offset + k * 4) : 0f;
            list.Add(new Constant(id, values));
        }
        return list;
    }

    /// <summary>
    /// A copy of the material with these constants set (added at the end when missing) or, for a null value, removed.
    /// The others keep their order and values; the shader values are written again packed in that order.
    /// </summary>
    public static byte[] WithConstants(byte[] data, IReadOnlyDictionary<uint, float[]?> changes)
    {
        var l = Read(data);
        var constants = Constants(data);
        var result = new List<Constant>();
        var done = new HashSet<uint>();
        foreach (var c in constants)
        {
            if (!changes.TryGetValue(c.Id, out var v))
                result.Add(c);
            else if (v != null && done.Add(c.Id))
                result.Add(new Constant(c.Id, v));
            done.Add(c.Id);
        }
        foreach (var (id, v) in changes)
            if (v != null && !done.Contains(id))
                result.Add(new Constant(id, v));

        var valuesSize = 0;
        foreach (var c in result)
            valuesSize += c.Values.Length * 4;
        if (valuesSize > ushort.MaxValue || result.Count > ushort.MaxValue)
            throw new InvalidDataException("too many shader values");

        using var ms = new MemoryStream(data.Length + 64);
        var w = new BinaryWriter(ms);
        // Everything up to the info block, then the shader keys.
        w.Write(data, 0, l.Info);
        w.Write((ushort)valuesSize);
        w.Write((ushort)l.Keys);
        w.Write((ushort)result.Count);
        w.Write((ushort)l.Samplers);
        w.Write(data, l.Info + 8, 4 + l.Keys * 8); // material flags and shader keys
        var offset = 0;
        foreach (var c in result)
        {
            w.Write(c.Id);
            w.Write((ushort)offset);
            w.Write((ushort)(c.Values.Length * 4));
            offset += c.Values.Length * 4;
        }
        w.Write(data, l.SamplerTable, l.Samplers * 12);
        foreach (var c in result)
            foreach (var f in c.Values)
                w.Write(f);
        // Anything after the shader values stays as it was.
        var tail = l.Values + l.ValuesSize;
        w.Write(data, tail, data.Length - tail);
        var bytes = ms.ToArray();
        // The header's file size (16 bits: the game does not rely on it for large files).
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 2), (ushort)(bytes.Length & 0xFFFF));
        return bytes;
    }

    /// <summary>
    /// A copy of the material reading other textures: <paramref name="paths"/> goes from a texture's game path (as
    /// <see cref="MtrlReader"/> gives it) to the new one. The new names go at the end of the names; nothing else changes.
    /// </summary>
    public static byte[] WithTextures(byte[] data, IReadOnlyDictionary<string, string> paths)
    {
        Read(data); // a file cut short is told before anything is written
        int stringSize = BitConverter.ToUInt16(data, 8);
        int textures = data[12], stringsAt = 16 + (textures + data[13] + data[14]) * 4;
        var strings = new List<byte>(data[stringsAt..(stringsAt + stringSize)]);
        var head = data[..stringsAt];
        for (var i = 0; i < textures; i++)
        {
            int at = 16 + i * 4, offset = BitConverter.ToUInt16(data, at), flags = BitConverter.ToUInt16(data, at + 2);
            var end = offset < stringSize ? Array.IndexOf(data, (byte)0, stringsAt + offset, stringSize - offset) : -1;
            if (end < 0)
                continue;
            var path = Encoding.UTF8.GetString(data, stringsAt + offset, end - stringsAt - offset);
            var slash = path.LastIndexOf('/') + 1;
            if (!paths.TryGetValue((flags & 0x8000) != 0 ? path[..slash] + "--" + path[slash..] : path, out var to))
                continue;
            BitConverter.TryWriteBytes(head.AsSpan(at, 2), checked((ushort)strings.Count));
            BitConverter.TryWriteBytes(head.AsSpan(at + 2, 2), (ushort)(flags & ~0x8000)); // the new name is the whole name
            strings.AddRange(Encoding.UTF8.GetBytes(to));
            strings.Add(0);
        }
        while (strings.Count % 4 != 0)
            strings.Add(0);
        BitConverter.TryWriteBytes(head.AsSpan(8, 2), checked((ushort)strings.Count));
        var rest = stringsAt + stringSize;
        var bytes = new byte[head.Length + strings.Count + data.Length - rest];
        head.CopyTo(bytes, 0);
        strings.CopyTo(bytes, head.Length);
        Array.Copy(data, rest, bytes, head.Length + strings.Count, data.Length - rest);
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 2), (ushort)(bytes.Length & 0xFFFF));
        return bytes;
    }
}
