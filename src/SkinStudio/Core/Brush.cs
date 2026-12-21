using DalamudPlugins.Shared.Textures;
using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>The shape of the brush's tip, like the brush presets of painting programs.</summary>
public enum BrushTip
{
    /// <summary>Round, with the softness setting on its edge (the default).</summary>
    Round,
    /// <summary>Round and fully soft, building up while it passes over the same spot (low flow): shading, blush, dirt.</summary>
    Airbrush,
    /// <summary>A hard, aliased edge of one pixel: line work and small details.</summary>
    Pencil,
    /// <summary>Speckles scattered inside the circle: freckles, pores, stubble, grime.</summary>
    Spray,
    /// <summary>A grainy, broken edge and fill, like chalk or a dry brush on rough skin.</summary>
    Chalk,
    /// <summary>A picture stamped along the stroke (<see cref="BrushSettings.Stamp"/>; round without one).</summary>
    Image,
}

/// <summary>The settings of one brush stroke, shared by the paint brush and the eraser.</summary>
/// <param name="Taper">0–0.5: the share of a painted stroke at each end that narrows to a point (cuts, scars,
/// hair strokes), applied when the stroke ends (<see cref="PaintStroke.Finish"/>).</param>
public readonly record struct BrushSettings(BrushTip Tip, float Hardness, float Strength, float Flow = 0.15f, int Seed = 1, BrushStamp? Stamp = null,
                                            float Taper = 0f)
{
    /// <summary>A picture tip is in use (the image tip with a loaded picture).</summary>
    public bool Stamped => Tip == BrushTip.Image && Stamp is { Loaded: true };

    /// <summary>How much of the tip covers a point at <paramref name="d"/> (0 centre … 1 edge) of a dab; 0–1.</summary>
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

    /// <summary>
    /// A chalk tip's cover at a pixel: only the rough tops of the skin catch it, about three quarters of them in the
    /// middle of a dab and fewer towards its edge.
    /// </summary>
    public static float Chalk(float f, int x, int y) => Math.Clamp((f * 0.75f - Grain(x, y)) * 6f + 0.5f, 0f, 1f);

    /// <summary>The grain of the chalk tip at a pixel (fixed on the picture, so strokes over it look alike): 0–1.</summary>
    public static float Grain(int x, int y)
    {
        var h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ 0x9E3779B9u;
        h ^= h >> 13;
        h *= 0x5bd1e995;
        h ^= h >> 15;
        return (h & 0xFFFF) / 65535f;
    }
}

/// <summary>Dabs along a path, a fraction of the radius apart (shared by the mask and paint strokes).</summary>
internal static class Dabs
{
    /// <summary>Lines one stroke can draw at once: the brush and its mirror image.</summary>
    public const int Paths = 2;

    /// <summary>
    /// Calls <paramref name="dab"/> for each dab from <paramref name="from"/> (excluded) to <paramref name="to"/>, with
    /// the stroke's direction there (picture coordinates).
    /// </summary>
    public static bool Along(Vector2? from, Vector2 to, Vector2 radius, BrushSettings brush, Func<Vector2, Vector2, bool> dab)
    {
        if (from is not { } a)
            return dab(to, Vector2.Zero);
        var tip = brush.Tip;
        // A picture tip: its own spacing, a share of its size (the diameter). Spray and pencil need closer dabs; the
        // others a quarter of the radius.
        var step = brush.Stamped
            ? MathF.Min(radius.X, radius.Y) * 2f * Math.Clamp(brush.Stamp!.Spacing, 0.02f, 3f)
            : MathF.Min(radius.X, radius.Y) * (tip == BrushTip.Spray ? 0.35f : tip == BrushTip.Airbrush ? 0.15f : 0.25f);
        var dist = Vector2.Distance(a, to);
        if (brush.Stamped && dist < step)
            return false; // a picture tip waits until the stroke has gone its spacing (the caller keeps the start)
        var n = Math.Clamp((int)MathF.Ceiling(dist / MathF.Max(step, 1e-6f)), 1, 2000);
        if (brush.Stamped)
            n = Math.Clamp((int)MathF.Floor(dist / MathF.Max(step, 1e-6f)), 1, 2000);
        var direction = to - a;
        var changed = false;
        for (var i = 1; i <= n; i++)
            changed |= dab(brush.Stamped ? a + direction * (i * step / MathF.Max(dist, 1e-9f)) : Vector2.Lerp(a, to, i / (float)n), direction);
        return changed;
    }

