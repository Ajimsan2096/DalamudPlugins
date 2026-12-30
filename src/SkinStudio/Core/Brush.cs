using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public enum BrushTip
{
    Round,
    Airbrush,
    Pencil,
    Spray,
    Chalk,
    Image,
}

public readonly record struct BrushSettings(BrushTip Tip, float Hardness, float Strength, float Flow = 0.15f, int Seed = 1, BrushStamp? Stamp = null,
                                            float Taper = 0f)
{
    public bool Stamped => Tip == BrushTip.Image && Stamp is { Loaded: true };

    /// <summary>Each print is different, so held down it keeps printing instead of filling in.</summary>
    public bool Varies => Tip == BrushTip.Spray ||
                          Stamped && (Stamp!.Scatter > 0 || Stamp.AngleJitter > 0 || Stamp.SizeJitter > 0 || Stamp.OpacityJitter > 0 || Stamp.FlipJitter);

    /// <summary>How much of what is left one print of the held brush fills in.</summary>
    public float HeldFlow => Tip == BrushTip.Airbrush ? Flow : 0.12f;

    /// <summary>The time between prints while the brush is held still, and how long it has to be still first.</summary>
    public TimeSpan HeldEvery => TimeSpan.FromMilliseconds(Stamped && Varies ? 120 : 40);
    public TimeSpan HeldAfter => TimeSpan.FromMilliseconds(Tip is BrushTip.Airbrush or BrushTip.Spray ? 40 : 250);

    public float Falloff(float d)
    {
        if (d >= 1f)
            return 0f;
        switch (Tip)
        {
            case BrushTip.Pencil:
                return 1f;
            case BrushTip.Airbrush:
            {
                var f = 1f - d;
                return f * f * (3 - 2 * f);
            }
            default:
            {
                var hard = Math.Clamp(Hardness, 0f, 0.99f);
                var f = d <= hard ? 1f : 1f - (d - hard) / (1f - hard);
                return f * f * (3 - 2 * f);
            }
        }
    }

    public static float Chalk(float f, int x, int y) => Math.Clamp((f * 0.75f - Grain(x, y)) * 6f + 0.5f, 0f, 1f);

    public static float Grain(int x, int y)
    {
        var h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ 0x9E3779B9u;
        h ^= h >> 13;
        h *= 0x5bd1e995;
        h ^= h >> 15;
        return (h & 0xFFFF) / 65535f;
    }
}

internal readonly record struct StrokePoint(int Path, Vector2? St, Vector2 Radius, SurfaceDab? Dab, bool Held = false)
{
    public bool Lifted => St == null && Dab == null;
}

internal static class Dabs
{
    public const int Paths = 2;

    public static bool Along(Vector2? from, Vector2 to, Vector2 radius, BrushSettings brush, Func<Vector2, Vector2, bool> dab)
    {
        if (from is not { } a)
            return dab(to, Vector2.Zero);
        var tip = brush.Tip;
        var step = brush.Stamped
            ? MathF.Min(radius.X, radius.Y) * 2f * Math.Clamp(brush.Stamp!.Spacing, 0.02f, 3f)
            : MathF.Min(radius.X, radius.Y) * (tip == BrushTip.Spray ? 0.35f : tip == BrushTip.Airbrush ? 0.15f : 0.25f);
        var dist = Vector2.Distance(a, to);
        if (brush.Stamped && dist < step)
            return false;
        var n = Math.Clamp((int)MathF.Ceiling(dist / MathF.Max(step, 1e-6f)), 1, 2000);
        if (brush.Stamped)
            n = Math.Clamp((int)MathF.Floor(dist / MathF.Max(step, 1e-6f)), 1, 2000);
        var direction = to - a;
        var changed = false;
        for (var i = 1; i <= n; i++)
            changed |= dab(brush.Stamped ? a + direction * (i * step / MathF.Max(dist, 1e-9f)) : Vector2.Lerp(a, to, i / (float)n), direction);
        return changed;
    }

