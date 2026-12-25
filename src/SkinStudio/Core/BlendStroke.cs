using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public enum BlendTool
{
    /// <summary>Drags and mixes the colours that are already there, like a finger on wet paint.</summary>
    Smudge,
    /// <summary>Softens what is under the brush without moving it.</summary>
    Blur,
}

/// <summary>What a stroke on a painted layer does, whatever the tool.</summary>
public interface ICanvasStroke
{
    bool To(Vector2 st, Vector2 radius, int path = 0);
    bool OnSurface(SurfaceFootprint skin, Matrix3x2 uvToPicture, SurfaceDab dab, int path = 0);
    bool Hold(bool here = true, bool mirrored = true);
    void Lift(int path);
    bool Finish();
}

/// <summary>
/// A stroke that works with the paint of the layer instead of adding any. Each print looks at the paint around it on a flat
/// grid centred on the brush. In 3D that grid lies on the skin, so the paint crosses the texture's seams.
/// </summary>
public sealed class BlendStroke : ICanvasStroke
{
    private const float MinRadius = 1f;

    /// <summary>The widest blur, in brush radii (the gaussian's sigma), and the finest, in pixels.</summary>
    private const float WidestBlur = 0.35f, FinestBlur = 0.8f;

    /// <summary>
    /// How much of its paint the finger keeps at each print, at full strength; the rest it takes from what is under it, where its last
    /// print is already. So the paint follows the finger at this part of its speed, however close together the prints are.
    /// </summary>
    private const float Carried = 0.95f;

    private readonly RgbaImage canvas;
    private readonly byte[] start;
    private readonly StrokeCover cover;
    private readonly TileLog log;
    private readonly BrushSettings brush;
    private readonly BlendTool tool;
    private readonly float strength, reach;
    private readonly Path[] paths = { new(), new() };
    private readonly PaintGrid under = new();
    private SurfaceFootprint? skin;
    private Matrix3x2 uvToPicture = Matrix3x2.Identity;
    private uint random;
    private bool holding;

    private sealed class Path
    {
        public Spot? Last, At;
        public Vector2 Heading;
        public PaintGrid? Finger;
    }

    /// <summary>Where the brush is: flat on the picture, or on the skin. <paramref name="Pixels"/> is its radius in the picture.</summary>
    private readonly record struct Spot(Vector2 St, Vector2 Radius, SurfaceDab? Dab, Vector2 Pixels, float Thin);

    public BlendStroke(RgbaImage canvas, BrushSettings brush, BlendTool tool, byte[]? before = null)
    {
        this.canvas = canvas;
        this.brush = brush;
        this.tool = tool;
        start = before ?? (byte[])canvas.Pixels.Clone();
        cover = new StrokeCover(canvas.Width, canvas.Height);
        log = TileLog.Of(canvas.Pixels, canvas.Width, canvas.Height);
        strength = Math.Clamp(brush.Strength, 0f, 1f);
        reach = brush.Stamped ? 1.4143f + 2f * Math.Clamp(brush.Stamp!.Scatter, 0f, 2f) : brush.Tip == BrushTip.Spray ? 1.1f : 1f;
        random = (uint)(brush.Seed * 2654435761u) | 1u;
    }

    public bool To(Vector2 st, Vector2 radius, int path = 0)
    {
        var size = new Vector2(canvas.Width, canvas.Height);
        var thin = PaintStroke.Thinness(radius, canvas.Width, canvas.Height, MinRadius);
        radius = Vector2.Max(radius, new Vector2(MinRadius) / size);
        return Move(new Spot(st, radius, null, radius * size, thin), paths[path]);
    }

    public bool OnSurface(SurfaceFootprint skin, Matrix3x2 uvToPicture, SurfaceDab dab, int path = 0)
    {
        (this.skin, this.uvToPicture) = (skin, uvToPicture);
        dab = SurfaceDabs.AtLeast(skin, uvToPicture, canvas.Width, canvas.Height, dab, MinRadius, out var thin);
        var pixels = dab.Radius * skin.PixelsPerUnit(dab.Point, uvToPicture, canvas.Width, canvas.Height);
        return Move(new Spot(default, default, dab, new Vector2(MathF.Max(pixels, MinRadius)), thin), paths[path]);
    }