    /// <summary>
    /// Where the next stretch of a stroke starts: the point reached, except with a picture tip, which keeps its last
    /// stamp's place until the stroke has gone its spacing (so slow strokes are not crowded with stamps).
    /// </summary>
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

    /// <summary>The speckles of one spray dab: centres (inside the unit circle) and their radius as a fraction of the dab's.</summary>
    public static Vector2[] Speckles(ref uint state, out float size)
    {
        size = 0.09f;
        var pts = new Vector2[14];
        for (var i = 0; i < pts.Length; i++)
        {
            // Uniform over the disc (more towards the middle would look like a soft brush).
            var r = MathF.Sqrt(Next(ref state));
            var t = Next(ref state) * MathF.PI * 2;
            pts[i] = new Vector2(MathF.Cos(t), MathF.Sin(t)) * r * (1 - size);
        }
        return pts;
    }

    public static float Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0xFFFFFF) / (float)0x1000000;
    }
}

/// <summary>
/// One stroke of the paint brush (or its eraser) on a picture painted in Body Studio (<see cref="Layer.Painted"/>).
/// Within a stroke each pixel is worked out from how it was before the stroke and how much the stroke covered it, so
/// going over the same spot doesn't build up, except with the airbrush, which builds up by its flow.
/// </summary>
public sealed class PaintStroke
{
    private readonly RgbaImage canvas;
    private readonly byte[] start;
    private readonly float[] cover;
    private readonly BrushSettings brush;
    private readonly Vector4 color;
    private readonly bool erase, opaque;
    private readonly Vector2?[] last = new Vector2?[Dabs.Paths];
    private readonly SurfaceDab?[] lastDab = new SurfaceDab?[Dabs.Paths];
    private uint random;
    /// <summary>The skin a stroke in 3D paints through (<see cref="OnSurface"/>), and its texture → picture map.</summary>
    private SurfaceFootprint? skin;
    private Matrix3x2 uvToPicture = Matrix3x2.Identity;

    /// <summary>The thinnest dab, in pixels of the canvas.</summary>
    public const float MinRadius = 0.75f;

    /// <summary>How strongly the current dabs paint: below 1 for a brush thinner than <see cref="MinRadius"/>.</summary>
    private float thin = 1f;

    /// <summary>
    /// The share of a line <paramref name="min"/> pixels in radius that a brush of <paramref name="radius"/> (picture
    /// coordinates) covers: 1 for a brush at least that wide, down to 0.05 so the thinnest brush still leaves a trace.
    /// </summary>
    internal static float Thinness(Vector2 radius, int width, int height, float min) =>
        Math.Clamp(MathF.Min(radius.X * width, radius.Y * height) / min, 0.05f, 1f);

    /// <param name="canvas">The picture painted, changed in place.</param>
    /// <param name="color">Paint colour (0–1, its alpha scales the strength); ignored when erasing.</param>
    /// <param name="erase">True: takes paint away (transparent, or back to <see cref="PaintCanvas.FlatHeight"/> on an opaque relief canvas).</param>
    /// <param name="opaque">An opaque canvas (relief heights): colours are mixed and the alpha stays.</param>
    public PaintStroke(RgbaImage canvas, BrushSettings brush, Vector4 color, bool erase, bool opaque = false)
    {
        this.canvas = canvas;
        start = (byte[])canvas.Pixels.Clone();
        cover = new float[canvas.Width * canvas.Height];
        this.brush = brush;
        this.color = color;
        this.erase = erase;
        this.opaque = opaque;
        random = (uint)(brush.Seed * 2654435761u) | 1u;
    }

    /// <summary>
    /// The points of the stroke so far, on the picture (St) or on the body (Dab); neither: the line lifted. To paint
    /// it again with its ends tapered.
    /// </summary>
    private readonly System.Collections.Generic.List<(int Path, Vector2? St, Vector2 Radius, SurfaceDab? Dab)> points = new();

    /// <summary>Paints from the last point to <paramref name="st"/> (0–1 on the picture) with a dab of <paramref name="radius"/>.</summary>
    /// <param name="path">Which line of the stroke: 0 the brush, 1 its mirror image (see <see cref="MaskStroke.To"/>).</param>
    public bool To(Vector2 st, Vector2 radius, int path = 0)
    {
        if (brush.Taper > 0)
            points.Add((path, st, radius, null));
        return Paint(st, radius, path);
    }

