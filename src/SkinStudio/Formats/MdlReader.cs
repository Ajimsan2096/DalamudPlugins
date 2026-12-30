using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using SkinStudio.Core;

namespace SkinStudio.Formats;

public sealed class MdlMesh
{
    public required int MaterialIndex { get; init; }
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uvs { get; init; }
    public Vector2[]? Uvs2 { get; init; }
    public required int[] Indices { get; init; }
    public VertexSkin? Skin { get; init; }
    /// <summary>Its pieces, as ranges of <see cref="Indices"/>, with the attributes each needs to be drawn. Empty if they can't be told apart.</summary>
    public List<MdlPiece> Pieces { get; init; } = new();

    /// <summary>The indices without the pieces that have a hidden attribute.</summary>
    public int[] IndicesWithout(Func<string, bool> hidden)
    {
        if (!Pieces.Any(p => p.Attributes.Any(hidden)))
            return Indices;
        var keep = new List<int>();
        foreach (var p in Pieces.Where(p => !p.Attributes.Any(hidden)))
            keep.AddRange(Indices.AsSpan(p.Start, p.Count));
        return keep.ToArray();
    }
}

public sealed record MdlPiece(int Start, int Count, string[] Attributes);

public sealed class MdlData
{
    public required List<MdlMesh> Meshes { get; init; }
    public required string[] MaterialNames { get; init; }
    public string[] BoneNames { get; init; } = Array.Empty<string>();
}

public static class MdlReader
{
    private const int UsagePosition = 0, UsageBlendWeights = 1, UsageBlendIndices = 2, UsageNormal = 3, UsageUv = 4;
    private const int TSingle1 = 0, TSingle2 = 1, TSingle3 = 2, TSingle4 = 3, TUByte4 = 5, TShort2 = 6, TShort4 = 7,
        TUByte4N = 8, TShort2N = 9, TShort4N = 10, THalf2 = 13, THalf4 = 14, TUShort4 = 17;

    /// <summary>
    /// Far over any model of the game. Models come from mods, and their meshes can share the same bytes: without a limit
    /// a small file could ask for all the memory there is.
    /// </summary>
    private const int MaxMeshes = 4096, MaxVertices = 8_000_000, MaxIndices = 48_000_000, MaxPieces = 1 << 18, MaxTable = 1024, MaxName = 1024;
    private const float MaxPosition = 1000f, MaxUv = 64f;

    private readonly record struct Element(int Stream, int Offset, int Type, int Usage, int UsageIndex);

