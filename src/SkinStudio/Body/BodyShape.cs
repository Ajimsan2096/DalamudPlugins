using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>One skin of a body: its model and how it is laid out, without its textures.</summary>
public sealed class ShapeSkin
{
    public required string Key { get; init; }
    public required List<BodySlot> Slots { get; init; }
    public required UvLayout Layout { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    /// <summary>The same as if it were of the first race (<see cref="RaceDeform"/>), to compare it with a body of another. Null: unknown.</summary>
    public List<BakeSurface>? First { get; init; }

    /// <summary>Whether it is of the body itself, and not a tail or ears.</summary>
    public bool OfBody => Slots.Any(s => s is BodySlot.Body or BodySlot.Hands or BodySlot.Legs or BodySlot.Feet);
}

/// <summary>
/// The model of a body that was read, kept to bring to another body what was made on it. It is somebody's work: it stays
/// in this computer and never goes in a mod.
/// </summary>
public sealed class BodyShape
{
    private static readonly byte[] Magic = "SSB1"u8.ToArray();
    private const int MaxSkins = 64, MaxSurfaces = 256, MaxPoints = 1 << 20, MaxText = 1024;

    /// <summary>The mod it comes from; empty for the game's own.</summary>
    public required string Name { get; init; }
    /// <summary>The race and gender of its model ("c0201").</summary>
    public required string Model { get; init; }
    public required List<ShapeSkin> Skins { get; init; }

    public int Triangles => Skins.Sum(s => s.Surfaces.Sum(f => f.Indices.Length / 3));

    /// <summary>Whether points of both can be compared.</summary>
    public bool Meets(BodyShape other) => SameModel(other) || Known(this) && Known(other);

    public bool SameModel(BodyShape other) => string.Equals(Model, other.Model, StringComparison.OrdinalIgnoreCase);

    private static bool Known(BodyShape b) => b.Skins.Where(s => s.OfBody).All(s => s.First != null);

    public ShapeSkin? Skin(UvLayout layout, string key) =>
        Skins.Where(s => s.Layout.Same(layout)).OrderByDescending(s => s.Key == key).FirstOrDefault();

