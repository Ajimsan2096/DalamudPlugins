using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class ColourTests
{
    public static void Run()
    {
        var same = true;
        for (var r = 0; r <= 255; r += 15)
            for (var g = 0; g <= 255; g += 15)
                for (var b = 0; b <= 255; b += 15)
                {
                    var c = new Vector3(r, g, b) / 255f;
                    same &= Vector3.Distance(ColourMath.ToRgb(ColourMath.ToHsv(c)), c) < 1e-4f;
                }
        Check(same, "every colour comes back the same from hue, saturation and brightness");
        Check(Vector3.Distance(ColourMath.ToRgb(new(1 / 3f, 1, 1)), Vector3.UnitY) < 1e-5f && ColourMath.ToRgb(new(1, 1, 1)) == Vector3.UnitX, "a third of a turn is green and a whole one is red again");

        var before = new Vector3(0.6f, 0.8f, 0.5f);
        Check(ColourMath.ToHsv(new(0.5f), before) == new Vector3(0.6f, 0, 0.5f), "a grey keeps the hue there was");
        Check(ColourMath.ToHsv(Vector3.Zero, before) == new Vector3(0.6f, 0.8f, 0), "black keeps the hue and the saturation");

        var now = new Vector4(0, 0, 0, 0.25f);
        Check(ColourMath.ToHex(new(1, 0.5f, 0, 0.5f), false) == "#FF8000" && ColourMath.ToHex(new(1, 0.5f, 0, 0.5f), true) == "#FF800080", "the code of a colour, with and without opacity");
        Check(ColourMath.TryHex(" #ff0000 ", now, false, out var red) && red == new Vector4(1, 0, 0, 0.25f), "a code without opacity leaves it as it is");
        Check(ColourMath.TryHex("00FF0000", now, false, out var clear) && clear == new Vector4(0, 1, 0, 0), "a code with opacity sets it");
        Check(!ColourMath.TryHex("F0F", now, false, out _) && ColourMath.TryHex("F0F", now, true, out var pink) && pink == new Vector4(1, 0, 1, 0.25f), "a short code counts only when it is finished");
        Check(!ColourMath.TryHex("", now, true, out _) && !ColourMath.TryHex("12345", now, true, out _) && !ColourMath.TryHex("GG0000", now, true, out var kept) && kept == now, "what is not a code changes nothing");

        var img = new RgbaImage { Width = 2, Height = 2, Pixels = new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 128, 9, 9, 9, 0 } };
        Check(Eyedropper.At(img, new(0.49f, 0.49f)) == Vector3.UnitX && Eyedropper.At(img, new(0.5f, 0.1f)) == Vector3.UnitY && Eyedropper.At(img, new(0.1f, 0.99f)) == Vector3.UnitZ,
              "the eyedropper takes one pixel, without mixing it with the next");
        Check(Eyedropper.At(img, new(0.9f, 0.9f)) == null && Eyedropper.At(img, new(1f, 0)) == null && Eyedropper.At(img, new(-0.1f, 0)) == null, "there is no colour where it is clear or out of the picture");
        Check(Eyedropper.Square(50, 50, 11, 100, 100) == (45, 45) && Eyedropper.Square(0, 99, 11, 100, 100) == (0, 89), "the pixels of the loupe stay on the screen at its edges");
    }
}