    public static MdlData Read(byte[] data)
    {
        var r = new BinaryReader(new MemoryStream(data, false));
        var version = r.ReadUInt32();
        if ((version & 0xFFFF) is not (5 or 6))
            throw new InvalidDataException($"unsupported model version 0x{version:X8}");
        r.ReadUInt32();
        r.ReadUInt32();
        int declCount = r.ReadUInt16();
        r.ReadUInt16();
        var vertexOffset = new uint[3];
        var indexOffset = new uint[3];
        for (var i = 0; i < 3; i++) vertexOffset[i] = r.ReadUInt32();
        for (var i = 0; i < 3; i++) indexOffset[i] = r.ReadUInt32();
        r.BaseStream.Position += 12 + 12 + 4;

        var decls = new List<Element>[declCount];
        for (var d = 0; d < declCount; d++)
        {
            decls[d] = new List<Element>();
            var end = false;
            for (var e = 0; e < 17; e++)
            {
                var el = r.ReadBytes(8);
                if (el[0] == 0xFF)
                    end = true;
                if (!end)
                    decls[d].Add(new Element(el[0], el[1], el[2], el[3], el[4]));
            }
        }

        r.ReadUInt16();
        r.ReadUInt16();
        var stringSize = (int)r.ReadUInt32();
        if (stringSize < 0 || stringSize > data.Length)
            throw new InvalidDataException("the model is cut short");
        var strings = r.ReadBytes(stringSize);

        r.ReadSingle();
        int meshCount = r.ReadUInt16(), attributeCount = r.ReadUInt16(), submeshCount = r.ReadUInt16(), materialCount = r.ReadUInt16();
        int boneCount = r.ReadUInt16(), boneTableCount = r.ReadUInt16();
        if (meshCount > MaxMeshes)
            throw new InvalidDataException($"too many meshes: {meshCount}");
        r.BaseStream.Position += 2 * 3;
        r.ReadByte();
        r.ReadByte();
        int elementIdCount = r.ReadUInt16();
        int terrainShadowMeshCount = r.ReadByte();
        var flags2 = r.ReadByte();
        r.BaseStream.Position += 4 + 4 + 2;
        int terrainShadowSubmeshCount = r.ReadUInt16();
        r.BaseStream.Position += 4 + 6 + 6;

        r.BaseStream.Position += elementIdCount * 32;
        var lodMeshIndex = new int[3];
        var lodMeshCount = new int[3];
        for (var i = 0; i < 3; i++)
        {
            lodMeshIndex[i] = r.ReadUInt16();
            lodMeshCount[i] = r.ReadUInt16();
            r.BaseStream.Position += 60 - 4;
        }
        if ((flags2 & 0x10) != 0)
            r.BaseStream.Position += 3 * 40;

        var meshes = new (int VertexCount, int IndexCount, int Material, int BoneTable, uint StartIndex, uint[] VbOffset, byte[] Stride, int Piece, int PieceCount)[meshCount];
        for (var m = 0; m < meshCount; m++)
        {
            int vc = r.ReadUInt16();
            r.ReadUInt16();
            var ic = (int)r.ReadUInt32();
            int mat = r.ReadUInt16();
            int piece = r.ReadUInt16(), pieceCount = r.ReadUInt16();
            int boneTable = r.ReadUInt16();
            var start = r.ReadUInt32();
            var vb = new[] { r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32() };
            var stride = r.ReadBytes(3);
            r.ReadByte();
            meshes[m] = (vc, ic, mat, boneTable, start, vb, stride, piece, pieceCount);
        }
        var attributes = new string[attributeCount];
        for (var i = 0; i < attributeCount; i++)
            attributes[i] = ReadString(strings, (int)r.ReadUInt32());
        r.BaseStream.Position += terrainShadowMeshCount * 20;
        var pieces = new (uint Start, uint Count, uint Mask)[submeshCount];
        for (var i = 0; i < submeshCount; i++)
        {
            pieces[i] = (r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32());
            r.BaseStream.Position += 4;
        }
        r.BaseStream.Position += terrainShadowSubmeshCount * 12;
        var materialNames = new string[materialCount];
        for (var i = 0; i < materialCount; i++)
            materialNames[i] = ReadString(strings, (int)r.ReadUInt32());
        var (boneNames, boneTables) = ReadBones(r, strings, version & 0xFFFF, boneCount, boneTableCount);

        var first = lodMeshCount[0] > 0 ? lodMeshIndex[0] : 0;
        var count = lodMeshCount[0] > 0 ? lodMeshCount[0] : meshCount;
        var result = new List<MdlMesh>();
        long vertices = 0, indices = 0;
        var piecesLeft = MaxPieces;
        for (var m = first; m < first + count && m < meshCount; m++)
        {
            var mesh = meshes[m];
            if (mesh.VertexCount == 0 || mesh.IndexCount < 3 || m >= declCount)
                continue;
            vertices += mesh.VertexCount;
            indices += mesh.IndexCount;
            if (vertices > MaxVertices || indices > MaxIndices)
                throw new InvalidDataException("the model is too big");
            var ib = (long)indexOffset[0] + mesh.StartIndex * 2L;
            if (ib + mesh.IndexCount / 3 * 3 * 2L > data.Length)
                throw new InvalidDataException("index data out of range");
            var pos = new Vector3[mesh.VertexCount];
            var nrm = new Vector3[mesh.VertexCount];
            var uv = new Vector2[mesh.VertexCount];
            Vector2[]? uv2 = null;
            bool hasPos = false, hasUv = false;
            var skin = ReadSkin(data, decls[m], vertexOffset[0], mesh.VbOffset, mesh.Stride, mesh.VertexCount,
                                mesh.BoneTable < boneTables.Length ? boneTables[mesh.BoneTable] : null, boneNames);
            foreach (var el in decls[m])
            {
                if (el.Stream > 2 || !(el.Usage == UsagePosition || el.Usage == UsageNormal || el.Usage == UsageUv && el.UsageIndex == 0))
                    continue;
                var baseOffset = (long)vertexOffset[0] + mesh.VbOffset[el.Stream] + el.Offset;
                int stride = mesh.Stride[el.Stream];
                for (var v = 0; v < mesh.VertexCount; v++)
                {
                    var at = baseOffset + (long)v * stride;
                    if (at < 0 || at + Size(el.Type) > data.Length)
                        throw new InvalidDataException("vertex data out of range");
                    var value = Bounded(Decode(data, (int)at, el.Type), el.Usage == UsageUv ? MaxUv : MaxPosition);
                    switch (el.Usage)
                    {
                        case UsagePosition: pos[v] = new Vector3(value.X, value.Y, value.Z); break;
                        case UsageNormal: nrm[v] = el.Type is TUByte4N ? new Vector3(value.X, value.Y, value.Z) * 2 - Vector3.One : new Vector3(value.X, value.Y, value.Z); break;
                        default:
                            uv[v] = new Vector2(value.X, value.Y);
                            if (el.Type is TSingle4 or THalf4 or TShort4N or TShort4)
                                (uv2 ??= new Vector2[mesh.VertexCount])[v] = new Vector2(value.Z, value.W);
                            break;
                    }
                }
                hasPos |= el.Usage == UsagePosition;
                hasUv |= el.Usage == UsageUv;
            }
            if (!hasPos || !hasUv)
                continue;
            var idx = new int[mesh.IndexCount / 3 * 3];
            for (var i = 0; i < idx.Length; i++)
            {
                idx[i] = BitConverter.ToUInt16(data, (int)(ib + i * 2));
                if (idx[i] >= mesh.VertexCount)
                    throw new InvalidDataException("vertex index out of range");
            }
            result.Add(new MdlMesh { MaterialIndex = mesh.Material, Positions = pos, Normals = nrm, Uvs = uv, Indices = idx, Skin = skin, Uvs2 = uv2,
                                     Pieces = PiecesOf(mesh.StartIndex, idx.Length, pieces, mesh.Piece, mesh.PieceCount, attributes, ref piecesLeft) });
        }
        return new MdlData { Meshes = result, MaterialNames = materialNames, BoneNames = boneNames };
    }