    /// <param name="parents">The bone each bone hangs from.</param>
    public static BodyShape Of(IReadOnlyList<SkinGroup> skins, string name, PbdData? deforms, IReadOnlyDictionary<string, string> parents, List<string>? details = null)
    {
        var model = SavedBody.ModelOf(skins);
        var steps = deforms != null && model.Length == 5 && ushort.TryParse(model.AsSpan(1), out var race) ? deforms.To(race) : null;
        var result = new List<ShapeSkin>();
        foreach (var g in skins.Where(g => !g.IsFace && !g.Slots.Contains(BodySlot.FacePaint)))
        {
            var surfaces = g.Surfaces.Where(s => s.Indices.Length > 0).ToList();
            if (surfaces.Count == 0)
                continue;
            List<BakeSurface>? first = null;
            try
            {
                first = steps == null ? null : surfaces.Select(s => RaceDeform.ToFirst(s, steps, parents)).ToList();
            }
            catch (InvalidOperationException ex)
            {
                details?.Add($"Body shape: {g.Key} can't be compared with other races ({ex.Message})");
            }
            result.Add(new ShapeSkin { Key = g.Key, Slots = g.Slots.ToList(), Layout = g.Layout, Surfaces = surfaces, First = first });
        }
        details?.Add($"Body shape: {model}, {result.Count} skin(s), {(steps == null ? "other races can't be compared" : $"{steps.Count} step(s) from the first race")}");
        return new BodyShape { Name = name, Model = model, Skins = result };
    }

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        ms.Write(Magic);
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true))
        using (var w = new BinaryWriter(z, Encoding.UTF8))
        {
            w.Write(Name);
            w.Write(Model);
            w.Write(Skins.Count);
            foreach (var s in Skins)
            {
                w.Write(s.Key);
                w.Write(s.Slots.Count);
                foreach (var slot in s.Slots)
                    w.Write((byte)slot);
                w.Write(s.Layout.Pack());
                w.Write(s.First != null);
                w.Write(s.Surfaces.Count);
                for (var i = 0; i < s.Surfaces.Count; i++)
                {
                    var f = s.Surfaces[i];
                    w.Write(f.Positions.Length);
                    w.Write(f.Indices.Length);
                    Points(w, f);
                    foreach (var uv in f.Uvs)
                    {
                        w.Write(uv.X);
                        w.Write(uv.Y);
                    }
                    foreach (var n in f.Indices)
                        w.Write(n);
                    if (s.First != null)
                        Points(w, s.First[i]);
                }
            }
        }
        return ms.ToArray();
    }

    private static void Points(BinaryWriter w, BakeSurface f)
    {
        for (var v = 0; v < f.Positions.Length; v++)
        {
            foreach (var p in (ReadOnlySpan<Vector3>)[f.Positions[v], v < f.Normals.Length ? f.Normals[v] : Vector3.Zero])
            {
                w.Write(p.X);
                w.Write(p.Y);
                w.Write(p.Z);
            }
        }
    }

    public static BodyShape FromBytes(byte[] data)
    {
        if (data.Length < 8 || !data.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("not a body of Body Studio");
        using var r = new BinaryReader(new ZLibStream(new MemoryStream(data, 4, data.Length - 4), CompressionMode.Decompress), Encoding.UTF8);
        int Count(int max) => r.ReadInt32() is var n && n >= 0 && n <= max ? n : throw new InvalidDataException("damaged body");
        string Text() => r.ReadString() is { Length: <= MaxText * 8 } s ? s : throw new InvalidDataException("damaged body");
        float Number() => r.ReadSingle() is var f && float.IsFinite(f) && MathF.Abs(f) < 1000 ? f : throw new InvalidDataException("damaged body");
        (Vector3[] Positions, Vector3[] Normals) Points(int n)
        {
            var p = new Vector3[n];
            var m = new Vector3[n];
            for (var v = 0; v < n; v++)
            {
                p[v] = new Vector3(Number(), Number(), Number());
                m[v] = new Vector3(Number(), Number(), Number());
            }
            return (p, m);
        }
        string name = Text(), model = Text();
        var skins = new List<ShapeSkin>();
        for (var s = Count(MaxSkins); s > 0; s--)
        {
            var key = Text();
            var slots = new List<BodySlot>();
            for (var k = Count(16); k > 0; k--)
                slots.Add((BodySlot)r.ReadByte());
            var layout = UvLayout.Unpack(Text()) ?? throw new InvalidDataException("damaged body");
            var hasFirst = r.ReadBoolean();
            var surfaces = new List<BakeSurface>();
            var first = hasFirst ? new List<BakeSurface>() : null;
            for (var k = Count(MaxSurfaces); k > 0; k--)
            {
                int points = Count(MaxPoints), corners = Count(MaxPoints * 6);
                var (pos, nrm) = Points(points);
                var uvs = new Vector2[points];
                for (var v = 0; v < points; v++)
                    uvs[v] = new Vector2(Number(), Number());
                var indices = new int[corners];
                for (var v = 0; v < corners; v++)
                    indices[v] = r.ReadInt32() is var i && i >= 0 && i < points ? i : throw new InvalidDataException("damaged body");
                surfaces.Add(new BakeSurface { Positions = pos, Normals = nrm, Uvs = uvs, Indices = indices });
                if (first == null)
                    continue;
                (pos, nrm) = Points(points);
                first.Add(new BakeSurface { Positions = pos, Normals = nrm, Uvs = uvs, Indices = indices });
            }
            skins.Add(new ShapeSkin { Key = key, Slots = slots, Layout = layout, Surfaces = surfaces, First = first });
        }
        return new BodyShape { Name = name, Model = model, Skins = skins };
    }
}