    public static Vector2? Advance(Vector2? from, Vector2 to, Vector2 radius, BrushSettings brush)
    {
        if (!brush.Stamped || from is not { } a)
            return to;
        var step = MathF.Min(radius.X, radius.Y) * 2f * Math.Clamp(brush.Stamp!.Spacing, 0.02f, 3f);
        var dist = Vector2.Distance(a, to);
        if (dist < step || step <= 0)
            return a;
        var n = Math.Clamp((int)MathF.Floor(dist / step), 1, 2000);
        return a + (to - a) * (n * step / dist);
    }

    public static Vector2[] Speckles(ref uint state, out float size)
    {
        size = 0.09f;
        var pts = new Vector2[14];
        for (var i = 0; i < pts.Length; i++)
        {
            var r = MathF.Sqrt(Next(ref state));
            var t = Next(ref state) * MathF.PI * 2;
            pts[i] = new Vector2(MathF.Cos(t), MathF.Sin(t)) * r * (1 - size);
        }
        return pts;
    }

    /// <summary>One print of the tip on a flat picture: how much of each pixel it covers, and its flow.</summary>
    public static bool Flat(int w, int h, Vector2 c, Vector2 direction, Vector2 r, BrushSettings brush, ref uint random,
                            Func<int, int, float, float, bool> cover)
    {
        if (brush.Stamped)
            return brush.Stamp!.Step(w, h, c * new Vector2(w, h), direction * new Vector2(w, h), (r.X * w + r.Y * h) / 2, ref random,
                                     (x, y, f) => cover(x, y, f, 1f));
        if (brush.Tip != BrushTip.Spray)
            return Disc(w, h, c, r, brush, brush.Tip == BrushTip.Airbrush ? brush.Flow : 1f, cover);
        var changed = false;
        foreach (var p in Speckles(ref random, out var size))
            changed |= Disc(w, h, c + p * r, r * size, brush, 1f, cover);
        return changed;
    }

    private static bool Disc(int w, int h, Vector2 c, Vector2 r, BrushSettings brush, float flow, Func<int, int, float, float, bool> cover)
    {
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
                if (f > 0 && brush.Tip == BrushTip.Chalk)
                    f = BrushSettings.Chalk(f, x, y);
                if (f > 0)
                    changed |= cover(x, y, f, flow);
            }
        }
        return changed;
    }

    public static float Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xFFFFFF) / (float)0x1000000;
    }
}

internal sealed class StrokeCover
{
    private readonly float[]?[] squares;
    private readonly int columns, width;

    public StrokeCover(int width, int height)
    {
        this.width = width;
        columns = (width + TileLog.Side - 1) / TileLog.Side;
        squares = new float[columns * ((height + TileLog.Side - 1) / TileLog.Side)][];
    }

    public ref float this[int x, int y] =>
        ref (squares[(y >> TileLog.Shift) * columns + (x >> TileLog.Shift)] ??= new float[TileLog.Side * TileLog.Side])
            [(y & TileLog.Side - 1) << TileLog.Shift | x & TileLog.Side - 1];

    /// <summary>Forgets the stroke and puts back what was under it.</summary>
    public void Restore(byte[] from, byte[] to, int bytesPerPixel, TileLog log)
    {
        var height = to.Length / bytesPerPixel / width;
        for (var i = 0; i < squares.Length; i++)
        {
            if (squares[i] is not { } square)
                continue;
            Array.Clear(square);
            int x = i % columns * TileLog.Side, y0 = i / columns * TileLog.Side, n = Math.Min(TileLog.Side, width - x);
            log.Touch(x, y0);
            for (var y = y0; y < Math.Min(height, y0 + TileLog.Side); y++)
                Buffer.BlockCopy(from, (y * width + x) * bytesPerPixel, to, (y * width + x) * bytesPerPixel, n * bytesPerPixel);
        }
    }
}

public sealed class PaintStroke : ICanvasStroke
{
    private readonly RgbaImage canvas;
    private readonly byte[] start;
    private readonly StrokeCover cover;
    private readonly TileLog log;
    private readonly BrushSettings brush;
    private readonly Vector4 color;
    private readonly bool erase, opaque;
    private readonly Vector2?[] last = new Vector2?[Dabs.Paths];
    private readonly SurfaceDab?[] lastDab = new SurfaceDab?[Dabs.Paths];
    private uint random;
    private SurfaceFootprint? skin;
    private Matrix3x2 uvToPicture = Matrix3x2.Identity;

