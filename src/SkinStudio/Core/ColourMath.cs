using System;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>A colour as it is chosen: hue, saturation and brightness (each from 0 to 1), or its hexadecimal code.</summary>
public static class ColourMath
{
    /// <summary>Greys have no hue and black has no saturation either: they keep the ones of <paramref name="before"/>, so the wheel doesn't jump.</summary>
    public static Vector3 ToHsv(Vector3 rgb, Vector3 before = default)
    {
        float max = MathF.Max(rgb.X, MathF.Max(rgb.Y, rgb.Z)), min = MathF.Min(rgb.X, MathF.Min(rgb.Y, rgb.Z));
        var range = max - min;
        if (max <= 0)
            return before with { Z = 0 };
        if (range <= 0)
            return new Vector3(before.X, 0, max);
        var hue = max == rgb.X ? (rgb.Y - rgb.Z) / range : max == rgb.Y ? 2 + (rgb.Z - rgb.X) / range : 4 + (rgb.X - rgb.Y) / range;
        return new Vector3((hue < 0 ? hue + 6 : hue) / 6, range / max, max);
    }

    public static Vector3 ToRgb(Vector3 hsv)
    {
        var turn = (hsv.X - MathF.Floor(hsv.X)) * 6;
        float Part(float shift)
        {
            var at = (turn + shift) % 6;
            return hsv.Z * (1 - hsv.Y * (1 - Math.Clamp(MathF.Abs(at - 3) - 1, 0, 1)));
        }
        return new Vector3(Part(0), Part(4), Part(2));
    }

    public static string ToHex(Vector4 colour, bool alpha)
    {
        static int Byte(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        var text = $"#{Byte(colour.X):X2}{Byte(colour.Y):X2}{Byte(colour.Z):X2}";
        return alpha ? text + Byte(colour.W).ToString("X2", CultureInfo.InvariantCulture) : text;
    }

    /// <summary>Reads RRGGBB or RRGGBBAA, with or without #, and RGB when <paramref name="brief"/>. What the code doesn't say of the opacity stays as in <paramref name="now"/>.</summary>
    public static bool TryHex(string text, Vector4 now, bool brief, out Vector4 colour)
    {
        colour = now;
        text = text.Trim().TrimStart('#');
        if (brief && text.Length == 3)
            text = string.Concat(text.Select(c => new string(c, 2)));
        if (text.Length is not (6 or 8) || !text.All(char.IsAsciiHexDigit))
            return false;
        float At(int i) => int.Parse(text.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) / 255f;
        colour = new Vector4(At(0), At(1), At(2), text.Length == 8 ? At(3) : now.W);
        return true;
    }
}
