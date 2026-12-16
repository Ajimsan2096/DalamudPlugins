using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.RegularExpressions;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>
/// Wet skin: the mask values it paints and the ready-made patterns it offers. The patterns are those of
/// "Drenched - TBSE 7.0" by Silentbunny (used with permission and credit), built by scripts/make_wet_assets.py.
/// </summary>
public static class WetSkin
{
    /// <summary>
    /// What wet skin looks like in the skin's mask texture (Dawntrail skin shader): red (shine) full, green
    /// (roughness) none, blue 246. These are the colour Drenched paints its patterns with, so a pattern painted at full
    /// coverage gives exactly that mod's textures.
    /// </summary>
    public static readonly Vector3 Target = new(1f, 0f, 246f / 255f);

    /// <summary>Who made the patterns, for the window, the saved mod's description and the credits.</summary>
    public const string Credit = "Drenched - TBSE 7.0 by Silentbunny (ko-fi.com/silentbunny)";

    /// <summary>Where the pattern files are downloaded from (they are too big to ship inside the plugin).</summary>
    public const string BaseUrl = "https://raw.githubusercontent.com/Ajimsan2096/DalamudPlugins/main/assets/SkinStudio/wet/";

    /// <summary>What a pattern paints.</summary>
    public enum PatternKind
    {
        /// <summary>A coverage pattern for the mask texture (white = wet).</summary>
        Shine,
        /// <summary>A normal map of drips for the skin's relief.</summary>
        Drops,
    }

    /// <summary>
    /// One ready-made pattern. <see cref="BodyFile"/> is painted flat on the texture of a TBSE body (exactly like the
    /// mod); <see cref="TileFile"/> is a seamless piece of it repeated over any body in 3D. Either may be missing.
    /// </summary>
    public sealed record Pattern(string Id, PatternKind Kind, string BodyFile, string? TileFile, string En, string Es, float Opacity = 1f);

    /// <summary>The patterns, in the order the window lists them. Names V1–V6 are those of the mod's options.</summary>
    public static readonly IReadOnlyList<Pattern> Patterns = new Pattern[]
    {
        new("v1", PatternKind.Shine, "mask_v1.png", "tile_mask_v1.png", "V1 · streaks", "V1 · regueros"),
        new("v2", PatternKind.Shine, "mask_v2.png", "tile_mask_v2.png", "V2 · streaks with dry patches", "V2 · regueros con zonas secas"),
        new("v3", PatternKind.Shine, "mask_v3.png", "tile_mask_v3.png", "V3 · heavy streaks", "V3 · regueros intensos"),
        new("v4", PatternKind.Shine, "mask_v4.png", "tile_mask_v4.png", "V4 · soaked", "V4 · empapado"),
        new("v5", PatternKind.Shine, "mask_v5.png", "tile_mask_v5.png", "V5 · streaks and drops", "V5 · regueros y gotas"),
        new("v6", PatternKind.Shine, "mask_v6.png", "tile_mask_v6.png", "V6 · dew drops", "V6 · gotas de rocío"),
        new("drips", PatternKind.Shine, "mask_drips.png", null, "Drips only", "Solo chorretones"),
        new("uniform", PatternKind.Shine, "uniform.png", "uniform.png", "Even all over", "Uniforme por todo", 0.4f),
        new("drops1", PatternKind.Drops, "normal_v1.png", "tile_normal_v1.png", "More drips", "Más gotas"),
        new("drops2", PatternKind.Drops, "normal_v2.png", "tile_normal_v2.png", "Fewer drips", "Menos gotas"),
    };

