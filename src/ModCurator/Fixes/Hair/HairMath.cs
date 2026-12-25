using DalamudPlugins.Shared.Textures;
using System;
using System.IO;

namespace ModCurator.Fixes;

/// <summary>
/// Endwalker → Dawntrail hair texture conversion, as in the guide (part A3/A4). Since 7.0 the alpha of the hair mask is
/// the colour mask (white = takes the hair colour). In 6.x it only held the highlights, so old hair looks dark,
/// ignores the hair colour or looks like plastic.
/// Mask (_s): A = R + (255 − R)·0.35 · R = R × shine · G = inverted G, lightened · B = A × 0.7.
/// Normal (_n): B = the old mask alpha (the highlights); R, G and A unchanged.
/// </summary>
public static class HairMath
{
    /// <summary>(specular factor, roughness lightening) of each shine level: Soft, Matte, Natural.</summary>
    public static readonly (float Specular, float Rough)[] Shine = { (0.28f, 0.55f), (0.15f, 0.75f), (0.40f, 0.40f) };

    /// <summary>A mask pixel counts as "lit" (takes the hair colour) from this alpha on.</summary>
    public const int LitAlpha = 80;

    /// <summary>Masks with at least this share of lit pixels are already Dawntrail masks.</summary>
    public const double DawntrailShare = 0.60;

    /// <summary>Share of pixels whose alpha is lit. Endwalker masks are mostly dark there (only highlights); Dawntrail ones mostly white.</summary>
    public static double LitShare(RgbaImage img)
    {
        var lit = 0L;
        var n = img.Width * img.Height;
        for (var i = 0; i < n; i++)
            if (img.Pixels[i * 4 + 3] >= LitAlpha)
                lit++;
        return n == 0 ? 1 : (double)lit / n;
    }

    /// <summary>Converts a mask and its normal map in place. The normal may have another size: it is sampled to fit.</summary>
    public static void Convert(RgbaImage mask, RgbaImage? normal, int shineLevel)
    {
        var (spec, rough) = Shine[Math.Clamp(shineLevel, 0, Shine.Length - 1)];
        var oldAlpha = new byte[mask.Width * mask.Height];
        var m = mask.Pixels;
        for (var i = 0; i < oldAlpha.Length; i++)
        {
            int r = m[i * 4], g = m[i * 4 + 1];
            oldAlpha[i] = m[i * 4 + 3];
            var a = r + (255 - r) * 0.35f;
            var inv = 255 - g;
            m[i * 4] = ToByte(r * spec);
            m[i * 4 + 1] = ToByte(inv + (255 - inv) * rough);
            m[i * 4 + 2] = ToByte(a * 0.7f);
            m[i * 4 + 3] = ToByte(a);
        }
        if (normal == null)
            return;
        var p = normal.Pixels;
        for (var y = 0; y < normal.Height; y++)
        {
            var my = (int)((long)y * mask.Height / normal.Height);
            for (var x = 0; x < normal.Width; x++)
            {
                var mx = (int)((long)x * mask.Width / normal.Width);
                p[(y * normal.Width + x) * 4 + 2] = oldAlpha[my * mask.Width + mx];
            }
        }
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);

    // ------------------------------------------------------------------ files

    /// <summary>Reads an uncompressed 32-bit .dds (as Penumbra writes for "RGBA .dds") into RGBA bytes.</summary>
    public static RgbaImage ReadDds(byte[] b)
    {
        if (b.Length < 128 || BitConverter.ToUInt32(b, 0) != 0x20534444) // "DDS "
            throw new InvalidDataException("not a .dds file");
        var height = BitConverter.ToInt32(b, 12);
        var width = BitConverter.ToInt32(b, 16);
        if (width is < 1 or > 16384 || height is < 1 or > 16384)
            throw new InvalidDataException($"impossible size {width}×{height}");
        var fourCc = BitConverter.ToUInt32(b, 84);
        var offset = 128;
        bool bgra;
        if (fourCc == 0x30315844) // "DX10"
        {
            if (b.Length < 148)
                throw new InvalidDataException("truncated .dds");
            var dxgi = BitConverter.ToUInt32(b, 128);
            offset = 148;
            bgra = dxgi switch
            {
                87 or 91 => true,   // B8G8R8A8
                28 or 29 => false,  // R8G8B8A8
                _ => throw new InvalidDataException($"unexpected DXGI format {dxgi}"),
            };
        }
        else
        {
            if (BitConverter.ToUInt32(b, 88) != 32)
                throw new InvalidDataException("not a 32-bit .dds");
            bgra = BitConverter.ToUInt32(b, 92) == 0x00FF0000; // red mask
        }
        if (b.Length - offset < (long)width * height * 4)
            throw new InvalidDataException("truncated .dds");
        var size = width * height * 4;
        var px = new byte[size];
        Buffer.BlockCopy(b, offset, px, 0, size);
        if (bgra)
            for (var i = 0; i < size; i += 4)
                (px[i], px[i + 2]) = (px[i + 2], px[i]);
        return new RgbaImage { Width = width, Height = height, Pixels = px };
    }

    /// <summary>Format code and mip count from a game .tex header.</summary>
    /// <summary>
    /// Mean difference (0–255) between two images of the same size, over every channel; <see cref="double.MaxValue"/>
    /// when the sizes differ. Used to compare Mod Curator's texture reader with Penumbra's.
    /// </summary>
    public static double MeanDifference(RgbaImage a, RgbaImage b)
    {
        if (a.Width != b.Width || a.Height != b.Height || a.Pixels.Length != b.Pixels.Length || a.Pixels.Length == 0)
            return double.MaxValue;
        long sum = 0;
        for (var i = 0; i < a.Pixels.Length; i++)
            sum += Math.Abs(a.Pixels[i] - b.Pixels[i]);
        return (double)sum / a.Pixels.Length;
    }

    public static (uint Format, int Mips, int Width, int Height) TexInfo(string file)
    {
        using var s = File.OpenRead(file);
        var h = new byte[16];
        if (s.Read(h, 0, 16) < 16)
            throw new InvalidDataException("truncated .tex");
        return (BitConverter.ToUInt32(h, 4), h[14] & 0x7F, BitConverter.ToUInt16(h, 8), BitConverter.ToUInt16(h, 10));
    }

    /// <summary>Penumbra texture type to write a converted texture with, keeping the original compression when it can hold alpha.</summary>
    /// <remarks>Values of Penumbra.Api.Enums.TextureType: 3 RgbaTex, 5 Bc3Tex, 7 Bc7Tex.</remarks>
    public static int OutputType(uint format) => format switch
    {
        0x6432 => 7,                                  // BC7
        0x3431 => 5,                                  // BC3 / DXT5
        0x3420 or 0x3430 or 0x6120 or 0x6230 => 7,    // BC1/2/4/5: need a format with full alpha → BC7
        _ => 3,                                       // uncompressed
    };
}