    /// <summary>
    /// Paints from the last dab to <paramref name="dab"/> on the body (the 3D view): every piece of the texture the
    /// dab covers on the body is painted, so the stroke crosses the texture's seams (<see cref="SurfaceFootprint"/>).
    /// <paramref name="uvToPicture"/> takes a texture position to the picture (0–1).
    /// </summary>
    public bool OnSurface(SurfaceFootprint skin, Matrix3x2 uvToPicture, SurfaceDab dab, int path = 0)
    {
        this.skin = skin;
        this.uvToPicture = uvToPicture;
        if (brush.Taper > 0)
            points.Add((path, null, Vector2.Zero, dab));
        return PaintSurface(dab, path);
    }

    private bool PaintSurface(SurfaceDab dab, int path)
    {
        int w = canvas.Width, h = canvas.Height;
        dab = SurfaceDabs.AtLeast(skin!, uvToPicture, w, h, dab, MinRadius, out thin);
        var changed = SurfaceDabs.Along(lastDab[path], dab, brush, (d, direction) =>
            SurfaceDabs.Dab(skin!, uvToPicture, w, h, d, direction, brush, ref random,
                            (x, y, f, flow) => Cover(y * w + x, f, flow, Strength)));
        lastDab[path] = SurfaceDabs.Advance(lastDab[path], dab, brush);
        return changed;
    }

    private float Strength => Math.Clamp(brush.Strength * (erase ? 1f : color.W), 0f, 1f) * thin;

    /// <summary>
    /// Ends the stroke. With <see cref="BrushSettings.Taper"/> it is painted again from the picture before it, each
    /// line narrowing to a point at both ends (fainter where it is thinner than a pixel). True when that changed it.
    /// </summary>
    public bool Finish()
    {
        // A picture tip keeps its own shape (its ends are in the picture), so it is never tapered.
        var taper = brush.Stamped ? 0f : Math.Clamp(brush.Taper, 0f, 0.5f);
        if (taper <= 0 || points.Count == 0)
            return false;
        var size = new Vector2(canvas.Width, canvas.Height);
        // Lengths and widths in pixels of the canvas on the picture, in body units on the body (one stroke is one or
        // the other).
        float Distance((int Path, Vector2? St, Vector2 Radius, SurfaceDab? Dab) a, (int Path, Vector2? St, Vector2 Radius, SurfaceDab? Dab) b) =>
            a.Dab is { } da && b.Dab is { } db ? Vector3.Distance(da.Point, db.Point)
            : a.St is { } sa && b.St is { } sb ? Vector2.Distance(sa * size, sb * size) : 0f;
        float Width((int Path, Vector2? St, Vector2 Radius, SurfaceDab? Dab) a) =>
            a.Dab is { } d ? d.Radius : MathF.Max(a.Radius.X * size.X, a.Radius.Y * size.Y);
        // Each line's length, lifted parts left out, and its widest dab.
        var total = new float[Dabs.Paths];
        var widest = new float[Dabs.Paths];
        var prevPoint = new (int Path, Vector2? St, Vector2 Radius, SurfaceDab? Dab)?[Dabs.Paths];
        foreach (var pt in points)
        {
            var lifted = pt.St == null && pt.Dab == null;
            if (!lifted && prevPoint[pt.Path] is { } pp)
                total[pt.Path] += Distance(pt, pp);
            if (!lifted)
                widest[pt.Path] = MathF.Max(widest[pt.Path], Width(pt));
            prevPoint[pt.Path] = lifted ? null : pt;
        }
        // A click, or a line shorter than the brush is wide, is a dot: painted whole, as it was.
        var tapered = false;
        for (var p = 0; p < Dabs.Paths; p++)
            if (total[p] > widest[p] * 2)
                tapered = true;
        if (!tapered)
            return false;
        Buffer.BlockCopy(start, 0, canvas.Pixels, 0, start.Length);
        Array.Clear(cover);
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
            if (pt.St == null && pt.Dab == null)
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
            // Small steps, so the width changes smoothly between the points the mouse gave.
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
        return true;
    }

