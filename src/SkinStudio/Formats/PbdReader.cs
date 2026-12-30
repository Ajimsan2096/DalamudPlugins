using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace SkinStudio.Formats;

/// <summary>
/// The game's own way to fit what is made for one race and gender on another (<c>human.pbd</c>): how each bone moves from
/// one body to the next, in a tree that starts at the male Midlander.
/// </summary>
public sealed class PbdData
{
    public const string GamePath = "chara/xls/bonedeformer/human.pbd";
    private const int MaxRaces = 512, MaxBones = 1024, MaxName = 128;

    private readonly Dictionary<ushort, (ushort? Parent, Dictionary<string, Matrix4x4> Bones)> races = new();

    /// <summary>The steps from the first body to a race, or null if the file doesn't know it. None for the first itself.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, Matrix4x4>>? To(ushort race)
    {
        var steps = new List<IReadOnlyDictionary<string, Matrix4x4>>();
        for (ushort? at = race; at is { } r;)
        {
            if (!races.TryGetValue(r, out var known) || steps.Count > races.Count)
                return null;
            if (known.Parent != null)
                steps.Insert(0, known.Bones);
            at = known.Parent;
        }
        return steps;
    }

    public static PbdData Read(byte[] data)
    {
        var count = Int(data, 0);
        if (count is <= 0 or > MaxRaces || data.Length < 4 + count * 20)
            throw new InvalidDataException("not a bone deformer file");
        int headers = 4, links = 4 + count * 12;
        ushort Id(int header) => UShort(data, headers + header * 12);
        var result = new PbdData();
        for (var i = 0; i < count; i++)
        {
            int link = UShort(data, headers + i * 12 + 2), offset = Int(data, headers + i * 12 + 4);
            ushort? parent = null;
            if (link < count && UShort(data, links + link * 8) is var up && up < count && UShort(data, links + up * 8 + 6) is var header && header < count)
                parent = Id(header);
            result.races[Id(i)] = (parent, offset > 0 ? Bones(data, offset) : new Dictionary<string, Matrix4x4>());
        }
        return result;
    }

    private static Dictionary<string, Matrix4x4> Bones(byte[] data, int at)
    {
        var count = Int(data, at);
        if (count is < 0 or > MaxBones)
            throw new InvalidDataException("bone deformer with too many bones");
        var result = new Dictionary<string, Matrix4x4>(count, StringComparer.OrdinalIgnoreCase);
        // The names' places are two bytes each, up to a multiple of four.
        var matrices = at + 4 + (count * 2 + 3) / 4 * 4;
        Span<float> m = stackalloc float[12];
        for (var b = 0; b < count; b++)
        {
            var name = at + UShort(data, at + 4 + b * 2);
            if (name < 0 || name >= data.Length)
                throw new InvalidDataException("bone deformer cut short");
            var room = data.AsSpan(name, Math.Min(MaxName, data.Length - name));
            var end = room.IndexOf((byte)0);
            for (var k = 0; k < 12; k++)
                m[k] = Float(data, matrices + (b * 12 + k) * 4);
            // Written as three rows that multiply a column; here the points are rows.
            result[Encoding.UTF8.GetString(end < 0 ? room : room[..end])] =
                new Matrix4x4(m[0], m[4], m[8], 0, m[1], m[5], m[9], 0, m[2], m[6], m[10], 0, m[3], m[7], m[11], 1);
        }
        return result;
    }

    private static ReadOnlySpan<byte> Part(byte[] data, int at, int length) =>
        at >= 0 && at <= data.Length - length ? data.AsSpan(at, length) : throw new InvalidDataException("bone deformer cut short");

    private static int Int(byte[] data, int at) => BitConverter.ToInt32(Part(data, at, 4));
    private static ushort UShort(byte[] data, int at) => BitConverter.ToUInt16(Part(data, at, 2));

    private static float Float(byte[] data, int at)
    {
        var f = BitConverter.ToSingle(Part(data, at, 4));
        return float.IsFinite(f) && MathF.Abs(f) < 100 ? f : throw new InvalidDataException("bone deformer with impossible values");
    }
}
