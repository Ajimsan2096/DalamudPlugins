using System;
using System.Collections.Generic;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public sealed class PaintedTransform
{
    public const float MaxExtent = 0.4f;

    private readonly SurfaceFootprint skin;
    private readonly Matrix3x2 uvToPicture;
    private readonly RgbaImage[] originals;
    private readonly bool[] opaque;
    private readonly PlaneMap plane;
    private readonly Vector2 box;
    private readonly float pixel;

    public Vector2 Offset { get; set; }
    public float Angle { get; set; }
    public float Scale { get; set; } = 1f;
    public bool Flip { get; set; }

    public float Thickness { get; set; } = 1f;
    public float Bend { get; set; }
    public bool Across { get; set; }
    public float Axis { get; }

    public SurfaceDab Frame { get; }
    public float Extent { get; }

    private PaintedTransform(SurfaceFootprint skin, Matrix3x2 uvToPicture, RgbaImage[] originals, bool[] opaque, SurfaceDab frame, float extent,
                             float axis, Vector2 box)
    {
        Axis = axis;
        this.box = box;
        this.skin = skin;
        this.uvToPicture = uvToPicture;
        this.originals = originals;
        this.opaque = opaque;
        Frame = frame;
        Extent = extent;
        var reach = extent * 1.1f + 0.005f;
        var ppu = skin.PixelsPerUnit(frame.Point, uvToPicture, originals[0].Width, originals[0].Height);
        pixel = ppu > 0 ? 1f / ppu : 0f;
        plane = skin.Flatten(frame with { Radius = reach }, reach, ppu > 0 ? 0.5f / ppu : reach / 512f);
    }

    public enum Problem { None, Empty, Spread }

    public static bool IsPainted(RgbaImage img, int x, int y, bool opaque)
    {
        var o = (y * img.Width + x) * 4;
        if (!opaque)
            return img.Pixels[o + 3] > 0;
        const int flat = PaintCanvas.FlatHeight;
        return Math.Abs(img.Pixels[o] - flat) > 1 || Math.Abs(img.Pixels[o + 1] - flat) > 1 || Math.Abs(img.Pixels[o + 2] - flat) > 1;
    }

    public static PaintedTransform? Start(SurfaceFootprint skin, Matrix3x2 uvToPicture, IReadOnlyList<(RgbaImage Image, bool Opaque)> layers,
                                          Vector3 up, out Problem problem)
    {
        problem = Problem.Empty;
        if (layers.Count == 0)
            return null;
        var points = new List<(Vector3 Point, Vector3 Normal)>();
        foreach (var (img, op) in layers)
            points.AddRange(skin.Points(uvToPicture, img.Width, img.Height, (x, y) => IsPainted(img, x, y, op)));
        if (points.Count == 0)
            return null;
        var centre = Vector3.Zero;
        var normal = Vector3.Zero;
        foreach (var (p, n) in points)
        {
            centre += p;
            normal += n;
        }
        centre /= points.Count;
        if (normal.LengthSquared() < 1e-12f)
            normal = Vector3.UnitZ;
        normal = Vector3.Normalize(normal);
        var extent = 0f;
        var away = 0;
        foreach (var (p, n) in points)
        {
            extent = MathF.Max(extent, Vector3.Distance(p, centre));
            if (Vector3.Dot(n, normal) < SurfaceDab.MinFacing)
                away++;
        }
        if (extent > MaxExtent || away > points.Count / 50)
        {
            problem = Problem.Spread;
            return null;
        }
        var right = Vector3.Cross(up, normal);
        var frame = SurfaceDab.At(centre, normal, right.LengthSquared() > 1e-8f ? right : Vector3.UnitX, -up, 1f);
        if (frame == null)
            return null;
        problem = Problem.None;
        extent = 0f;
        var laid = points.ConvertAll(p => frame.Value.Unrolled(p.Point, p.Normal));
        foreach (var p in laid)
            extent = MathF.Max(extent, p.Length());
        var axis = LongestWay(laid);
        var (sin, cos) = MathF.SinCos(axis);
        var box = new Vector2(0.002f);
        foreach (var p in laid)
            box = Vector2.Max(box, 2 * Vector2.Abs(new Vector2(p.X * cos + p.Y * sin, p.Y * cos - p.X * sin)));
        var originals = new RgbaImage[layers.Count];
        var opaque = new bool[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            originals[i] = layers[i].Image;
            opaque[i] = layers[i].Opaque;
        }
        return new PaintedTransform(skin, uvToPicture, originals, opaque, frame.Value, MathF.Max(extent, 0.002f), axis, box);
    }

    private static float LongestWay(List<Vector2> points)
    {
        var mean = Vector2.Zero;
        foreach (var p in points)
            mean += p;
        mean /= points.Count;
        double xx = 0, yy = 0, xy = 0;
        foreach (var p in points)
        {
            var d = p - mean;
            xx += d.X * d.X;
            yy += d.Y * d.Y;
            xy += d.X * d.Y;
        }
        var spread = Math.Sqrt((xx - yy) * (xx - yy) + 4 * xy * xy);
        return spread < 0.25 * (xx + yy) ? 0f : (float)(0.5 * Math.Atan2(2 * xy, xx - yy));
    }

    private Bender Bender => new(Bend, Across ? box.Y : box.X, false);

    private float ShapedExtent()
    {
        if (!Bender.Active && MathF.Abs(Thickness - 1f) < 1e-4f)
            return Extent;
        var size = Across ? new Vector2(box.Y, box.X) : box;
        return Bender.Reach(size with { Y = size.Y * Thickness });
    }

    private Vector2 Source(Vector2 at)
    {
        var d = (at - Offset) / MathF.Max(Scale, 1e-4f);
        var (sin, cos) = MathF.SinCos(-Angle);
        var r = new Vector2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
        if (Flip)
            r.X = -r.X;
        var bender = Bender;
        if (!bender.Active && MathF.Abs(Thickness - 1f) < 1e-4f)
            return r;
        var (s, c) = MathF.SinCos(Across ? Axis + MathF.PI / 2 : Axis);
        var q = bender.Unbend(new Vector2(r.X * c + r.Y * s, r.Y * c - r.X * s));
        q.Y /= MathF.Max(Thickness, 1e-3f);
        return new Vector2(q.X * c - q.Y * s, q.X * s + q.Y * c);
    }

    public PaintedTransform Copy() => (PaintedTransform)MemberwiseClone();

    public RgbaImage[] Apply()
    {
        var result = new RgbaImage[originals.Length];
        var reach = Offset.Length() + MathF.Max(Extent, ShapedExtent() * Scale) + 0.005f;
        var frame = Frame with { Radius = reach };
        var n = Math.Clamp((int)MathF.Ceiling(1f / MathF.Max(MathF.Min(Scale, Scale * Thickness), 0.05f) - 0.25f), 1, 5);
        for (var i = 0; i < originals.Length; i++)
        {
            var src = originals[i];
            var dst = PaintCanvas.Copy(src);
            var log = TileLog.Of(dst.Pixels, dst.Width, dst.Height);
            var o = opaque[i];
            var size = new Vector2(src.Width, src.Height);
            skin.Each(frame, 1f, uvToPicture, src.Width, src.Height, (x, y, local) =>
            {
                var at = (y * src.Width + x) * 4;
                var sum = Vector4.Zero;
                for (var k = 0; k < n * n; k++)
                {
                    var within = new Vector2((k % n + 0.5f) / n - 0.5f, (k / n + 0.5f) / n - 0.5f) * pixel;
                    sum += plane.Uv(Source(local * reach + within), out var uv)
                        ? Sample(src, Vector2.Transform(uv, uvToPicture) * size - new Vector2(0.5f), o)
                        : Nothing(o);
                }
                Write(sum / (n * n), o, dst.Pixels, at);
                log.Touch(x, y);
                return true;
            });
            log.Commit();
            result[i] = dst;
        }
        return result;
    }

    private static Vector4 Nothing(bool opaque) =>
        opaque ? new Vector4(PaintCanvas.FlatHeight, PaintCanvas.FlatHeight, PaintCanvas.FlatHeight, 255) : Vector4.Zero;

    private static Vector4 Sample(RgbaImage img, Vector2 p, bool opaque)
    {
        int x0 = (int)MathF.Floor(p.X), y0 = (int)MathF.Floor(p.Y);
        float tx = p.X - x0, ty = p.Y - y0;
        var sum = Vector4.Zero;
        var weight = 0f;
        for (var k = 0; k < 4; k++)
        {
            int x = x0 + (k & 1), y = y0 + (k >> 1);
            var w = ((k & 1) == 1 ? tx : 1 - tx) * ((k >> 1) == 1 ? ty : 1 - ty);
            if (w <= 0)
                continue;
            Vector4 c;
            if (x < 0 || y < 0 || x >= img.Width || y >= img.Height)
                c = Nothing(opaque);
            else
            {
                var o = (y * img.Width + x) * 4;
                c = new Vector4(img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]);
            }
            if (!opaque)
                c = new Vector4(c.X * c.W, c.Y * c.W, c.Z * c.W, c.W) / 255f * new Vector4(1, 1, 1, 255);
            sum += c * w;
            weight += w;
        }
        return weight <= 0 ? Nothing(opaque) : sum / weight;
    }

    private static void Write(Vector4 sum, bool opaque, byte[] dst, int at)
    {
        if (!opaque)
        {
            var a = sum.W;
            if (a < 0.5f)
            {
                dst[at] = dst[at + 1] = dst[at + 2] = dst[at + 3] = 0;
                return;
            }
            sum = new Vector4(sum.X / a * 255f, sum.Y / a * 255f, sum.Z / a * 255f, a);
        }
        dst[at] = (byte)Math.Clamp((int)MathF.Round(sum.X), 0, 255);
        dst[at + 1] = (byte)Math.Clamp((int)MathF.Round(sum.Y), 0, 255);
        dst[at + 2] = (byte)Math.Clamp((int)MathF.Round(sum.Z), 0, 255);
        dst[at + 3] = opaque ? (byte)255 : (byte)Math.Clamp((int)MathF.Round(sum.W), 0, 255);
    }
}
