using System;
using System.Collections.Generic;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>The ready-made cybersigilism designs (<see cref="Sigils"/>): all there, all different, the same every time.</summary>
internal static class SigilTests
{
    public static void Run()
    {
        Check(Sigils.Count == 200, "200 designs");
        var seen = new HashSet<string>();
        var empty = 0;
        var wrongSize = 0;
        var touchesEdge = 0;
        for (var i = 0; i < Sigils.Count; i++)
        {
            var img = Sigils.Draw(i, 96);
            if (img.Height != 96 || Math.Abs(img.Width - 96 * Sigils.Aspect(i)) > 1.5f)
                wrongSize++;
            long ink = 0;
            var edge = false;
            for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                var a = img.Pixels[(y * img.Width + x) * 4 + 3];
                ink += a;
                if (a > 128 && (x == 0 || y == 0 || x == img.Width - 1 || y == img.Height - 1))
                    edge = true;
            }
            if (ink < 255 * 40)
                empty++;
            if (edge)
                touchesEdge++;
            seen.Add(Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(img.Pixels)));
        }
        Check(empty == 0, $"every design has ink ({empty} nearly empty)");
        Check(wrongSize == 0, $"every design has its own proportions ({wrongSize} wrong)");
        Check(touchesEdge == 0, $"no design is cut by the picture's edge ({touchesEdge} touch it)");
        Check(seen.Count == Sigils.Count, $"every design is different ({seen.Count} of {Sigils.Count})");

        var a1 = Sigils.Draw(37, 128).Pixels;
        var a2 = Sigils.Draw(37, 128).Pixels;
        Check(a1.AsSpan().SequenceEqual(a2), "a design is the same every time");
        var big = Sigils.Draw(5, 512);
        var black = true;
        for (var p = 0; p < big.Pixels.Length; p += 4)
            if (big.Pixels[p + 3] > 0 && (big.Pixels[p] | big.Pixels[p + 1] | big.Pixels[p + 2]) != 0)
                black = false;
        Check(black, "the ink is black (a tint colours it)");
    }
}
