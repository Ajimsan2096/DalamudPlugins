using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SkinStudio.Formats;

/// <summary>
/// Gives each side of a model its own half of the texture. The game's faces hold half a face in their texture and draw
/// it on both halves; here the first texture coordinates of the character's left side (+x) move to the left half of a
/// texture twice as wide, and those of the right side to its right half: u → u/2, and u/2 + ½. With the texture's old
/// picture in both halves the model looks exactly as before, and each side can be painted on its own.
/// <para>
/// Everything else stays byte for byte: positions, weights, tangents (u still runs the same way on both sides, so
/// normal maps need no change), the second coordinates (face paint), bones, attributes. A vertex both sides use (the
/// middle line) is copied, one for each; the vertices of shapes (the game's face options) are split the same way, and
/// so is every level of detail. The new vertices go right after each mesh's own and the offsets after them move along.
/// </para>
/// </summary>
public static class MdlSideSplitter
{
    private const int HeaderSize = 0x44, DeclSize = 17 * 8, MeshSize = 36, LodSize = 60;
    private const int UsagePosition = 0, UsageUv = 4;
    /// <summary>How far past the texture's edge a coordinate may go and still count as on it.</summary>
    private const float Edge = 0.02f;

    private sealed class Mesh
    {
        public int At, Lod = -1, Vertices, Indices, Material;
        public uint Start;
        public readonly uint[] Offset = new uint[3];
        public readonly byte[] Stride = new byte[3];
        public (int Stream, int Offset, int Type)? Position, Uv;
        /// <summary>Per triangle: its side (0 left, 1 right) and the whole repeat its coordinates are in.</summary>
        public (int Side, int Repeat)[]? Triangles;
        /// <summary>The copies made: the vertex each one is of.</summary>
        public readonly List<int> Copies = new();
        public readonly Dictionary<(int Vertex, int Side, int Repeat), int> Where = new();
        public readonly HashSet<int> Taken = new();
    }