    public const float MinRadius = 0.75f;

    private float thin = 1f;

    private readonly System.Collections.Generic.List<StrokePoint> points = new();
    private readonly StrokePoint?[] at = new StrokePoint?[Dabs.Paths];
    private readonly Vector2[] heading = new Vector2[Dabs.Paths];
    private bool holding;

    internal static float Thinness(Vector2 radius, int width, int height, float min) =>
        Math.Clamp(MathF.Min(radius.X * width, radius.Y * height) / min, 0.05f, 1f);

    public PaintStroke(RgbaImage canvas, BrushSettings brush, Vector4 color, bool erase, bool opaque = false, byte[]? before = null)
    {
        this.canvas = canvas;
        start = before ?? (byte[])canvas.Pixels.Clone();
        cover = new StrokeCover(canvas.Width, canvas.Height);
        log = TileLog.Of(canvas.Pixels, canvas.Width, canvas.Height);
        this.brush = brush;
        this.color = color;
        this.erase = erase;
        this.opaque = opaque;
        random = (uint)(brush.Seed * 2654435761u) | 1u;
    }

    public bool To(Vector2 st, Vector2 radius, int path = 0)
    {
        Note(new StrokePoint(path, st, radius, null));
        return Logged(Paint(st, radius, path));
    }

    public bool OnSurface(SurfaceFootprint skin, Matrix3x2 uvToPicture, SurfaceDab dab, int path = 0)
    {
        this.skin = skin;
        this.uvToPicture = uvToPicture;
        Note(new StrokePoint(path, null, Vector2.Zero, dab));
        return Logged(PaintSurface(dab, path));
    }

    private void Note(StrokePoint point)
    {
        if (!point.Held)
            at[point.Path] = point.Lifted ? null : point;
        if (brush.Taper > 0)
            points.Add(point);
    }

    /// <summary>The brush is held still: more paint where it is, up to the stroke's strength.</summary>
    public bool Hold(bool here = true, bool mirrored = true)
    {
        var changed = false;
        foreach (var point in at)
        {
            if (point is not { } p || !(p.Path == 0 ? here : mirrored))
                continue;
            Note(p with { Held = true });
            changed |= Hold(p, 1f);
        }
        return Logged(changed);
    }

    private bool Hold(StrokePoint p, float scale)
    {
        int w = canvas.Width, h = canvas.Height;
        holding = !brush.Varies;
        try
        {
            if (p.Dab is { } d)
            {
                d = SurfaceDabs.AtLeast(skin!, uvToPicture, w, h, d with { Radius = d.Radius * scale }, MinRadius, out thin);
                return SurfaceDabs.Dab(skin!, uvToPicture, w, h, d, heading[p.Path], brush, ref random, (x, y, _, f, flow) => Cover(x, y, f, flow, Strength));
            }
            var radius = p.Radius * scale;
            thin = Thinness(radius, w, h, MinRadius);
            return Dab(p.St!.Value, heading[p.Path], Vector2.Max(radius, new Vector2(MinRadius / w, MinRadius / h)));
        }
        finally
        {
            holding = false;
        }
    }

    private bool Logged(bool changed)
    {
        if (changed)
            log.Commit();
        return changed;
    }

    private bool PaintSurface(SurfaceDab dab, int path)
    {
        int w = canvas.Width, h = canvas.Height;
        dab = SurfaceDabs.AtLeast(skin!, uvToPicture, w, h, dab, MinRadius, out thin);
        var changed = SurfaceDabs.Along(lastDab[path], dab, brush, (d, direction) =>
        {
            heading[path] = direction;
            return SurfaceDabs.Dab(skin!, uvToPicture, w, h, d, direction, brush, ref random, (x, y, _, f, flow) => Cover(x, y, f, flow, Strength));
        });
        lastDab[path] = SurfaceDabs.Advance(lastDab[path], dab, brush);
        return changed;
    }

