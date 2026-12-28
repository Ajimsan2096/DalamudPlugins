using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace SkinStudio.Core;

public sealed class TileSet
{
    private readonly bool[] on;

    public int Width { get; }
    public int Height { get; }
    public int Columns { get; }
    public int Rows { get; }

    public TileSet(int width, int height, bool all = false)
    {
        Width = width;
        Height = height;
        Columns = (width + TileLog.Side - 1) / TileLog.Side;
        Rows = (height + TileLog.Side - 1) / TileLog.Side;
        on = new bool[Columns * Rows];
        if (all)
            Array.Fill(on, true);
    }

    public bool Any => Array.IndexOf(on, true) >= 0;

    public int Count
    {
        get
        {
            var n = 0;
            foreach (var t in on)
                if (t)
                    n++;
            return n;
        }
    }

    public bool this[int column, int row]
    {
        get => on[row * Columns + column];
        set => on[row * Columns + column] = value;
    }

    public bool HasRow(int row) => Array.IndexOf(on, true, row * Columns, Columns) >= 0;

    public void Add(int x0, int y0, int x1, int y1)
    {
        if (x1 < 0 || y1 < 0 || x0 >= Width || y0 >= Height)
            return;
        int c0 = Math.Max(0, x0) >> TileLog.Shift, c1 = Math.Min(Width - 1, x1) >> TileLog.Shift;
        int r0 = Math.Max(0, y0) >> TileLog.Shift, r1 = Math.Min(Height - 1, y1) >> TileLog.Shift;
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
                on[r * Columns + c] = true;
    }

    public void AddWrapped(int x0, int y0, int x1, int y1)
    {
        if (x0 >= 0 && y0 >= 0 && x1 < Width && y1 < Height)
        {
            Add(x0, y0, x1, y1);
            return;
        }
        for (var oy = (int)MathF.Floor(y0 / (float)Height); oy * Height <= y1; oy++)
            for (var ox = (int)MathF.Floor(x0 / (float)Width); ox * Width <= x1; ox++)
                Add(x0 - ox * Width, y0 - oy * Height, x1 - ox * Width, y1 - oy * Height);
    }

    public bool TouchesWrapped(int x0, int y0, int x1, int y1)
    {
        if (x0 < 0 || y0 < 0 || x1 >= Width || y1 >= Height)
            return true;
        for (var r = y0 >> TileLog.Shift; r <= y1 >> TileLog.Shift; r++)
            for (var c = x0 >> TileLog.Shift; c <= x1 >> TileLog.Shift; c++)
                if (on[r * Columns + c])
                    return true;
        return false;
    }

    public void Add(TileSet other)
    {
        for (var i = 0; i < on.Length; i++)
            on[i] |= other.on[i];
    }

    public void Clear() => Array.Clear(on);

    public IEnumerable<(int X0, int Y0, int X1, int Y1)> Rects()
    {
        for (var r = 0; r < Rows; r++)
            for (var c = 0; c < Columns; c++)
            {
                if (!on[r * Columns + c])
                    continue;
                var from = c;
                while (c + 1 < Columns && on[r * Columns + c + 1])
                    c++;
                yield return (from * TileLog.Side, r * TileLog.Side, Math.Min(Width, (c + 1) * TileLog.Side) - 1, Math.Min(Height, (r + 1) * TileLog.Side) - 1);
            }
    }

    public TileSet Scaled(int width, int height, int grow = 0)
    {
        var to = new TileSet(width, height);
        float kx = width / (float)Width, ky = height / (float)Height;
        foreach (var (x0, y0, x1, y1) in Rects())
            to.Add((int)MathF.Floor(x0 * kx) - grow, (int)MathF.Floor(y0 * ky) - grow, (int)MathF.Ceiling((x1 + 1) * kx) - 1 + grow, (int)MathF.Ceiling((y1 + 1) * ky) - 1 + grow);
        return to;
    }
}

/// <summary>Which 64×64 squares of a picture changed, and when. A copy keeps the history of the picture it comes from.</summary>
public sealed class TileLog
{
    public const int Shift = 6;
    public const int Side = 1 << Shift;
    private const int MaxDepth = 24;