    /// <summary>
    /// A copy of the model with the meshes of these materials split. Throws <see cref="InvalidDataException"/> when the
    /// model is laid out in a way that can't be split safely.
    /// </summary>
    public static byte[] Split(byte[] source, IReadOnlySet<int> materials)
    {
        var d = (byte[])source.Clone();
        int U16(long at) => at >= 0 && at + 2 <= d.Length ? BitConverter.ToUInt16(d, (int)at) : throw Bad("cut short");
        uint U32(long at) => at >= 0 && at + 4 <= d.Length ? BitConverter.ToUInt32(d, (int)at) : throw Bad("cut short");
        void Put16(long at, int v) => BitConverter.TryWriteBytes(d.AsSpan((int)at, 2), checked((ushort)v));
        void Put32(long at, uint v) => BitConverter.TryWriteBytes(d.AsSpan((int)at, 4), v);

        // ---- headers (the same walk as MdlReader)
        var version = U32(0) & 0xFFFF;
        if (version is not (5 or 6))
            throw Bad("unknown version");
        var declCount = U16(12);
        long stringsAt = HeaderSize + (long)declCount * DeclSize;
        var stringSize = U32(stringsAt + 4);
        var model = stringsAt + 8 + stringSize;
        int meshCount = U16(model + 4), attributes = U16(model + 6), submeshes = U16(model + 8), materialCount = U16(model + 10),
            bones = U16(model + 12), boneTables = U16(model + 14), shapeCount = U16(model + 16), shapeMeshCount = U16(model + 18), shapeValueCount = U16(model + 20);
        int elementIds = U16(model + 24), terrainMeshes = d[model + 26], flags2 = d[model + 27], terrainSubmeshes = U16(model + 38);
        var lods = model + 56 + elementIds * 32L;
        var meshesAt = lods + 3 * LodSize + ((flags2 & 0x10) != 0 ? 3 * 40 : 0);

        var vertexStart = new long[3];
        var indexStart = new long[3];
        for (var i = 0; i < 3; i++)
        {
            vertexStart[i] = U32(16 + i * 4);
            indexStart[i] = U32(28 + i * 4);
        }

        // ---- meshes, and the level of detail each belongs to
        var meshes = new Mesh[meshCount];
        for (var m = 0; m < meshCount; m++)
        {
            var at = (int)(meshesAt + m * MeshSize);
            var mesh = meshes[m] = new Mesh { At = at, Vertices = U16(at), Indices = checked((int)U32(at + 4)), Material = U16(at + 8), Start = U32(at + 16) };
            for (var s = 0; s < 3; s++)
            {
                mesh.Offset[s] = U32(at + 20 + s * 4);
                mesh.Stride[s] = d[at + 32 + s];
            }
            if (m >= declCount)
                continue;
            for (var e = 0; e < 17; e++)
            {
                var el = HeaderSize + m * DeclSize + e * 8;
                if (d[el] == 0xFF)
                    break;
                if (d[el] > 2 || d[el + 4] != 0)
                    continue;
                if (d[el + 3] == UsagePosition)
                    mesh.Position = (d[el], d[el + 1], d[el + 2]);
                else if (d[el + 3] == UsageUv)
                    mesh.Uv = (d[el], d[el + 1], d[el + 2]);
            }
        }
        for (var l = 0; l < 3; l++)
        {
            var lod = lods + l * LodSize;
            // Meshes, then water, shadow, terrain shadow and fog meshes: first and count of each.
            foreach (var at in new[] { 0, 12, 16, 20, 24 })
                for (int m = U16(lod + at), end = Math.Min(meshCount, m + U16(lod + at + 2)); m < end; m++)
                    if (meshes[m].Lod < 0)
                        meshes[m].Lod = l;
        }
        if (meshes.All(m => m.Lod < 0))
            foreach (var m in meshes)
                m.Lod = 0; // no level of detail says: all in the first (as MdlReader reads it)

        // ---- which side each triangle is on, and its vertices moved
        var split = meshes.Where(m => m.Lod >= 0 && m.Vertices > 0 && m.Indices >= 3 && materials.Contains(m.Material) && m.Position != null && m.Uv != null).ToList();
        if (split.Count == 0)
            throw Bad("no mesh to split");
        int total = 0, odd = 0;
        foreach (var m in split)
        {
            long VertexAt((int Stream, int Offset, int Type) el, int v)
            {
                var at = vertexStart[m.Lod] + m.Offset[el.Stream] + el.Offset + (long)v * m.Stride[el.Stream];
                return at >= 0 && at + 8 <= d.Length ? at : throw Bad("vertex data out of range");
            }
            var indexAt = indexStart[m.Lod] + m.Start * 2L;
            m.Triangles = new (int, int)[(m.Indices + 2) / 3];
            var us = new float[m.Vertices];
            for (var v = 0; v < us.Length; v++)
                us[v] = ReadU(d, (int)VertexAt(m.Uv!.Value, v), m.Uv.Value.Type);
            for (var t = 0; t * 3 + 2 < m.Indices; t++)
            {
                float x = 0, u = 0, low = float.MaxValue, high = float.MinValue;
                for (var k = 0; k < 3; k++)
                {
                    var v = U16(indexAt + (t * 3 + k) * 2);
                    if (v >= m.Vertices)
                        throw Bad("vertex index out of range");
                    x += ReadX(d, (int)VertexAt(m.Position!.Value, v), m.Position.Value.Type);
                    u += us[v] / 3;
                    low = MathF.Min(low, us[v]);
                    high = MathF.Max(high, us[v]);
                }
                if (!float.IsFinite(u))
                    throw Bad("texture coordinates that are not numbers");
                var repeat = (int)MathF.Floor(u);
                m.Triangles[t] = (x >= 0 ? 0 : 1, repeat);
                total++;
                if (low < repeat - Edge || high > repeat + 1 + Edge)
                    odd++;
            }
            for (var i = 0; i < m.Indices / 3 * 3; i++)
            {
                var (side, repeat) = m.Triangles[i / 3];
                Put16(indexAt + i * 2L, Vertex(m, U16(indexAt + i * 2L), side, repeat));
            }
        }
        // Coordinates across the texture's edge can't stay in half of it; a few stray triangles are cut at the edge.
        if (odd > total * 0.02f)
            throw Bad("its texture repeats across the face");

        // ---- shapes: index → another vertex, split like the triangle they change
        if (shapeCount > 0 && shapeMeshCount > 0 && shapeValueCount > 0)
        {
            var afterBones = meshesAt + meshCount * (long)MeshSize + attributes * 4L + terrainMeshes * 20L + submeshes * 16L + terrainSubmeshes * 12L
                             + materialCount * 4L + bones * 4L;
            var end = version == 5 ? afterBones + boneTables * 132L : BoneTablesEnd(afterBones, boneTables, U16);
            var shapes = FindShapes(end);
            var shapeMeshes = shapes + shapeCount * 16L;
            var values = shapeMeshes + shapeMeshCount * 12L;
            var done = new HashSet<long>();
            for (var s = 0; s < shapeCount; s++)
                for (var l = 0; l < 3; l++)
                    for (int k = U16(shapes + s * 16L + 4 + l * 2), last = k + U16(shapes + s * 16L + 10 + l * 2); k < last; k++)
                    {
                        var sm = shapeMeshes + k * 12L;
                        var start = U32(sm);
                        if (split.FirstOrDefault(m => m.Lod == l && m.Start == start) is not { } mesh)
                            continue;
                        for (long v = U32(sm + 8), stop = v + U32(sm + 4); v < stop; v++)
                        {
                            if (!done.Add(v))
                                continue;
                            int index = U16(values + v * 4), to = U16(values + v * 4 + 2);
                            if (index >= mesh.Indices / 3 * 3 || to >= mesh.Vertices)
                                throw Bad("a shape points outside its mesh");
                            var (side, repeat) = mesh.Triangles![index / 3];
                            Put16(values + v * 4 + 2, Vertex(mesh, to, side, repeat));
                        }
                    }
        }

        long FindShapes(long at)
        {
            // Where the bone tables end; padding there differs between exporters, so what follows has to make sense.
            for (var tryAt = at; tryAt <= at + 64; tryAt += 2)
                if (ShapesAt(tryAt))
                    return tryAt;
            throw Bad("its shapes were not found");
        }

        bool ShapesAt(long at)
        {
            long sm = at + shapeCount * 16L, vals = sm + shapeMeshCount * 12L;
            if (vals + shapeValueCount * 4L > d.Length)
                return false;
            var used = 0L;
            for (var s = 0; s < shapeCount; s++)
            {
                // Its name starts where another ends.
                var o = at + s * 16L;
                if (U32(o) is var name && (name >= stringSize || name > 0 && d[stringsAt + 8 + name - 1] != 0))
                    return false;
                for (var l = 0; l < 3; l++)
                {
                    int first = U16(o + 4 + l * 2), count = U16(o + 10 + l * 2);
                    if (count == 0)
                        continue;
                    if (first + count > shapeMeshCount)
                        return false;
                    for (var k = first; k < first + count; k++)
                    {
                        var start = U32(sm + k * 12L);
                        if (!meshes.Any(m => m.Lod == l && m.Start == start) || (long)U32(sm + k * 12L + 8) + U32(sm + k * 12L + 4) > shapeValueCount)
                            return false;
                        used += U32(sm + k * 12L + 4);
                    }
                }
            }
            return used > 0; // zeros would pass for shapes that change nothing
        }

        // ---- write the moved coordinates and collect the copies
        var inserts = new List<(long At, byte[] Bytes)>();
        foreach (var m in split)
        {
            var copies = new byte[3][];
            for (var s = 0; s < 3; s++)
            {
                int stride = m.Stride[s];
                copies[s] = new byte[m.Copies.Count * stride];
                for (var c = 0; c < m.Copies.Count; c++)
                    d.AsSpan(checked((int)(vertexStart[m.Lod] + m.Offset[s] + (long)m.Copies[c] * stride)), stride).CopyTo(copies[s].AsSpan(c * stride));
            }
            var uv = m.Uv!.Value;
            foreach (var ((vertex, side, repeat), index) in m.Where)
            {
                var original = checked((int)(vertexStart[m.Lod] + m.Offset[uv.Stream] + uv.Offset + (long)vertex * m.Stride[uv.Stream]));
                var u = Math.Clamp(ReadU(source, original, uv.Type) - repeat, 0f, 1f) / 2 + side * 0.5f;
                if (index < m.Vertices)
                    WriteU(d, original, uv.Type, u);
                else
                    WriteU(copies[uv.Stream], (index - m.Vertices) * m.Stride[uv.Stream] + uv.Offset, uv.Type, u);
            }
            if (m.Copies.Count == 0)
                continue;
            Put16(m.At, m.Vertices + m.Copies.Count);
            for (var s = 0; s < 3; s++)
                if (copies[s].Length > 0)
                    inserts.Add((vertexStart[m.Lod] + m.Offset[s] + (long)m.Vertices * m.Stride[s], copies[s]));
        }
        if (inserts.Count == 0)
            return d;

        // The copies go right after each mesh's vertices: never in the middle of another's.
        foreach (var m in meshes.Where(m => m.Lod >= 0 && m.Vertices > 0))
            for (var s = 0; s < 3; s++)
            {
                long from = vertexStart[m.Lod] + m.Offset[s], to = from + (long)m.Vertices * m.Stride[s];
                if (m.Stride[s] > 0 && inserts.Any(i => i.At > from && i.At < to))
                    throw Bad("meshes sharing vertices");
            }
        inserts = inserts.OrderBy(i => i.At).ToList();
        long Moved(long at) => at + inserts.Where(i => i.At <= at).Sum(i => (long)i.Bytes.Length);

        // ---- offsets and sizes after the new vertices
        foreach (var m in meshes.Where(m => m.Lod >= 0))
            for (var s = 0; s < 3; s++)
                if (m.Stride[s] > 0)
                    Put32(m.At + 20 + s * 4, (uint)(Moved(vertexStart[m.Lod] + m.Offset[s]) - Moved(vertexStart[m.Lod])));
        for (var l = 0; l < 3; l++)
        {
            Resize(16 + l * 4, 40 + l * 4);      // the file header's vertex buffer
            Shift(28 + l * 4);                   // and index buffer
            var lod = lods + l * LodSize;
            Shift(lod + 32);                     // edge geometry
            Resize(lod + 52, lod + 44);
            Shift(lod + 56);
        }

        void Shift(long at)
        {
            if (U32(at) is var v and > 0)
                Put32(at, (uint)Moved(v));
        }

        void Resize(long offsetAt, long sizeAt)
        {
            long offset = U32(offsetAt), size = U32(sizeAt);
            if (offset == 0)
                return;
            if (size > 0)
                Put32(sizeAt, (uint)(Moved(offset + size) - Moved(offset)));
            Put32(offsetAt, (uint)Moved(offset));
        }

        using var ms = new MemoryStream(d.Length + inserts.Sum(i => i.Bytes.Length));
        var copied = 0;
        foreach (var (at, bytes) in inserts)
        {
            ms.Write(d, copied, (int)at - copied);
            ms.Write(bytes);
            copied = (int)at;
        }
        ms.Write(d, copied, d.Length - copied);
        return ms.ToArray();
    }