    /// <summary>The brush is held still: the blur fills in its soft edges. A finger that doesn't move drags nothing.</summary>
    public bool Hold(bool here = true, bool mirrored = true)
    {
        if (tool == BlendTool.Smudge)
            return false;
        var changed = false;
        holding = !brush.Varies;
        try
        {
            for (var i = 0; i < paths.Length; i++)
                if (paths[i].At is { } spot && (i == 0 ? here : mirrored))
                    changed |= Print(spot, paths[i]);
        }
        finally
        {
            holding = false;
        }
        return Logged(changed);
    }

    public void Lift(int path)
    {
        var p = paths[path];
        p.Last = p.At = null;
        p.Finger = null;
    }

    public bool Finish() => false;

    private bool Logged(bool changed)
    {
        if (changed)
            log.Commit();
        return changed;
    }

    /// <summary>The way between two prints, in brush radii. A smear needs them close together, or it shows each one.</summary>
    private float Step(Vector2 pixels)
    {
        var step = brush.Stamped ? 2f * Math.Clamp(brush.Stamp!.Spacing, 0.02f, 3f)
            : brush.Tip switch { BrushTip.Spray => 0.35f, BrushTip.Airbrush => 0.15f, _ => 0.25f };
        if (tool == BlendTool.Smudge)
            step = MathF.Min(step, brush.Varies ? 0.2f : 0.1f);
        return MathF.Max(step, 1f / MathF.Min(pixels.X, pixels.Y));
    }

    private bool Move(Spot to, Path path)
    {
        path.At = to;
        if (path.Last is not { } from)
        {
            path.Last = to;
            path.Heading = Vector2.Zero;
            return Logged(Print(to, path));
        }
        var way = to.Dab is { } d && from.Dab is { } a ? d.DirectionFrom(a) : to.St - from.St;
        var far = to.Dab is { } on && from.Dab is { } off ? Vector3.Distance(on.Point, off.Point) / on.Radius : (way / to.Radius).Length();
        var step = Step(to.Pixels);
        var n = Math.Min((int)(far / step), 2000);
        if (n == 0)
            return false;
        path.Heading = way;
        var changed = false;
        for (var i = 1; i <= n; i++)
        {
            var at = Between(from, to, i * step / far);
            changed |= Print(at, path);
            path.Last = at;
        }
        return Logged(changed);
    }

    private static Spot Between(Spot a, Spot b, float t) =>
        b with
        {
            St = Vector2.Lerp(a.St, b.St, t),
            Dab = a.Dab is { } from && b.Dab is { } to ? SurfaceDab.Lerp(from, to, t) : b.Dab,
        };

    private bool Print(Spot spot, Path path) =>
        tool == BlendTool.Blur ? Blur(spot, path) : Smudge(spot, path);

    /// <summary>
    /// Always from the paint as it was when the stroke began: going over the same spot doesn't add up, as with the brush, and
    /// nothing is lost to rounding. The strength is how wide the blur is; a sharp picture showing through would look like a ghost.
    /// </summary>
    private bool Blur(Spot spot, Path path)
    {
        var widest = MathF.Max(spot.Pixels.X, spot.Pixels.Y);
        var amount = spot.Thin * MathF.Min(1f, WidestBlur * strength * widest / FinestBlur);
        var sigma = Vector2.Max(new Vector2(WidestBlur * strength), new Vector2(FinestBlur) / spot.Pixels);
        var around = reach + 3f * MathF.Max(sigma.X, sigma.Y);
        under.Lay(around, Vector2.Max(sigma / 2f, Finest(spot)));
        Gather(spot, around, start);
        under.Soften(sigma);
        return Tip(spot, path.Heading, (x, y, local, f, flow) =>
        {
            ref var had = ref cover[x, y];
            if (holding)
                flow = brush.HeldFlow;
            var now = holding || brush.Tip == BrushTip.Airbrush ? had + f * flow * (1 - had) : MathF.Max(had, f);
            if (now <= had)
                return false;
            had = now;
            return under.At(local, out var soft) && Mix(x, y, start, soft, amount * now);
        });
    }