    /// <summary>The pieces of a mesh, or none unless they cover it one after another: then it is drawn whole.</summary>
    private static List<MdlPiece> PiecesOf(uint meshStart, int meshCount, (uint Start, uint Count, uint Mask)[] all, int first, int count, string[] attributes, ref int left)
    {
        var result = new List<MdlPiece>();
        if ((left -= count) < 0)
            return result;
        long at = 0;
        for (var i = first; i < first + count; i++)
        {
            if (i >= all.Length || all[i].Start - (long)meshStart != at || all[i].Count % 3 != 0 || at + all[i].Count > meshCount)
                return new();
            var mask = all[i].Mask;
            result.Add(new MdlPiece((int)at, (int)all[i].Count, attributes.Take(32).Where((_, a) => (mask >> a & 1) != 0).ToArray()));
            at += all[i].Count;
        }
        return at == meshCount ? result : new();
    }

    private static (string[] Names, ushort[][] Tables) ReadBones(BinaryReader r, byte[] strings, uint version, int boneCount, int tableCount)
    {
        try
        {
            var names = new string[boneCount];
            for (var i = 0; i < boneCount; i++)
                names[i] = ReadString(strings, (int)r.ReadUInt32());
            var tables = new ushort[tableCount][];
            if (version == 5)
                for (var t = 0; t < tableCount; t++)
                {
                    var slots = new ushort[64];
                    for (var i = 0; i < 64; i++)
                        slots[i] = r.ReadUInt16();
                    int count = r.ReadByte();
                    r.BaseStream.Position += 3;
                    tables[t] = slots[..Math.Min(count, 64)];
                }
            else
            {
                var entries = r.BaseStream.Position;
                for (var t = 0; t < tableCount; t++)
                {
                    r.BaseStream.Position = entries + t * 4L;
                    var at = r.BaseStream.Position;
                    int offset = r.ReadUInt16(), size = r.ReadUInt16();
                    if (size > MaxTable)
                    {
                        tables[t] = Array.Empty<ushort>();
                        continue;
                    }
                    r.BaseStream.Position = at + offset * 4L;
                    var table = new ushort[size];
                    for (var i = 0; i < size; i++)
                        table[i] = r.ReadUInt16();
                    tables[t] = table;
                }
            }
            return (names, tables);
        }
        catch (EndOfStreamException)
        {
            return (Array.Empty<string>(), Array.Empty<ushort[]>());
        }
    }

