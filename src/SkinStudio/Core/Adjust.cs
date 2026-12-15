using DalamudPlugins.Shared.Textures;
using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// A layer's adjustments, worked out once per bake: colour (hue, saturation, brightness, contrast), fades (soft edges,
/// a gradient), a colour made transparent and aged ink. They change what is painted, never the picture file.
/// </summary>
public readonly struct Adjust
{
    private readonly bool colour, blur, key, edge, gradient;
    private readonly Matrix4x4 hue;
    private readonly float saturation, brightness, contrast, age, blurRadius;
    private readonly float edgeFade, fadeAmount, keyTolerance;
    private readonly Vector2 fadeDir;
    private readonly Vector3 keyColor;

    public Adjust(Layer l)
    {
        age = Math.Clamp(l.Age, 0f, 1f);
        saturation = Math.Clamp(l.Saturation, -1f, 1f) - 0.6f * age;
        brightness = Math.Clamp(l.Brightness, -1f, 1f);
        contrast = Math.Clamp(l.Contrast, -1f, 1f) - 0.35f * age;
        hue = HueMatrix(l.Hue);
        colour = l.Kind == LayerKind.Color && (MathF.Abs(l.Hue) > 0.01f || saturation != 0 || brightness != 0 || contrast != 0 || age > 0);
        blurRadius = 0.012f * age;
        blur = blurRadius > 1e-4f;
        edgeFade = Math.Clamp(l.EdgeFade, 0f, 0.5f);
        edge = edgeFade > 1e-4f;
        fadeAmount = Math.Clamp(l.FadeAmount, 0f, 1f);
        gradient = fadeAmount > 1e-4f;
        var a = l.FadeAngle * MathF.PI / 180f;
        // 0° fades towards the bottom (t grows downwards); positive turns clockwise on the picture.
        var d = new Vector2(-MathF.Sin(a), MathF.Cos(a));
        fadeDir = d / MathF.Max(1e-6f, MathF.Abs(d.X) + MathF.Abs(d.Y));
        key = l.RemoveColor;
        keyColor = l.KeyColor;
        keyTolerance = Math.Clamp(l.KeyTolerance, 0f, 1f);
    }

    /// <summary>True when nothing is adjusted (the plain picture).</summary>
    public bool None => !colour && !blur && !key && !edge && !gradient;

    /// <summary>The picture at <paramref name="st"/>, softened by aged ink.</summary>
    public Vector4 Sample(RgbaImage img, Vector2 st)
    {
        if (!blur)
            return Sampler.Bilinear(img, st);
        // A small ring of taps around the point, weighted by alpha so transparent pixels don't darken the edges.
        var sum = Vector4.Zero;
        var weight = 0f;
        for (var i = -1; i < 8; i++)
        {
            var off = i < 0 ? Vector2.Zero : new Vector2(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4)) * blurRadius;
            var px = Sampler.Bilinear(img, st + off);
            var w = i < 0 ? 2f : 1f;
            sum += new Vector4(px.X * px.W, px.Y * px.W, px.Z * px.W, px.W) * w;
            weight += w;
        }
        if (sum.W <= 1e-6f)
            return Vector4.Zero;
        return new Vector4(sum.X / sum.W, sum.Y / sum.W, sum.Z / sum.W, sum.W / weight);
    }

    /// <summary>How much of the picture shows at <paramref name="st"/> (0–1) after the fades and the removed colour.</summary>
    public float Alpha(Vector2 st, Vector4 px)
    {
        var a = 1f;
        if (edge)
        {
            var fx = Math.Clamp(MathF.Min(st.X, 1 - st.X) / edgeFade, 0f, 1f);
            var fy = Math.Clamp(MathF.Min(st.Y, 1 - st.Y) / edgeFade, 0f, 1f);
            a *= Smooth(fx) * Smooth(fy);
        }
        if (gradient)
        {
            var t = Math.Clamp(Vector2.Dot(st - new Vector2(0.5f), fadeDir) + 0.5f, 0f, 1f);
            a *= 1f - fadeAmount * Smooth(t);
        }
        if (key)
        {
            var d = Vector3.Distance(new Vector3(px.X, px.Y, px.Z), keyColor) / MathF.Sqrt(3f);
            // Gone within the tolerance, then back over a soft margin so edges don't fringe.
            var soft = MathF.Max(0.04f, keyTolerance * 0.5f);
            a *= Smooth(Math.Clamp((d - keyTolerance) / soft, 0f, 1f));
        }
        return a;
    }

    /// <summary>The colour after hue, saturation, brightness, contrast and age.</summary>
    public Vector3 Colour(Vector3 c)
    {
        if (!colour)
            return c;
        c = Vector3.Transform(c, hue);
        var lum = Vector3.Dot(c, new Vector3(0.2126f, 0.7152f, 0.0722f));
        c = new Vector3(lum) + (c - new Vector3(lum)) * (1f + saturation);
        c += new Vector3(brightness * 0.4f);
        c = (c - new Vector3(0.5f)) * (1f + contrast) + new Vector3(0.5f);
        if (age > 0)
        {
            // Old black ink drifts to a soft blue-green.
            var dark = 1f - Math.Clamp(lum * 2f, 0f, 1f);
            c = Vector3.Lerp(c, c * new Vector3(0.85f, 1.0f, 1.12f) + new Vector3(0.04f, 0.07f, 0.09f), age * dark);
        }
        return Vector3.Clamp(c, Vector3.Zero, Vector3.One);
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>Turns colours around the grey axis by <paramref name="degrees"/>, keeping their brightness.</summary>
    private static Matrix4x4 HueMatrix(float degrees)
    {
        var a = degrees * MathF.PI / 180f;
        float c = MathF.Cos(a), s = MathF.Sin(a);
        const float lr = 0.213f, lg = 0.715f, lb = 0.072f;
        // Row vectors (System.Numerics multiplies row × matrix).
        return new Matrix4x4(
            lr + c * (1 - lr) + s * -lr, lr + c * -lr + s * 0.143f, lr + c * -lr + s * -(1 - lr), 0,
            lg + c * -lg + s * -lg, lg + c * (1 - lg) + s * 0.140f, lg + c * -lg + s * lg, 0,
            lb + c * -lb + s * (1 - lb), lb + c * -lb + s * -0.283f, lb + c * (1 - lb) + s * lb, 0,
            0, 0, 0, 1);
    }
}