    private bool Smudge(Spot spot, Path path)
    {
        if (path.Finger is not { } finger)
        {
            path.Finger = finger = new PaintGrid();
            finger.Lay(reach, Finest(spot));
            under.Like(finger);
            Gather(spot, reach, canvas.Pixels);
            finger.Take(under, 0f);
            return false;
        }
        under.Like(finger);
        Gather(spot, reach, canvas.Pixels);
        finger.Take(under, Carried * strength);
        return Tip(spot, path.Heading, (x, y, local, f, flow) =>
            finger.At(local, out var paint) && Mix(x, y, canvas.Pixels, paint, f * flow * spot.Thin));
    }

    /// <summary>One cell a pixel. On the skin the pixels don't fall in line with the cells, so they are a little larger to leave no holes.</summary>
    private static Vector2 Finest(Spot spot) => new Vector2(spot.Dab == null ? 1f : 1.25f) / spot.Pixels;

    /// <summary>The brush's centre, on a corner between pixels: each pixel is then exactly a cell and moving the paint doesn't blur it.</summary>
    private Vector2 Centre(Spot spot) => new(MathF.Round(spot.St.X * canvas.Width), MathF.Round(spot.St.Y * canvas.Height));

    private void Gather(Spot spot, float around, byte[] from)
    {
        int w = canvas.Width, h = canvas.Height;
        if (spot.Dab is { } dab)
            skin!.Each(dab, around, uvToPicture, w, h, (x, y, local) =>
            {
                under.Add(local, Paint(from, (y * w + x) * 4));
                return false;
            });
        else
        {
            var c = Centre(spot);
            var far = spot.Pixels * around;
            int x0 = Math.Max(0, (int)(c.X - far.X)), x1 = Math.Min(w - 1, (int)(c.X + far.X));
            int y0 = Math.Max(0, (int)(c.Y - far.Y)), y1 = Math.Min(h - 1, (int)(c.Y + far.Y));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                    under.Add((new Vector2(x + 0.5f, y + 0.5f) - c) / spot.Pixels, Paint(from, (y * w + x) * 4));
        }
        under.Average();
    }

    private bool Tip(Spot spot, Vector2 heading, Func<int, int, Vector2, float, float, bool> apply)
    {
        int w = canvas.Width, h = canvas.Height;
        if (spot.Dab is { } dab)
            return SurfaceDabs.Dab(skin!, uvToPicture, w, h, dab, heading, brush, ref random, apply);
        var c = Centre(spot);
        return Dabs.Flat(w, h, spot.St, heading, spot.Radius, brush, ref random,
                         (x, y, f, flow) => apply(x, y, (new Vector2(x + 0.5f, y + 0.5f) - c) / spot.Pixels, f, flow));
    }

    /// <summary>With the colour multiplied by its opacity, so that what is transparent has no colour to mix in.</summary>
    private static Vector4 Paint(byte[] px, int o)
    {
        var a = px[o + 3] / 255f;
        return new Vector4(px[o] / 255f * a, px[o + 1] / 255f * a, px[o + 2] / 255f * a, a);
    }

    private bool Mix(int x, int y, byte[] from, Vector4 paint, float k)
    {
        var o = (y * canvas.Width + x) * 4;
        var v = Vector4.Lerp(Paint(from, o), paint, Math.Clamp(k, 0f, 1f));
        var px = canvas.Pixels;
        var alpha = Byte(v.W);
        var changed = px[o + 3] != alpha;
        px[o + 3] = alpha;
        if (alpha > 0)
        {
            byte r = Byte(v.X / v.W), g = Byte(v.Y / v.W), b = Byte(v.Z / v.W);
            changed |= px[o] != r || px[o + 1] != g || px[o + 2] != b;
            (px[o], px[o + 1], px[o + 2]) = (r, g, b);
        }
        if (changed)
            log.Touch(x, y);
        return changed;
    }

    private static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}

/// <summary>Paint on a flat grid centred on the brush, measured in brush radii. Cells no pixel falls in hold nothing and don't count.</summary>
internal sealed class PaintGrid
{
    private const int MaxSide = 512;

    private int width, height;
    private Vector2 cell;
    private Vector4[] paint = Array.Empty<Vector4>(), spare = Array.Empty<Vector4>();
    private float[] weight = Array.Empty<float>(), spareWeight = Array.Empty<float>();