    private static readonly ConditionalWeakTable<byte[], TileLog> Logs = new();

    private readonly int[] touched;
    private readonly int columns;
    private readonly int parentAt;
    private TileLog? parent;
    private int revision;

    public int Width { get; }
    public int Height { get; }
    public int Revision => Volatile.Read(ref revision);

    private TileLog(int width, int height, TileLog? parent = null)
    {
        Width = width;
        Height = height;
        columns = (width + Side - 1) / Side;
        touched = new int[columns * ((height + Side - 1) / Side)];
        this.parent = parent;
        parentAt = parent?.Revision ?? 0;
        var last = parent;
        for (var i = 0; i < MaxDepth && last != null; i++)
            last = last.parent;
        if (last != null)
            last.parent = null;
    }

    public static TileLog Of(byte[] data, int width, int height) => Logs.GetValue(data, _ => new TileLog(width, height));

    /// <summary>Gives a picture made again, byte by byte as it was, the history it had.</summary>
    public static void Restore(byte[] data, TileLog log) => Logs.AddOrUpdate(data, log);

    public static TileLog? Find(byte[] data) => Logs.TryGetValue(data, out var log) ? log : null;

    public static TileLog Continue(byte[] from, byte[] to, int width, int height)
    {
        var log = new TileLog(width, height, Of(from, width, height));
        Logs.AddOrUpdate(to, log);
        return log;
    }

    public void Touch(int x, int y) => touched[(y >> Shift) * columns + (x >> Shift)] = revision + 1;

    public void Touch(TileSet tiles)
    {
        for (var r = 0; r < tiles.Rows; r++)
            for (var c = 0; c < tiles.Columns; c++)
                if (tiles[c, r])
                    touched[r * columns + c] = revision + 1;
    }

    public void Commit() => Interlocked.Increment(ref revision);

    /// <summary>The squares that differ from what <paramref name="old"/> held at that revision, or null if they are not related.</summary>
    public TileSet? Since(TileLog old, int at)
    {
        if (old.Width != Width || old.Height != Height)
            return null;
        var limits = new Dictionary<TileLog, int>(ReferenceEqualityComparer.Instance);
        var limit = int.MaxValue;
        for (var n = this; n != null; limit = n.parentAt, n = n.parent)
            limits[n] = limit;
        var common = old;
        var commonAt = at;
        while (common != null && !limits.ContainsKey(common))
        {
            commonAt = common.parentAt;
            common = common.parent;
        }
        if (common == null)
            return null;
        var tiles = new TileSet(Width, Height);
        common.Collect(tiles, Math.Min(commonAt, limits[common]));
        for (var n = this; n != common; n = n.parent!)
            n.Collect(tiles, 0);
        for (var n = old; n != common; n = n.parent!)
            n.Collect(tiles, 0);
        return tiles;
    }

    private void Collect(TileSet tiles, int after)
    {
        for (var i = 0; i < touched.Length; i++)
            if (touched[i] > after)
                tiles[i % columns, i / columns] = true;
    }
}

/// <summary>What was last seen of a picture, to know later which squares of it changed.</summary>
public readonly record struct Seen(byte[]? Data, TileLog? Log, int Revision)
{
    public static Seen Now(byte[]? data)
    {
        var log = data == null ? null : TileLog.Find(data);
        return new Seen(data, log, log?.Revision ?? 0);
    }

    /// <summary>The squares changed since <paramref name="old"/>; null when everything may have.</summary>
    public TileSet? Since(Seen old, int width, int height)
    {
        if (ReferenceEquals(Data, old.Data) && (Log == null || ReferenceEquals(Log, old.Log) && Revision == old.Revision))
            return new TileSet(width, height);
        if (Log == null || old.Data == null)
            return null;
        return old.Log != null ? Log.Since(old.Log, old.Revision) : TileLog.Find(old.Data) is { } log ? Log.Since(log, 0) : null;
    }

    public bool Same(Seen old) => ReferenceEquals(Data, old.Data) && ReferenceEquals(Log, old.Log) && Revision == old.Revision;
}
