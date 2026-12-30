using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;

namespace SkinStudio.Core;

/// <summary>
/// How a skin is laid out on its texture, very roughly: which parts of the picture are skin, and of which side of the body.
/// Enough to tell whether two bodies share their layout, whatever their shape, and too little to rebuild any of them.
/// </summary>
public sealed class UvLayout
{
    public const int Side = 64;
    private const float Middle = 0.01f;
    private const float Alike = 0.9f, Unlike = 0.75f, Overlap = 0.5f;

    private readonly byte[] cells;
    private readonly int covered;

    /// <summary>The same for the same picture of the layout: another reading of the body can give a slightly different one.</summary>
    public string Id { get; }

    private UvLayout(byte[] cells)
    {
        this.cells = cells;
        foreach (var c in cells)
            if (c != 0)
                covered++;
        Id = Convert.ToHexString(SHA256.HashData(cells))[..16].ToLowerInvariant();
    }

    public bool Empty => covered == 0;

    public static UvLayout Of(IEnumerable<BakeSurface> surfaces)
    {
        var cells = new byte[Side * Side];
        UvRaster.Each(surfaces, Side, Side, (at, s, i0, i1, i2, w) =>
        {
            var x = s.Positions[i0].X * w.X + s.Positions[i1].X * w.Y + s.Positions[i2].X * w.Z;
            cells[at] |= x > Middle ? (byte)1 : x < -Middle ? (byte)2 : (byte)3;
        });
        return new UvLayout(cells);
    }

    public bool Same(UvLayout other) =>
        Math.Min(covered, other.covered) >= Math.Max(covered, other.covered) * Overlap && Shared(other) >= Alike;

    /// <summary>For a skin of the same name: only a clear difference counts, as clothes can leave out a part of it.</summary>
    public bool Differs(UvLayout other) => covered > 0 && other.covered > 0 && Shared(other) < Unlike;

    /// <summary>How much of the smaller one is in the same place on the other.</summary>
    private float Shared(UvLayout other)
    {
        var few = Math.Min(covered, other.covered);
        if (few == 0)
            return 0;
        var same = 0;
        for (var i = 0; i < cells.Length; i++)
            if (cells[i] != 0 && cells[i] == other.cells[i])
                same++;
        return same / (float)few;
    }

    public string Pack()
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, true))
            for (var i = 0; i < cells.Length; i += 4)
                z.WriteByte((byte)(cells[i] | cells[i + 1] << 2 | cells[i + 2] << 4 | cells[i + 3] << 6));
        return Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>The packed layout, or null if it isn't one: it may come from somebody else's project.</summary>
    public static UvLayout? Unpack(string? packed)
    {
        if (string.IsNullOrEmpty(packed) || packed.Length > Side * Side)
            return null;
        try
        {
            using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress);
            var bytes = new byte[Side * Side / 4];
            z.ReadExactly(bytes);
            var cells = new byte[Side * Side];
            for (var i = 0; i < cells.Length; i++)
                cells[i] = (byte)(bytes[i / 4] >> i % 4 * 2 & 3);
            return new UvLayout(cells);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or IOException)
        {
            return null;
        }
    }
}