    public void Lay(float reach, Vector2 size)
    {
        cell = Vector2.Max(size, new Vector2(2f * reach / MaxSide));
        Clear(2 * (int)MathF.Ceiling(reach / cell.X), 2 * (int)MathF.Ceiling(reach / cell.Y));
    }

    public void Like(PaintGrid other)
    {
        cell = other.cell;
        Clear(other.width, other.height);
    }

    private void Clear(int w, int h)
    {
        (width, height) = (w, h);
        if (paint.Length < w * h)
        {
            paint = new Vector4[w * h];
            weight = new float[w * h];
            return;
        }
        Array.Clear(paint, 0, w * h);
        Array.Clear(weight, 0, w * h);
    }

    public void Add(Vector2 local, Vector4 colour)
    {
        int x = (int)MathF.Floor(local.X / cell.X + width / 2), y = (int)MathF.Floor(local.Y / cell.Y + height / 2);
        if (x < 0 || y < 0 || x >= width || y >= height)
            return;
        paint[y * width + x] += colour;
        weight[y * width + x]++;
    }

    public void Average()
    {
        for (var i = 0; i < width * height; i++)
            if (weight[i] > 0)
            {
                paint[i] /= weight[i];
                weight[i] = 1f;
            }
    }

    /// <summary>Keeps this much of its own paint and takes the rest from the other grid.</summary>
    public void Take(PaintGrid other, float keep)
    {
        for (var i = 0; i < width * height; i++)
        {
            if (other.weight[i] <= 0)
                continue;
            paint[i] = weight[i] > 0 ? Vector4.Lerp(other.paint[i], paint[i], keep) : other.paint[i];
            weight[i] = 1f;
        }
    }

    /// <summary>A gaussian blur; <see cref="At"/> divides by the weight, so the edge of the skin doesn't fade.</summary>
    public void Soften(Vector2 sigma)
    {
        if (spare.Length < width * height)
        {
            spare = new Vector4[paint.Length];
            spareWeight = new float[paint.Length];
        }
        Pass(Kernel(sigma.X / cell.X), 1, width, width, height);
        Pass(Kernel(sigma.Y / cell.Y), width, height, 1, width);
    }

    private static float[] Kernel(float sigma)
    {
        var k = new float[(int)MathF.Ceiling(sigma * 3f) + 1];
        for (var i = 0; i < k.Length; i++)
            k[i] = MathF.Exp(-i * i / (2f * sigma * sigma));
        return k;
    }

    private void Pass(float[] kernel, int along, int length, int across, int lines)
    {
        var sum = kernel[0];
        for (var i = 1; i < kernel.Length; i++)
            sum += 2 * kernel[i];
        for (var line = 0; line < lines; line++)
            for (var i = 0; i < length; i++)
            {
                var at = line * across + i * along;
                var p = Vector4.Zero;
                var w = 0f;
                for (var j = Math.Max(0, i - kernel.Length + 1); j <= Math.Min(length - 1, i + kernel.Length - 1); j++)
                {
                    var o = line * across + j * along;
                    var k = kernel[Math.Abs(j - i)];
                    p += paint[o] * k;
                    w += weight[o] * k;
                }
                spare[at] = p / sum;
                spareWeight[at] = w / sum;
            }
        (paint, spare) = (spare, paint);
        (weight, spareWeight) = (spareWeight, weight);
    }

    public bool At(Vector2 local, out Vector4 colour)
    {
        float fx = local.X / cell.X + width / 2 - 0.5f, fy = local.Y / cell.Y + height / 2 - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        var sum = Vector4.Zero;
        var w = 0f;
        for (var y = Math.Max(0, y0); y <= Math.Min(height - 1, y0 + 1); y++)
            for (var x = Math.Max(0, x0); x <= Math.Min(width - 1, x0 + 1); x++)
            {
                var k = (1 - MathF.Abs(fx - x)) * (1 - MathF.Abs(fy - y));
                sum += paint[y * width + x] * k;
                w += weight[y * width + x] * k;
            }
        colour = w > 1e-4f ? sum / w : default;
        return w > 1e-4f;
    }
}