    private bool Paint(Vector2 st, Vector2 radius, int path)
    {
        // At least the reach of the nearest pixel centre (√½ of a pixel), so the thinnest line never skips pixels; a
        // thinner brush paints that line fainter, by how much of it the brush would cover (a hairline).
        thin = Thinness(radius, canvas.Width, canvas.Height, MinRadius);
        radius = Vector2.Max(radius, new Vector2(MinRadius / canvas.Width, MinRadius / canvas.Height));
        var changed = Dabs.Along(last[path], st, radius, brush, (c, d) => Dab(c, d, radius));
        last[path] = Dabs.Advance(last[path], st, radius, brush);
        return changed;
    }

    /// <summary>The line <paramref name="path"/> stops here: the next point starts afresh.</summary>
    public void Lift(int path)
    {
        last[path] = null;
        lastDab[path] = null;
        if (brush.Taper > 0)
            points.Add((path, null, Vector2.Zero, null));
    }

    private bool Dab(Vector2 c, Vector2 direction, Vector2 r)
    {
        if (brush.Stamped)
        {
            int w = canvas.Width, h = canvas.Height;
            var strength = Math.Clamp(brush.Strength * (erase ? 1f : color.W), 0f, 1f) * thin;
            return brush.Stamp!.Step(w, h, c * new Vector2(w, h), direction * new Vector2(w, h), (r.X * w + r.Y * h) / 2, ref random,
                                     (x, y, f) => Cover(y * w + x, f, 1f, strength));
        }
        if (brush.Tip == BrushTip.Spray)
        {
            var changed = false;
            foreach (var p in Dabs.Speckles(ref random, out var size))
                changed |= Disc(c + p * r, r * size, 1f);
            return changed;
        }
        return Disc(c, r, brush.Tip == BrushTip.Airbrush ? brush.Flow : 1f);
    }

    private bool Disc(Vector2 c, Vector2 r, float flow)
    {
        int w = canvas.Width, h = canvas.Height;
        var x0 = Math.Max(0, (int)MathF.Floor((c.X - r.X) * w));
        var x1 = Math.Min(w - 1, (int)MathF.Ceiling((c.X + r.X) * w));
        var y0 = Math.Max(0, (int)MathF.Floor((c.Y - r.Y) * h));
        var y1 = Math.Min(h - 1, (int)MathF.Ceiling((c.Y + r.Y) * h));
        var changed = false;
        var strength = Math.Clamp(brush.Strength * (erase ? 1f : color.W), 0f, 1f) * thin;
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
                changed |= Cover(y * w + x, f, flow, strength);
            }
        }
        return changed;
    }

    /// <summary>A pixel covered by <paramref name="f"/> of a dab: painted by the most the stroke covered it (built up by flow with the airbrush).</summary>
    private bool Cover(int i, float f, float flow, float strength)
    {
        var cov = brush.Tip == BrushTip.Airbrush ? cover[i] + f * flow * (1 - cover[i]) : MathF.Max(cover[i], f);
        if (cov <= cover[i])
            return false;
        cover[i] = cov;
        return Mix(i * 4, strength * cov, canvas.Pixels);
    }

    /// <summary>The pixel at <paramref name="o"/> from its colour before the stroke, painted by <paramref name="k"/> (0–1).</summary>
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
            // Paint over what is there ("over" with the brush's coverage as its alpha).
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

/// <summary>Blank pictures to paint on in Body Studio (<see cref="Layer.Painted"/>).</summary>
public static class PaintCanvas
{
    /// <summary>Largest side of a painted picture (a 4096² canvas is 64 MB; each stroke keeps a copy for undo, see
    /// <see cref="SkinStudio.Services.UndoStack.MaxPaintedBytes"/>).</summary>
    public const int MaxSide = 4096;

    /// <summary>The grey of a relief canvas where nothing is raised or sunk.</summary>
    public const byte FlatHeight = 128;

    /// <summary>
    /// A blank canvas for a layer of <paramref name="kind"/> on a texture of this size: transparent for colour and
    /// shine; for relief a height map of flat grey, opaque, so painting lighter raises and darker sinks.
    /// </summary>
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

    /// <summary>A copy to paint a new stroke on (the picture before it stays with the undo step).</summary>
    public static RgbaImage Copy(RgbaImage img) => new() { Width = img.Width, Height = img.Height, Pixels = (byte[])img.Pixels.Clone() };
}