    /// <summary>
    /// SHA-256 of each file in assets/SkinStudio/wet (a test checks them against the repository's files): a download
    /// that does not match is thrown away, never used.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Hashes = new Dictionary<string, string>
    {
        ["mask_drips.png"] = "d776468656e1af56d00119dcc3e8499f20774e76e8330b0fdd3f8c9bd48e4644",
        ["mask_v1.png"] = "a0fa629c65ebb0da8213058117afd3689a9d62fd252cc7c86b643b9e388a6256",
        ["mask_v2.png"] = "01fe4048fc8cccc187f407a484f0322fbeecf4eef92030bf6c7aeef0da5cc160",
        ["mask_v3.png"] = "1b37b2afbab4e16303306147409e9b839761dfd1c740d24563fa5b8d7cdc48f0",
        ["mask_v4.png"] = "65ad67546b0d31ade8584c86d050b48977ff043f14310d73997e99a53fdbff7d",
        ["mask_v5.png"] = "882bd0eab3d04736418e3e2f89c526a179134ed4d7e552a5c39a18eb3562070f",
        ["mask_v6.png"] = "30ae310a95972a62a914fed7e1cdaba7f81a21165531756c1fb459d77221e55c",
        ["normal_v1.png"] = "49dd7a1b1a8e513d74b31869ea543eedd9af76527cbdce12a9c9406096be3c87",
        ["normal_v2.png"] = "3b4d42b8eb57332f6dbb17dafd5eca897333f585e6691d1aab7204f8dab6993f",
        ["tile_mask_v1.png"] = "89a99ee680d74d162c68bd027301122261368d462f9d8cf6f274361021aa34ba",
        ["tile_mask_v2.png"] = "21c5e471d98bd7d25c9e0a2b2863dd3b8962c53bea14da338fff83d05bf243b7",
        ["tile_mask_v3.png"] = "9d10dc6158fa7fbc6916f2956d7f44cc9060a5d90e8bc252f0dcc474993967ec",
        ["tile_mask_v4.png"] = "5c3709124e8af46195675933a65b973904a97a8bfb7017a2ae0e029b04a6d202",
        ["tile_mask_v5.png"] = "10907f8f5e4cd0ae7e4a0cd48d1d07fe7c525122298d3258f311e64ae14d14a5",
        ["tile_mask_v6.png"] = "21ac6f234f7edf044288e1b6004fd5ba997b3d9cf32dfdcd982d731de778baa6",
        ["tile_normal_v1.png"] = "1d1d232f00e77f40224aecff050dc96787fa7bd5af5d1cb3a0d40d8dbf0471ac",
        ["tile_normal_v2.png"] = "147e832b3b9228527a63cc7d03cce77fbfb6d4548a8b3993e8ae53ef1699f09a",
        ["uniform.png"] = "6a4899644918591828a172da2e9ee60c156fea685b22997a3827081b3d14d3ef",
    };

    public static Pattern? Find(string id)
    {
        foreach (var p in Patterns)
            if (p.Id == id)
                return p;
        return null;
    }

    // TBSE names its body textures …_b_d / _b_n / _b_s (material B) for the races Drenched was made for.
    private static readonly Regex TbseTexture = new(@"^chara/human/c(0101|0301|1301|1701)/obj/body/b0[01]01/texture/c\d{4}b\d{4}_b_[dns]\.tex$",
                                                    RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// True when a skin texture is TBSE's (the male body the patterns were painted for), so they can be painted flat
    /// on it exactly. Any other body (female bodies, other UV layouts) gets them repeated in 3D.
    /// </summary>
    public static bool IsTbse(string? texturePath) => texturePath != null && TbseTexture.IsMatch(texturePath.Replace('\\', '/'));
}

/// <summary>
/// A picture repeated over the body in 3D, projected from three sides (left/right, front/back, above/below) and
/// blended by how the skin faces each, so it has no seams between parts or UV islands and fits any body. The picture's
/// "down" is always down the body (−Y) on the sides, so drips run downwards; seen from above or below it runs towards
/// the front (+Z). Each side is shifted differently so the three do not line up.
/// </summary>
public readonly struct Triplanar
{
    /// <summary>How sharply the three sides hand over (higher = narrower blends, less washed-out pattern).</summary>
    private const float Sharpness = 6f;
    private static readonly Vector2[] Offsets = { new(0.137f, 0.371f), new(0.713f, 0.293f), new(0.431f, 0.829f) };

    private readonly Vector2 invSize;

    /// <param name="width">Width of one repeat on the body (metres).</param>
    /// <param name="aspect">The picture's height over its width.</param>
    public Triplanar(float width, float aspect)
    {
        width = MathF.Max(1e-3f, width);
        invSize = new Vector2(1f / width, 1f / (width * MathF.Max(1e-3f, aspect)));
    }

    public Triplanar(Layer layer, RgbaImage picture) : this(layer.TileSize, picture.Height / (float)Math.Max(1, picture.Width)) { }

    /// <summary>The share of each side (x, y, z axes) for a surface normal; they add up to 1.</summary>
    public static Vector3 Weights(Vector3 normal)
    {
        var n = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitZ;
        var w = new Vector3(MathF.Pow(MathF.Abs(n.X), Sharpness), MathF.Pow(MathF.Abs(n.Y), Sharpness), MathF.Pow(MathF.Abs(n.Z), Sharpness));
        var sum = w.X + w.Y + w.Z;
        return sum > 1e-12f ? w / sum : new Vector3(0, 0, 1);
    }

    /// <summary>
    /// The picture's axes on one side (0 = x, 1 = y, 2 = z) for a surface facing <paramref name="normal"/>: right and
    /// down across the picture and out of it (towards the side it is seen from), in the picture's convention (right ×
    /// down = into the picture), so it is never seen mirrored.
    /// </summary>
    public static (Vector3 Right, Vector3 Down, Vector3 Out) Axes(int side, Vector3 normal)
    {
        var sign = (side switch { 0 => normal.X, 1 => normal.Y, _ => normal.Z }) >= 0 ? 1f : -1f;
        var outward = side switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ } * sign;
        var down = side == 1 ? Vector3.UnitZ : -Vector3.UnitY;
        return (Vector3.Cross(outward, down), down, outward);
    }