    /// <summary>The vertex to use for this one on a side: itself for the first side that asks, a copy for the other.</summary>
    private static int Vertex(Mesh m, int vertex, int side, int repeat)
    {
        if (m.Where.TryGetValue((vertex, side, repeat), out var known))
            return known;
        int index;
        if (m.Taken.Add(vertex))
            index = vertex;
        else
        {
            index = m.Vertices + m.Copies.Count;
            if (index >= ushort.MaxValue)
                throw Bad("too many vertices");
            m.Copies.Add(vertex);
        }
        return m.Where[(vertex, side, repeat)] = index;
    }

    /// <summary>Version 6: each table is an offset (from itself, in 4 bytes) and a size; the bone indices follow the tables.</summary>
    private static long BoneTablesEnd(long at, int count, Func<long, int> u16)
    {
        var end = at + count * 4L;
        for (var t = 0; t < count; t++)
        {
            var entry = at + t * 4L;
            end = Math.Max(end, entry + u16(entry) * 4L + (u16(entry + 2) + 1) / 2 * 4L);
        }
        return end;
    }

    private static InvalidDataException Bad(string why) => new($"this face model can't be split: {why}");

    // Types as in MdlReader: Single1–4 0–3, Short2N 9, Short4N 10, Half2 13, Half4 14.
    private static float ReadU(byte[] d, int at, int type) => type switch
    {
        1 or 2 or 3 => BitConverter.ToSingle(d, at),
        9 or 10 => BitConverter.ToInt16(d, at) / 32767f,
        13 or 14 => (float)BitConverter.ToHalf(d, at),
        _ => throw Bad($"texture coordinates of type {type}"),
    };

    private static float ReadX(byte[] d, int at, int type) => type switch
    {
        0 or 1 or 2 or 3 => BitConverter.ToSingle(d, at),
        10 => BitConverter.ToInt16(d, at) / 32767f,
        14 => (float)BitConverter.ToHalf(d, at),
        _ => throw Bad($"positions of type {type}"),
    };

    private static void WriteU(byte[] d, int at, int type, float u)
    {
        if (type is 1 or 2 or 3)
            BitConverter.TryWriteBytes(d.AsSpan(at, 4), u);
        else if (type is 9 or 10)
            BitConverter.TryWriteBytes(d.AsSpan(at, 2), (short)MathF.Round(u * 32767f));
        else
            BitConverter.TryWriteBytes(d.AsSpan(at, 2), (Half)u);
    }
}
