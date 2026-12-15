using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// What part of a layer's picture shows: one value per mask pixel, 255 = shown, 0 = erased. It covers the picture
/// (picture coordinates s, t in 0–1), so it moves, turns and wraps with the layer. The picture itself is never changed.
/// </summary>
public sealed class LayerMask
{
    /// <summary>Largest side of a mask: enough for a sharp edge on any tattoo, small enough to paint at once.</summary>
    public const int MaxSide = 2048;

    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Alpha { get; init; }

    /// <summary>Goes up with each change, so it is saved only when changed.</summary>
    public int Revision { get; set; }

    /// <summary>A mask showing everything, for a picture of this size.</summary>
    public static LayerMask For(int pictureWidth, int pictureHeight)
    {
        var (w, h) = SizeFor(pictureWidth, pictureHeight);
        var a = new byte[w * h];
        Array.Fill(a, (byte)255);
        return new LayerMask { Width = w, Height = h, Alpha = a };
    }

    public static (int W, int H) SizeFor(int pictureWidth, int pictureHeight)
    {
        int w = Math.Max(1, pictureWidth), h = Math.Max(1, pictureHeight);
        var k = MathF.Min(1f, MaxSide / (float)Math.Max(w, h));
        return (Math.Max(1, (int)MathF.Round(w * k)), Math.Max(1, (int)MathF.Round(h * k)));
    }

    public LayerMask Clone() => new() { Width = Width, Height = Height, Alpha = (byte[])Alpha.Clone(), Revision = Revision };

    /// <summary>True when nothing is erased. Worked out once per revision: the panel asks every frame, and a 2048² mask
    /// has four million values.</summary>
    public bool IsFull
    {
        get
        {
            if (fullRevision != Revision || fullRevision == int.MinValue)
            {
                full = Array.TrueForAll(Alpha, a => a == 255);
                fullRevision = Revision;
            }
            return full;
        }
    }

    private int fullRevision = int.MinValue;
    private bool full;

    /// <summary>How much shows at <paramref name="st"/> (0–1), bilinear, edges clamped.</summary>
    public float Sample(Vector2 st)
    {
        float fx = st.X * Width - 0.5f, fy = st.Y * Height - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        int xa = Math.Clamp(x0, 0, Width - 1), xb = Math.Clamp(x0 + 1, 0, Width - 1);
        int ya = Math.Clamp(y0, 0, Height - 1), yb = Math.Clamp(y0 + 1, 0, Height - 1);
        var top = Alpha[ya * Width + xa] * (1 - tx) + Alpha[ya * Width + xb] * tx;
        var bottom = Alpha[yb * Width + xa] * (1 - tx) + Alpha[yb * Width + xb] * tx;
        return (top * (1 - ty) + bottom * ty) / 255f;
    }

    // ------------------------------------------------------------------ file

    private static readonly byte[] Magic = "SSM1"u8.ToArray();

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        ms.Write(Magic);
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            bw.Write(Width);
            bw.Write(Height);
        }
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true))
            z.Write(Alpha);
        return ms.ToArray();
    }

    public static LayerMask FromBytes(byte[] data)
    {
        if (data.Length < 12 || data[0] != Magic[0] || data[1] != Magic[1] || data[2] != Magic[2] || data[3] != Magic[3])
            throw new InvalidDataException("not a Skin Studio mask");
        int w = BitConverter.ToInt32(data, 4), h = BitConverter.ToInt32(data, 8);
        if (w <= 0 || h <= 0 || w > MaxSide || h > MaxSide)
            throw new InvalidDataException("bad mask size");
        var a = new byte[w * h];
        using var z = new ZLibStream(new MemoryStream(data, 12, data.Length - 12), CompressionMode.Decompress);
        var read = 0;
        while (read < a.Length)
        {
            var n = z.Read(a, read, a.Length - read);
            if (n == 0)
                throw new InvalidDataException("mask cut short");
            read += n;
        }
        return new LayerMask { Width = w, Height = h, Alpha = a };
    }
}

/// <summary>
/// One stroke of the eraser or the brush on a mask: round dabs along the mouse's path. Within a stroke each mask pixel
/// changes once, by the most any dab covered it, so going over the same spot again doesn't build up.
/// </summary>
public sealed class MaskStroke
{
    private readonly LayerMask mask;
    private readonly byte[] start;
    private readonly float[] cover;
    private readonly bool erase;
    private readonly float strength, hardness;
    private Vector2? last;

    /// <param name="erase">True: hide; false: bring back.</param>
    /// <param name="strength">0–1: how far one stroke goes.</param>
    /// <param name="hardness">0 = soft edge from the centre out, 1 = hard edge.</param>
    public MaskStroke(LayerMask mask, bool erase, float strength, float hardness)
    {
        this.mask = mask;
        start = (byte[])mask.Alpha.Clone();
        cover = new float[mask.Alpha.Length];
        this.erase = erase;
        this.strength = Math.Clamp(strength, 0f, 1f);
        this.hardness = Math.Clamp(hardness, 0f, 0.99f);
    }

    /// <summary>
    /// Paints from the last point to <paramref name="st"/> (picture coordinates) with a dab of
    /// <paramref name="radius"/> (picture coordinates on each axis). True when anything changed.
    /// </summary>
    public bool To(Vector2 st, Vector2 radius)
    {
        radius = Vector2.Max(radius, new Vector2(0.5f / mask.Width, 0.5f / mask.Height));
        var changed = false;
        if (last is { } from)
        {
            // Dabs a quarter of the radius apart, in pixels of the mask.
            var step = MathF.Min(radius.X, radius.Y) * 0.25f;
            var dist = Vector2.Distance(from, st);
            var n = Math.Clamp((int)MathF.Ceiling(dist / MathF.Max(step, 1e-6f)), 1, 2000);
            for (var i = 1; i <= n; i++)
                changed |= Dab(Vector2.Lerp(from, st, i / (float)n), radius);
        }
        else
            changed = Dab(st, radius);
        last = st;
        if (changed)
            mask.Revision++;
        return changed;
    }

    private bool Dab(Vector2 c, Vector2 r)
    {
        int w = mask.Width, h = mask.Height;
        var x0 = Math.Max(0, (int)MathF.Floor((c.X - r.X) * w));
        var x1 = Math.Min(w - 1, (int)MathF.Ceiling((c.X + r.X) * w));
        var y0 = Math.Max(0, (int)MathF.Floor((c.Y - r.Y) * h));
        var y1 = Math.Min(h - 1, (int)MathF.Ceiling((c.Y + r.Y) * h));
        var changed = false;
        for (var y = y0; y <= y1; y++)
        {
            var dy = ((y + 0.5f) / h - c.Y) / r.Y;
            for (var x = x0; x <= x1; x++)
            {
                var dx = ((x + 0.5f) / w - c.X) / r.X;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d >= 1f)
                    continue;
                var f = d <= hardness ? 1f : 1f - (d - hardness) / (1f - hardness);
                f = f * f * (3 - 2 * f); // smooth falloff
                var o = y * w + x;
                if (f <= cover[o])
                    continue;
                cover[o] = f;
                var k = strength * f;
                var s = start[o];
                var v = erase ? s * (1 - k) : s + (255 - s) * k;
                var b = (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
                if (b != mask.Alpha[o])
                {
                    mask.Alpha[o] = b;
                    changed = true;
                }
            }
        }
        return changed;
    }
}
