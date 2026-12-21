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
            throw new InvalidDataException("not a Body Studio mask");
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
    private readonly BrushSettings brush;
    private readonly Vector2?[] last = new Vector2?[Dabs.Paths];
    private readonly SurfaceDab?[] lastDab = new SurfaceDab?[Dabs.Paths];
    private uint random;
    private float thin = 1f;

    /// <param name="erase">True: hide; false: bring back.</param>
    /// <param name="strength">0–1: how far one stroke goes.</param>
    /// <param name="hardness">0 = soft edge from the centre out, 1 = hard edge.</param>
    public MaskStroke(LayerMask mask, bool erase, float strength, float hardness)
        : this(mask, erase, new BrushSettings(BrushTip.Round, hardness, strength))
    {
    }

    /// <param name="erase">True: hide; false: bring back.</param>
    /// <param name="brush">The tip, its hardness and the strength of the stroke (0–1: how far one stroke goes).</param>
    public MaskStroke(LayerMask mask, bool erase, BrushSettings brush)
    {
        this.mask = mask;
        start = (byte[])mask.Alpha.Clone();
        cover = new float[mask.Alpha.Length];
        this.erase = erase;
        this.brush = brush with { Strength = Math.Clamp(brush.Strength, 0f, 1f) };
        random = (uint)(brush.Seed * 2654435761u) | 1u;
    }

    /// <summary>
    /// Paints from the last point to <paramref name="st"/> (picture coordinates) with a dab of
    /// <paramref name="radius"/> (picture coordinates on each axis). True when anything changed.
    /// </summary>
    /// <param name="path">Which line of the stroke: 0 the brush, 1 its mirror image on the other side. Both share the
    /// stroke, so where they cross a pixel still changes only once.</param>
    public bool To(Vector2 st, Vector2 radius, int path = 0)
    {
        // At least half a pixel; a thinner brush changes that line less, by how much of it the brush would cover.
        thin = PaintStroke.Thinness(radius, mask.Width, mask.Height, 0.5f);
        radius = Vector2.Max(radius, new Vector2(0.5f / mask.Width, 0.5f / mask.Height));
        var changed = Dabs.Along(last[path], st, radius, brush, (c, d) => Dab(c, d, radius));
        last[path] = Dabs.Advance(last[path], st, radius, brush);
        if (changed)
            mask.Revision++;
        return changed;
    }

    /// <summary>
    /// Paints from the last dab to <paramref name="dab"/> on the body (the 3D view), on every piece of the texture
    /// the dab covers there (see <see cref="PaintStroke.OnSurface"/>). True when anything changed.
    /// </summary>
    public bool OnSurface(SurfaceFootprint skin, Matrix3x2 uvToPicture, SurfaceDab dab, int path = 0)
    {
        int w = mask.Width, h = mask.Height;
        dab = SurfaceDabs.AtLeast(skin, uvToPicture, w, h, dab, 0.5f, out thin);
        var changed = SurfaceDabs.Along(lastDab[path], dab, brush, (d, direction) =>
            SurfaceDabs.Dab(skin, uvToPicture, w, h, d, direction, brush, ref random, (x, y, f, flow) => Cover(y * w + x, f, flow)));
        lastDab[path] = SurfaceDabs.Advance(lastDab[path], dab, brush);
        if (changed)
            mask.Revision++;
        return changed;
    }

    /// <summary>The line <paramref name="path"/> stops here (its mirror left the skin): the next point starts afresh.</summary>
    public void Lift(int path)
    {
        last[path] = null;
        lastDab[path] = null;
    }

    private bool Dab(Vector2 c, Vector2 direction, Vector2 r)
    {
        if (brush.Stamped)
        {
            int w = mask.Width, h = mask.Height;
            return brush.Stamp!.Step(w, h, c * new Vector2(w, h), direction * new Vector2(w, h), (r.X * w + r.Y * h) / 2, ref random,
                                     (x, y, f) => Cover(y * w + x, f, 1f));
        }
        if (brush.Tip == BrushTip.Spray)
        {
            var any = false;
            foreach (var p in Dabs.Speckles(ref random, out var size))
                any |= Disc(c + p * r, r * size, 1f);
            return any;
        }
        return Disc(c, r, brush.Tip == BrushTip.Airbrush ? brush.Flow : 1f);
    }

    private bool Disc(Vector2 c, Vector2 r, float flow)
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
                var f = brush.Falloff(MathF.Sqrt(dx * dx + dy * dy));
                if (f <= 0)
                    continue;
                if (brush.Tip == BrushTip.Chalk)
                {
                    f = BrushSettings.Chalk(f, x, y);
                    if (f <= 0)
                        continue;
                }
                changed |= Cover(y * w + x, f, flow);
            }
        }
        return changed;
    }

    /// <summary>A mask pixel covered by <paramref name="f"/> of a dab: changed by the most the stroke covered it.</summary>
    private bool Cover(int o, float f, float flow)
    {
        var cov = brush.Tip == BrushTip.Airbrush ? cover[o] + f * flow * (1 - cover[o]) : MathF.Max(cover[o], f);
        if (cov <= cover[o])
            return false;
        cover[o] = cov;
        var k = brush.Strength * thin * cov;
        var s = start[o];
        var v = erase ? s * (1 - k) : s + (255 - s) * k;
        var b = (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
        if (b == mask.Alpha[o])
            return false;
        mask.Alpha[o] = b;
        return true;
    }
}