    private static VertexSkin? ReadSkin(byte[] data, List<Element> decl, uint vertexStart, uint[] vbOffset, byte[] strides, int vertexCount, ushort[]? table, string[] boneNames)
    {
        if (table == null || table.Length == 0 || boneNames.Length == 0)
            return null;
        Element? weights = null, indices = null;
        foreach (var el in decl)
            if (el.Stream <= 2 && el.UsageIndex == 0)
            {
                if (el.Usage == UsageBlendWeights) weights = el;
                else if (el.Usage == UsageBlendIndices) indices = el;
            }
        if (weights is not { } w || indices is not { } ix)
            return null;
        var influences = ix.Type is TUShort4 or TShort4 ? 8 : ix.Type is TUByte4 or TUByte4N ? 4 : 0;
        var weightBytes = w.Type is TUShort4 or TShort4 ? 8 : w.Type is TUByte4N or TUByte4 ? 4 : 0;
        if (influences == 0 || weightBytes != influences)
            return null;
        var bones = new string[table.Length];
        for (var i = 0; i < table.Length; i++)
            bones[i] = table[i] < boneNames.Length ? boneNames[table[i]] : string.Empty;
        var outIndices = new byte[vertexCount * influences];
        var outWeights = new float[vertexCount * influences];
        long wBase = vertexStart + vbOffset[w.Stream] + w.Offset, iBase = vertexStart + vbOffset[ix.Stream] + ix.Offset;
        for (var v = 0; v < vertexCount; v++)
        {
            long wa = wBase + (long)v * strides[w.Stream], ia = iBase + (long)v * strides[ix.Stream];
            if (wa < 0 || ia < 0 || wa + influences > data.Length || ia + influences > data.Length)
                return null;
            for (var k = 0; k < influences; k++)
            {
                outWeights[v * influences + k] = data[wa + k] / 255f;
                outIndices[v * influences + k] = data[ia + k];
            }
        }
        return new VertexSkin { Bones = bones, Influences = influences, Indices = outIndices, Weights = outWeights };
    }

    private static string ReadString(byte[] strings, int offset)
    {
        if (offset < 0 || offset >= strings.Length)
            return string.Empty;
        var longest = Math.Min(MaxName, strings.Length - offset);
        var end = Array.IndexOf(strings, (byte)0, offset, longest);
        return Encoding.UTF8.GetString(strings, offset, end < 0 ? longest : end - offset);
    }

    /// <summary>The same numbers when they make sense: not a number, or kilometres away, would break the sums done with them later.</summary>
    private static Vector4 Bounded(Vector4 v, float max)
    {
        float One(float f) => float.IsFinite(f) ? Math.Clamp(f, -max, max) : 0f;
        return new Vector4(One(v.X), One(v.Y), One(v.Z), One(v.W));
    }

    private static int Size(int type) => type switch
    {
        TSingle1 => 4, TSingle2 => 8, TSingle3 => 12, TSingle4 => 16, TShort4 or TShort4N or THalf4 => 8, _ => 4,
    };

    private static float Half(byte[] d, int at) => (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(d, at));

    private static Vector4 Decode(byte[] d, int at, int type) => type switch
    {
        TSingle1 => new Vector4(BitConverter.ToSingle(d, at), 0, 0, 1),
        TSingle2 => new Vector4(BitConverter.ToSingle(d, at), BitConverter.ToSingle(d, at + 4), 0, 1),
        TSingle3 => new Vector4(BitConverter.ToSingle(d, at), BitConverter.ToSingle(d, at + 4), BitConverter.ToSingle(d, at + 8), 1),
        TSingle4 => new Vector4(BitConverter.ToSingle(d, at), BitConverter.ToSingle(d, at + 4), BitConverter.ToSingle(d, at + 8), BitConverter.ToSingle(d, at + 12)),
        THalf2 => new Vector4(Half(d, at), Half(d, at + 2), 0, 1),
        THalf4 => new Vector4(Half(d, at), Half(d, at + 2), Half(d, at + 4), Half(d, at + 6)),
        TUByte4N => new Vector4(d[at] / 255f, d[at + 1] / 255f, d[at + 2] / 255f, d[at + 3] / 255f),
        TUByte4 => new Vector4(d[at], d[at + 1], d[at + 2], d[at + 3]),
        TShort2 => new Vector4(BitConverter.ToInt16(d, at), BitConverter.ToInt16(d, at + 2), 0, 1),
        TShort4 => new Vector4(BitConverter.ToInt16(d, at), BitConverter.ToInt16(d, at + 2), BitConverter.ToInt16(d, at + 4), BitConverter.ToInt16(d, at + 6)),
        TShort2N => new Vector4(BitConverter.ToInt16(d, at) / 32767f, BitConverter.ToInt16(d, at + 2) / 32767f, 0, 1),
        TShort4N => new Vector4(BitConverter.ToInt16(d, at) / 32767f, BitConverter.ToInt16(d, at + 2) / 32767f,
                                BitConverter.ToInt16(d, at + 4) / 32767f, BitConverter.ToInt16(d, at + 6) / 32767f),
        _ => throw new InvalidDataException($"vertex type {type} is not supported"),
    };
}
