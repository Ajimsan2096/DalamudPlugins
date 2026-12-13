using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Tangent-space normal helpers: decoding, strength, frames and Reoriented Normal Mapping.</summary>
public static class NormalMath
{
    /// <summary>A normal from the red and green of a texel (blue is rebuilt, so 2-channel maps work too).</summary>
    public static Vector3 Decode(byte r, byte g, bool flipGreen)
    {
        float x = r / 255f * 2 - 1, y = g / 255f * 2 - 1;
        if (flipGreen)
            y = -y;
        return new Vector3(x, y, MathF.Sqrt(MathF.Max(0f, 1 - x * x - y * y)));
    }

    public static (byte R, byte G) Encode(Vector3 n, bool flipGreen)
    {
        n = Vector3.Normalize(n);
        var y = flipGreen ? -n.Y : n.Y;
        return (ToByte(n.X * 0.5f + 0.5f), ToByte(y * 0.5f + 0.5f));
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    /// <summary>
    /// A picture's normal (red and green in 0–1) in the game's convention, scaled by <paramref name="strength"/>
    /// (0 = flat, 1 = as drawn, 2 = twice as steep).
    /// </summary>
    public static Vector3 FromPicture(float r, float g, bool openGl, float strength)
    {
        float x = r * 2 - 1, y = g * 2 - 1;
        if (openGl)
            y = -y;
        x *= strength;
        y *= strength;
        var len2 = x * x + y * y;
        if (len2 > 0.999f)
        {
            var k = MathF.Sqrt(0.999f / len2);
            x *= k;
            y *= k;
            len2 = 0.999f;
        }
        return new Vector3(x, y, MathF.Sqrt(1 - len2));
    }

    /// <summary>Tangent and bitangent made perpendicular to the normal (keeping the bitangent's side).</summary>
    public static (Vector3 T, Vector3 B, Vector3 N) Orthonormal(Vector3 t, Vector3 b, Vector3 n)
    {
        n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.Normalize(Vector3.Cross(t, b));
        var to = t - n * Vector3.Dot(n, t);
        to = to.LengthSquared() > 1e-12f ? Vector3.Normalize(to) : Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var bo = b - n * Vector3.Dot(n, b) - to * Vector3.Dot(to, b);
        if (bo.LengthSquared() > 1e-12f)
            bo = Vector3.Normalize(bo);
        else
            bo = Vector3.Normalize(Vector3.Cross(n, to));
        return (to, bo, n);
    }

    /// <summary>
    /// Reoriented Normal Mapping (Barré-Brisebois and Hill): the detail normal follows the base's surface, so the
    /// skin's own relief stays and the new one sits on top of it.
    /// </summary>
    public static Vector3 Rnm(Vector3 baseN, Vector3 detail)
    {
        var t = baseN + new Vector3(0, 0, 1);
        var u = detail * new Vector3(-1, -1, 1);
        var r = t * Vector3.Dot(t, u) / t.Z - u;
        return r.LengthSquared() > 1e-12f ? Vector3.Normalize(r) : baseN;
    }
}
