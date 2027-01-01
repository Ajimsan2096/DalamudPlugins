using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>Reading the colour of one pixel, as it is: nothing is mixed with the ones around it.</summary>
public static class Eyedropper
{
    /// <summary>The colour of the pixel at a place of the picture (0 to 1), or null out of it and where it is clear.</summary>
    public static Vector3? At(RgbaImage img, Vector2 uv) =>
        uv.X >= 0 && uv.Y >= 0 && uv.X < 1 && uv.Y < 1 ? Pixel(img, (int)(uv.X * img.Width), (int)(uv.Y * img.Height)) : null;

    public static Vector3? Pixel(RgbaImage img, int x, int y)
    {
        if (x < 0 || y < 0 || x >= img.Width || y >= img.Height)
            return null;
        var o = (y * img.Width + x) * 4;
        return img.Pixels[o + 3] == 0 ? null : new Vector3(img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2]) / 255f;
    }

    /// <summary>Where a square of <paramref name="side"/> pixels round one starts, so that all of it is on the screen.</summary>
    public static (int Left, int Top) Square(int x, int y, int side, int width, int height) =>
        (Math.Clamp(x - side / 2, 0, Math.Max(0, width - side)), Math.Clamp(y - side / 2, 0, Math.Max(0, height - side)));
}