    /// <summary>Picture coordinates of a point seen from one side (not wrapped: read them with <see cref="Sampler.BilinearWrap"/>).</summary>
    public Vector2 Coord(int side, Vector3 position, Vector3 normal)
    {
        var (right, down, _) = Axes(side, normal);
        return new Vector2(Vector3.Dot(position, right) * invSize.X, Vector3.Dot(position, down) * invSize.Y) + Offsets[side];
    }

    /// <summary>
    /// The picture at a point of the skin: the three sides blended so the pattern keeps its contrast where they meet
    /// (a plain average would wash it out there). Colours are blended premultiplied by alpha, around the picture's own
    /// average (<see cref="Mean"/>). RGBA in 0–1, not premultiplied.
    /// </summary>
    public Vector4 Sample(RgbaImage picture, Vector3 position, Vector3 normal)
    {
        var w = Weights(normal);
        var mean = Mean(picture);
        var sum = Vector4.Zero;
        var sq = 0f;
        for (var side = 0; side < 3; side++)
        {
            var k = side switch { 0 => w.X, 1 => w.Y, _ => w.Z };
            if (k < 1e-4f)
                continue;
            var px = Sampler.BilinearWrap(picture, Coord(side, position, normal));
            sum += (new Vector4(px.X * px.W, px.Y * px.W, px.Z * px.W, px.W) - mean) * k;
            sq += k * k;
        }
        var v = mean + sum / MathF.Sqrt(MathF.Max(sq, 1e-12f));
        var a = Math.Clamp(v.W, 0f, 1f);
        if (a <= 1e-6f)
            return Vector4.Zero;
        return new Vector4(Math.Clamp(v.X / a, 0f, 1f), Math.Clamp(v.Y / a, 0f, 1f), Math.Clamp(v.Z / a, 0f, 1f), a);
    }

    /// <summary>
    /// A relief picture at a point of the skin, in the skin's tangent space (t along +u, b along +v, n out). Each side's
    /// slope is laid along the skin (not along the side it is seen from, which would tilt a flat picture where the
    /// body curves) and the three are blended by how much each covers. <paramref name="amount"/> gets the coverage
    /// times <paramref name="factor"/> (opacity, eraser…); the relief is scaled by <paramref name="strength"/> and by
    /// that amount, as a placed relief layer is.
    /// </summary>
    public Vector3 SampleRelief(RgbaImage picture, Vector3 position, Vector3 t, Vector3 b, Vector3 n, bool openGl, float strength, float factor, out float amount)
    {
        var w = Weights(n);
        var slope = Vector2.Zero;
        float cover = 0f, sq = 0f, wsum = 0f;
        for (var side = 0; side < 3; side++)
        {
            var k = side switch { 0 => w.X, 1 => w.Y, _ => w.Z };
            if (k < 1e-4f)
                continue;
            var px = Sampler.BilinearWrap(picture, Coord(side, position, n));
            var (right, down, _) = Axes(side, n);
            float x = px.X * 2 - 1, y = px.Y * 2 - 1;
            if (openGl)
                y = -y;
            var along = right * x + down * y;
            slope += new Vector2(Vector3.Dot(along, t), Vector3.Dot(along, b)) * (k * px.W);
            cover += k * px.W;
            wsum += k;
            sq += k * k;
        }
        // The drops keep their strength where the sides meet (like Sample), as much as they cover there.
        var keep = wsum / MathF.Sqrt(MathF.Max(sq, 1e-12f));
        amount = Math.Clamp(cover * keep, 0f, 1f) * factor;
        if (cover <= 1e-6f)
            return Vector3.UnitZ;
        var s = slope / cover * strength * MathF.Min(1f, amount);
        var len2 = s.LengthSquared();
        if (len2 > 0.999f)
        {
            s *= MathF.Sqrt(0.999f / len2);
            len2 = 0.999f;
        }
        return new Vector3(s.X, s.Y, MathF.Sqrt(1 - len2));
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RgbaImage, object> means = new();

    /// <summary>The average of a picture, premultiplied by alpha (RGBA 0–1), worked out once per picture.</summary>
    public static Vector4 Mean(RgbaImage img) => (Vector4)means.GetValue(img, i =>
    {
        var p = i.Pixels;
        double r = 0, g = 0, b = 0, a = 0;
        for (var o = 0; o + 3 < p.Length; o += 4)
        {
            double k = p[o + 3] / 255.0;
            r += p[o] * k;
            g += p[o + 1] * k;
            b += p[o + 2] * k;
            a += p[o + 3];
        }
        var n = Math.Max(1, p.Length / 4) * 255.0;
        return new Vector4((float)(r / n), (float)(g / n), (float)(b / n), (float)(a / n));
    });
}