    private float Strength => Math.Clamp(brush.Strength * (erase ? 1f : color.W), 0f, 1f) * thin;

    public bool Finish()
    {
        var taper = brush.Stamped ? 0f : Math.Clamp(brush.Taper, 0f, 0.5f);
        if (taper <= 0 || points.Count == 0)
            return false;
        var size = new Vector2(canvas.Width, canvas.Height);
        float Distance(StrokePoint a, StrokePoint b) =>
            a.Dab is { } da && b.Dab is { } db ? Vector3.Distance(da.Point, db.Point)
            : a.St is { } sa && b.St is { } sb ? Vector2.Distance(sa * size, sb * size) : 0f;
        float Width(StrokePoint a) =>
            a.Dab is { } d ? d.Radius : MathF.Max(a.Radius.X * size.X, a.Radius.Y * size.Y);
        var total = new float[Dabs.Paths];
        var widest = new float[Dabs.Paths];
        var prevPoint = new StrokePoint?[Dabs.Paths];
        foreach (var pt in points)
        {
            if (pt.Held)
                continue;
            var lifted = pt.Lifted;
            if (!lifted && prevPoint[pt.Path] is { } pp)
                total[pt.Path] += Distance(pt, pp);
            if (!lifted)
                widest[pt.Path] = MathF.Max(widest[pt.Path], Width(pt));
            prevPoint[pt.Path] = lifted ? null : pt;
        }
        var tapered = false;
        for (var p = 0; p < Dabs.Paths; p++)
            if (total[p] > widest[p] * 2)
                tapered = true;
        if (!tapered)
            return false;
        cover.Restore(start, canvas.Pixels, 4, log);
        random = (uint)(brush.Seed * 2654435761u) | 1u;
        Array.Clear(last);
        Array.Clear(lastDab);
        Array.Clear(prevPoint);
        var done = new float[Dabs.Paths];
        float Scale(int p, float d)
        {
            if (total[p] <= widest[p] * 2)
                return 1f;
            var reach = MathF.Max(taper * total[p], 1e-6f);
            return Math.Clamp(MathF.Min(d, total[p] - d) / reach, 0.02f, 1f);
        }
        foreach (var pt in points)
        {
            var p = pt.Path;
            if (pt.Held)
            {
                Hold(pt, Scale(p, done[p]));
                continue;
            }
            if (pt.Lifted)
            {
                last[p] = null;
                lastDab[p] = null;
                prevPoint[p] = null;
                continue;
            }
            if (prevPoint[p] is not { } from)
            {
                if (pt.Dab is { } d0)
                    PaintSurface(d0 with { Radius = d0.Radius * Scale(p, done[p]) }, p);
                else
                    Paint(pt.St!.Value, pt.Radius * Scale(p, done[p]), p);
                prevPoint[p] = pt;
                continue;
            }
            var len = Distance(pt, from);
            if (pt.Dab is { } to && from.Dab is { } a)
            {
                var steps = Math.Clamp((int)MathF.Ceiling(len / MathF.Max(1e-6f, MathF.Min(a.Radius, to.Radius) * 0.25f)), 1, 4000);
                for (var i = 1; i <= steps; i++)
                {
                    var t = i / (float)steps;
                    var d = SurfaceDab.Lerp(a, to, t);
                    PaintSurface(d with { Radius = d.Radius * Scale(p, done[p] + len * t) }, p);
                }
            }
            else if (pt.St is { } toSt && from.St is { } fromSt)
            {
                var px = MathF.Min(pt.Radius.X * size.X, pt.Radius.Y * size.Y);
                var steps = Math.Clamp((int)MathF.Ceiling(len / MathF.Max(0.5f, px * 0.25f)), 1, 4000);
                for (var i = 1; i <= steps; i++)
                {
                    var t = i / (float)steps;
                    var r = Vector2.Lerp(from.Radius, pt.Radius, t);
                    Paint(Vector2.Lerp(fromSt, toSt, t), r * Scale(p, done[p] + len * t), p);
                }
            }
            done[p] += len;
            prevPoint[p] = pt;
        }
        return Logged(true);
    }

