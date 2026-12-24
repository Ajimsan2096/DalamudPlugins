using System;
using System.Numerics;

namespace DalamudPlugins.Shared.Theme;

/// <summary>How well one colour reads on another, by the WCAG formula, and the closest colour that reads well.</summary>
public static class Contrast
{
    public const float ForText = 5f;

    public static float Luminance(Vector4 c)
    {
        static float Linear(float v)
        {
            v = Math.Clamp(v, 0f, 1f);
            return v <= 0.03928f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        }
        return 0.2126f * Linear(c.X) + 0.7152f * Linear(c.Y) + 0.0722f * Linear(c.Z);
    }

    /// <summary>1 (the same) to 21 (black on white). Alpha is not looked at.</summary>
    public static float Ratio(Vector4 a, Vector4 b)
    {
        float x = Luminance(a), y = Luminance(b);
        return (MathF.Max(x, y) + 0.05f) / (MathF.Min(x, y) + 0.05f);
    }

    /// <summary>Black reads better on it than white.</summary>
    public static bool IsLight(Vector4 c) => Luminance(c) > 0.179f;

    /// <summary>
    /// The colour itself if it reads well on the background, else the closest one of its hue that does: darker on a
    /// light background, lighter on a dark one. Its alpha is kept.
    /// </summary>
    public static Vector4 Readable(Vector4 colour, Vector4 background, float ratio = ForText)
    {
        if (Ratio(colour, background) >= ratio)
            return colour;
        var end = IsLight(background) ? new Vector4(0, 0, 0, colour.W) : new Vector4(1, 1, 1, colour.W);
        float lo = 0, hi = 1;
        for (var i = 0; i < 12; i++)
        {
            var mid = (lo + hi) / 2;
            if (Ratio(Vector4.Lerp(colour, end, mid), background) >= ratio)
                hi = mid;
            else
                lo = mid;
        }
        return Vector4.Lerp(colour, end, hi);
    }

    public static Vector4 Mix(Vector4 from, Vector4 to, float by, float alpha = 1f) => Vector4.Lerp(from, to, by) with { W = alpha };
}
