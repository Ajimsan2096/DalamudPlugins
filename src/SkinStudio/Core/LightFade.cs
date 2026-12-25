using System;
using System.Linq;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// How light fades at its edges. A bright one already looks white at a tenth of its strength, so with a plain fade the soft
/// edge of a stroke is all white and ends in steps. The brighter it is, the sooner this lets it fall, so it looks as soft as
/// it was painted. Light up to 1 is left as it is.
/// </summary>
public static class LightFade
{
    /// <summary>How many times over plain white a light is: 0 up to 1, 19 for the brightest.</summary>
    public static float Dazzle(Vector3 light) => MathF.Max(0f, MathF.Max(light.X, MathF.Max(light.Y, light.Z)) - 1f);

    /// <summary>How much light there is where a part (0–1) of the paint is.</summary>
    public static float Fade(float part, float dazzle) => part / (1f + dazzle * (1f - part));

    /// <summary>The opposite: how much of the paint a light looks like.</summary>
    public static float Seen(float light, float dazzle) => light * (1f + dazzle) / (1f + dazzle * light);

    /// <summary><see cref="Seen"/> for each value of a byte.</summary>
    public static float[] Table(float dazzle) => Enumerable.Range(0, 256).Select(v => Seen(v / 255f, dazzle)).ToArray();
}
