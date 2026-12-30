using System;
using System.Runtime.CompilerServices;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>
/// A painted picture the undo history keeps. A stroke changes a small part of a picture of up to 64 MB, so it is kept in squares:
/// those that are as in the picture before are the same ones, and those of one colour take nothing.
/// </summary>
public sealed class PackedPicture
{
    private const int Side = TileLog.Side;

    private static readonly ConditionalWeakTable<RgbaImage, PackedPicture> Known = new();

    private readonly object gate = new();
    private readonly int width, height, columns;
    private readonly TileLog? log;
    private readonly WeakReference<RgbaImage> shown;
    private RgbaImage? whole;
    private byte[]?[]? squares;
    private uint[] plain = Array.Empty<uint>();
    private long own;

    private PackedPicture(RgbaImage image)
    {
        (width, height) = (image.Width, image.Height);
        columns = (width + Side - 1) / Side;
        log = TileLog.Find(image.Pixels);
        shown = new(image);
        whole = image;
    }

    /// <summary>The picture must not change afterwards.</summary>
    public static PackedPicture Of(RgbaImage image) => Known.GetValue(image, i => new PackedPicture(i));

    public bool Is(RgbaImage image) => shown.TryGetTarget(out var i) && ReferenceEquals(i, image);

    /// <summary>What it takes: its squares that no picture before it has, and the whole picture while it is kept too.</summary>
    public long Bytes
    {
        get
        {
            lock (gate)
                return own + (whole?.Pixels.Length ?? 0);
        }
    }

    /// <summary>Cuts it into squares, and with <paramref name="near"/> keeps the whole picture too, ready to be shown.</summary>
    public void Pack(PackedPicture? before, bool near)
    {
        var (theirs, theirPlain) = before != null && !ReferenceEquals(before, this) && before.width == width && before.height == height ? before.Squares() : (null, null);
        lock (gate)
        {
            if (squares == null)
                Cut(whole!.Pixels, theirs, theirPlain);
            whole = near ? Whole() : null;
        }
    }

    public RgbaImage Open()
    {
        lock (gate)
            return whole ??= Whole();
    }

    private (byte[]?[]? Squares, uint[]? Plain) Squares()
    {
        lock (gate)
            return (squares, plain);
    }

    private (int X, int Y, int W, int H) Box(int i)
    {
        int x = i % columns * Side, y = i / columns * Side;
        return (x, y, Math.Min(Side, width - x), Math.Min(Side, height - y));
    }

    private void Cut(byte[] px, byte[]?[]? before, uint[]? beforePlain)
    {
        var made = new byte[]?[columns * ((height + Side - 1) / Side)];
        var colours = new uint[made.Length];
        for (var i = 0; i < made.Length; i++)
        {
            var (x, y, w, h) = Box(i);
            ReadOnlySpan<byte> Row(int r) => px.AsSpan(((y + r) * width + x) * 4, w * 4);
            if (before != null && before[i] is { } same)
            {
                var equal = true;
                for (var r = 0; r < h && equal; r++)
                    equal = Row(r).SequenceEqual(same.AsSpan(r * w * 4, w * 4));
                if (equal)
                {
                    made[i] = same;
                    continue;
                }
            }
            var colour = BitConverter.ToUInt32(px, (y * width + x) * 4);
            var one = true;
            for (var r = 0; r < h && one; r++)
                one = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Row(r)).IndexOfAnyExcept(colour) < 0;
            if (one)
            {
                colours[i] = colour;
                continue;
            }
            var square = new byte[w * h * 4];
            for (var r = 0; r < h; r++)
                Row(r).CopyTo(square.AsSpan(r * w * 4));
            made[i] = square;
            own += square.Length;
        }
        (squares, plain) = (made, colours);
    }

    private RgbaImage Whole()
    {
        if (whole != null)
            return whole;
        if (shown.TryGetTarget(out var still))
            return still;
        var px = new byte[width * height * 4];
        for (var i = 0; i < squares!.Length; i++)
        {
            var (x, y, w, h) = Box(i);
            if (squares[i] is null && plain[i] == 0)
                continue;
            for (var r = 0; r < h; r++)
            {
                var row = px.AsSpan(((y + r) * width + x) * 4, w * 4);
                if (squares[i] is { } square)
                    square.AsSpan(r * w * 4, w * 4).CopyTo(row);
                else
                    System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(row).Fill(plain[i]);
            }
        }
        if (log != null)
            TileLog.Restore(px, log);
        var image = new RgbaImage { Width = width, Height = height, Pixels = px };
        shown.SetTarget(image);
        Known.AddOrUpdate(image, this);
        return image;
    }
}
