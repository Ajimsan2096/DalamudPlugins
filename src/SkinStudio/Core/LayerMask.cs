using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace SkinStudio.Core;

public sealed class LayerMask
{
    public const int MaxSide = 2048;

    private int fullRevision = int.MinValue;
    private bool full;

    private static readonly byte[] Magic = "SSM1"u8.ToArray();

    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Alpha { get; init; }

    public int Revision { get; set; }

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

    public LayerMask Clone()
    {
        var copy = new LayerMask { Width = Width, Height = Height, Alpha = (byte[])Alpha.Clone(), Revision = Revision };
        TileLog.Continue(Alpha, copy.Alpha, Width, Height);
        return copy;
    }

    public bool IsFull
    {
        get
        {
            var now = Revision;
            if (fullRevision != now || fullRevision == int.MinValue)
            {
                full = Alpha.AsSpan().IndexOfAnyExcept((byte)255) < 0;
                fullRevision = now;
            }
            return full;
        }
    }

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

public sealed class MaskStroke
{
    private readonly LayerMask mask;
    private readonly byte[] start;
    private readonly StrokeCover cover;
    private readonly TileLog log;
    private readonly bool erase;
    private readonly BrushSettings brush;
    private readonly Vector2?[] last = new Vector2?[Dabs.Paths];
    private readonly SurfaceDab?[] lastDab = new SurfaceDab?[Dabs.Paths];
    private readonly StrokePoint?[] at = new StrokePoint?[Dabs.Paths];
    private readonly Vector2[] heading = new Vector2[Dabs.Paths];
    private SurfaceFootprint? skin;
    private Matrix3x2 uvToPicture;
    private bool holding;
    private uint random;
    private float thin = 1f;

    public MaskStroke(LayerMask mask, bool erase, float strength, float hardness)
        : this(mask, erase, new BrushSettings(BrushTip.Round, hardness, strength))
    {
    }

    public MaskStroke(LayerMask mask, bool erase, BrushSettings brush, byte[]? before = null)
    {
        this.mask = mask;
        start = before ?? (byte[])mask.Alpha.Clone();
        cover = new StrokeCover(mask.Width, mask.Height);
        log = TileLog.Of(mask.Alpha, mask.Width, mask.Height);
        this.erase = erase;
        this.brush = brush with { Strength = Math.Clamp(brush.Strength, 0f, 1f) };
        random = (uint)(brush.Seed * 2654435761u) | 1u;
    }

    public bool To(Vector2 st, Vector2 radius, int path = 0)
    {
        thin = PaintStroke.Thinness(radius, mask.Width, mask.Height, 0.5f);
        at[path] = new StrokePoint(path, st, radius, null);
        radius = Vector2.Max(radius, new Vector2(0.5f / mask.Width, 0.5f / mask.Height));
        var changed = Dabs.Along(last[path], st, radius, brush, (c, d) =>
        {
            heading[path] = d;
            return Dab(c, d, radius);
        });
        last[path] = Dabs.Advance(last[path], st, radius, brush);
        return Logged(changed);
    }

    public bool OnSurface(SurfaceFootprint skin, Matrix3x2 uvToPicture, SurfaceDab dab, int path = 0)
    {
        (this.skin, this.uvToPicture) = (skin, uvToPicture);
        at[path] = new StrokePoint(path, null, Vector2.Zero, dab);
        int w = mask.Width, h = mask.Height;
        dab = SurfaceDabs.AtLeast(skin, uvToPicture, w, h, dab, 0.5f, out thin);
        var changed = SurfaceDabs.Along(lastDab[path], dab, brush, (d, direction) =>
        {
            heading[path] = direction;
            return SurfaceDabs.Dab(skin, uvToPicture, w, h, d, direction, brush, ref random, (x, y, f, flow) => Cover(x, y, f, flow));
        });
        lastDab[path] = SurfaceDabs.Advance(lastDab[path], dab, brush);
        return Logged(changed);
    }

    /// <summary>The brush is held still: more of the same where it is, up to the stroke's strength.</summary>
    public bool Hold(bool here = true, bool mirrored = true)
    {
        int w = mask.Width, h = mask.Height;
        var changed = false;
        holding = !brush.Varies;
        try
        {
            foreach (var point in at)
            {
                if (point is not { } p || !(p.Path == 0 ? here : mirrored))
                    continue;
                if (p.Dab is { } on)
                {
                    var d = SurfaceDabs.AtLeast(skin!, uvToPicture, w, h, on, 0.5f, out thin);
                    changed |= SurfaceDabs.Dab(skin!, uvToPicture, w, h, d, heading[p.Path], brush, ref random, (x, y, f, flow) => Cover(x, y, f, flow));
                    continue;
                }
                thin = PaintStroke.Thinness(p.Radius, w, h, 0.5f);
                changed |= Dab(p.St!.Value, heading[p.Path], Vector2.Max(p.Radius, new Vector2(0.5f / w, 0.5f / h)));
            }
        }
        finally
        {
            holding = false;
        }
        return Logged(changed);
    }

    private bool Logged(bool changed)
    {
        if (changed)
        {
            log.Commit();
            mask.Revision++;
        }
        return changed;
    }

    public void Lift(int path)
    {
        at[path] = null;
        last[path] = null;
        lastDab[path] = null;
    }

    private bool Dab(Vector2 c, Vector2 direction, Vector2 r)
    {
        if (brush.Stamped)
        {
            int w = mask.Width, h = mask.Height;
            return brush.Stamp!.Step(w, h, c * new Vector2(w, h), direction * new Vector2(w, h), (r.X * w + r.Y * h) / 2, ref random,
                                     (x, y, f) => Cover(x, y, f, 1f));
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
                changed |= Cover(x, y, f, flow);
            }
        }
        return changed;
    }

    private bool Cover(int x, int y, float f, float flow)
    {
        ref var had = ref cover[x, y];
        if (holding)
            flow = brush.HeldFlow;
        var cov = holding || brush.Tip == BrushTip.Airbrush ? had + f * flow * (1 - had) : MathF.Max(had, f);
        if (cov <= had)
            return false;
        had = cov;
        var o = y * mask.Width + x;
        var k = brush.Strength * thin * cov;
        var s = start[o];
        var v = erase ? s * (1 - k) : s + (255 - s) * k;
        var b = (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
        if (b == mask.Alpha[o])
            return false;
        mask.Alpha[o] = b;
        log.Touch(x, y);
        return true;
    }
}