    private bool Paint(Vector2 st, Vector2 radius, int path)
    {
        thin = Thinness(radius, canvas.Width, canvas.Height, MinRadius);
        radius = Vector2.Max(radius, new Vector2(MinRadius / canvas.Width, MinRadius / canvas.Height));
        var changed = Dabs.Along(last[path], st, radius, brush, (c, d) =>
        {
            heading[path] = d;
            return Dab(c, d, radius);
        });
        last[path] = Dabs.Advance(last[path], st, radius, brush);
        return changed;
    }

    public void Lift(int path)
    {
        last[path] = null;
        lastDab[path] = null;
        Note(new StrokePoint(path, null, Vector2.Zero, null));
    }

    private bool Dab(Vector2 c, Vector2 direction, Vector2 r)
    {
        var strength = Strength;
        return Dabs.Flat(canvas.Width, canvas.Height, c, direction, r, brush, ref random, (x, y, f, flow) => Cover(x, y, f, flow, strength));
    }

    private bool Cover(int x, int y, float f, float flow, float strength)
    {
        ref var had = ref cover[x, y];
        if (holding)
            flow = brush.HeldFlow;
        var cov = holding || brush.Tip == BrushTip.Airbrush ? had + f * flow * (1 - had) : MathF.Max(had, f);
        if (cov <= had)
            return false;
        had = cov;
        if (!Mix((y * canvas.Width + x) * 4, strength * cov, canvas.Pixels))
            return false;
        log.Touch(x, y);
        return true;
    }

    private bool Mix(int o, float k, byte[] px)
    {
        float sr = start[o] / 255f, sg = start[o + 1] / 255f, sb = start[o + 2] / 255f, sa = start[o + 3] / 255f;
        float r, g, b, a;
        if (opaque)
        {
            var target = erase ? new Vector3(PaintCanvas.FlatHeight / 255f) : new Vector3(color.X, color.Y, color.Z);
            r = sr + (target.X - sr) * k;
            g = sg + (target.Y - sg) * k;
            b = sb + (target.Z - sb) * k;
            a = sa;
        }
        else if (erase)
        {
            (r, g, b) = (sr, sg, sb);
            a = sa * (1 - k);
        }
        else
        {
            a = sa + (1 - sa) * k;
            if (a <= 1e-5f)
                return false;
            r = (sr * sa * (1 - k) + color.X * k) / a;
            g = (sg * sa * (1 - k) + color.Y * k) / a;
            b = (sb * sa * (1 - k) + color.Z * k) / a;
        }
        var changed = false;
        Set(o, r, ref changed, px);
        Set(o + 1, g, ref changed, px);
        Set(o + 2, b, ref changed, px);
        Set(o + 3, a, ref changed, px);
        return changed;
    }

    private static void Set(int o, float v, ref bool changed, byte[] px)
    {
        var b = (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        if (px[o] == b)
            return;
        px[o] = b;
        changed = true;
    }
}

public static class PaintCanvas
{
    public const int MaxSide = 4096;

    public const byte FlatHeight = 128;

    public static RgbaImage Blank(LayerKind kind, int textureWidth, int textureHeight)
    {
        var k = MathF.Min(1f, MaxSide / (float)Math.Max(1, Math.Max(textureWidth, textureHeight)));
        int w = Math.Max(16, (int)MathF.Round(textureWidth * k)), h = Math.Max(16, (int)MathF.Round(textureHeight * k));
        var px = new byte[w * h * 4];
        if (kind == LayerKind.Normal)
            for (var i = 0; i < px.Length; i += 4)
            {
                px[i] = px[i + 1] = px[i + 2] = FlatHeight;
                px[i + 3] = 255;
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    public static RgbaImage Copy(RgbaImage img)
    {
        var copy = new RgbaImage { Width = img.Width, Height = img.Height, Pixels = (byte[])img.Pixels.Clone() };
        TileLog.Continue(img.Pixels, copy.Pixels, img.Width, img.Height);
        return copy;
    }
}
