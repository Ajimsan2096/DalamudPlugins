using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>Where the eyes and the lips are on the texture of a face, and face paint moved onto that texture.</summary>
public sealed class FaceMap
{
    public const int Side = 384;
    /// <summary>How far eye make-up goes, for the distance between the eyes: little below them, where the blush starts.</summary>
    private const float AboveEye = 0.36f, BelowEye = 0.18f;

    private readonly float[] eyes = new float[Side * Side], lips = new float[Side * Side];

    public bool[] Cover { get; private init; } = Array.Empty<bool>();
    public bool HasEyes { get; private set; }
    public bool HasLips { get; private set; }

    public float Eyes(float u, float v) => HasEyes ? Sample(eyes, u, v) : 0;
    public float Lips(float u, float v) => HasLips ? Sample(lips, u, v) : 0;

    public static FaceMap Build(SkinGroup face, IReadOnlyList<LookPart> look)
    {
        var surfaces = face.Surfaces.ToList();
        var map = new FaceMap { Cover = UvRaster.Cover(surfaces, Side, Side) };
        var centres = new[] { EyeSide.Left, EyeSide.Right }
            .Select(side => look.Where(l => l.Source == LookSource.Face && l.Side == side && l.Material.Kind == "iris").SelectMany(l => l.Surfaces)
                                .SelectMany(s => s.Indices.Select(i => s.Positions[i])).ToList())
            .Where(p => p.Count > 0).Select(p => p.Aggregate(Vector3.Zero, (a, b) => a + b) / p.Count).ToList();
        var apart = centres.Count == 2 ? Vector3.Distance(centres[0], centres[1]) : 0;

        Vector3 lipLow = new(float.MaxValue), lipHigh = new(float.MinValue);
        if (face.Normal?.Image is { } normal && CharacterLook.LipCoverage(normal, surfaces) is > 0.0005f and <= CharacterLook.MaxLipCoverage)
        {
            UvRaster.Each(surfaces, Side, Side, (pixel, s, i0, i1, i2, w) =>
            {
                if (Alpha(normal, pixel) < 128)
                    return;
                var p = At(s, i0, i1, i2, w);
                lipLow = Vector3.Min(lipLow, p);
                lipHigh = Vector3.Max(lipHigh, p);
            });
            map.HasLips = lipLow.X < lipHigh.X && lipLow.Y < lipHigh.Y;
        }
        map.HasEyes = apart > 1e-4f;
        if (!map.HasEyes && !map.HasLips)
            return map;

        Vector3 lipMid = (lipLow + lipHigh) / 2, lipHalf = (lipHigh - lipLow) / 2;
        var known = new bool[Side * Side];
        UvRaster.Each(surfaces, Side, Side, (pixel, s, i0, i1, i2, w) =>
        {
            var p = At(s, i0, i1, i2, w);
            var lip = map.HasLips ? Fall(Oval(p - lipMid, lipHalf.X * 1.25f, lipHalf.Y * 1.5f)) : 0;
            var eye = 0f;
            if (map.HasEyes)
                foreach (var c in centres)
                    eye = MathF.Max(eye, p.Z < c.Z - apart ? 0 : Fall(Oval(p - c, apart * 0.45f, apart * (p.Y < c.Y ? BelowEye : AboveEye)), 0.3f));
            map.lips[pixel] = MathF.Max(map.lips[pixel], lip);
            map.eyes[pixel] = MathF.Max(map.eyes[pixel], eye * (1 - lip));
            known[pixel] = true;
        });
        Spread(map.eyes, known, 4);
        Spread(map.lips, known, 4);
        return map;
    }

    /// <summary>
    /// A face paint as a picture for the face's own texture. The game draws it with the face's second texture
    /// coordinates; on a face whose sides share the texture, what each side has is put together.
    /// </summary>
    public static RgbaImage? FromFacePaint(SkinGroup face, RgbaImage paint, CharacterColors? colors, int w, int h)
    {
        var surfaces = face.Surfaces.Where(s => s.Uvs2 != null && s.Uvs2.Length == s.Positions.Length).ToList();
        if (surfaces.Count == 0)
            return null;
        paint = FacePaintSkin.Canvas(paint);
        float scale = colors?.FacePaintScaleU ?? 1f, offset = colors?.FacePaintOffsetU ?? 0f;
        var px = new byte[w * h * 4];
        var known = new bool[w * h];
        UvRaster.Each(surfaces, w, h, (pixel, s, i0, i1, i2, k) =>
        {
            known[pixel] = true;
            var uv = s.Uvs2![i0] * k.X + s.Uvs2[i1] * k.Y + s.Uvs2[i2] * k.Z;
            uv.X = uv.X * scale + offset;
            if (uv.X < 0 || uv.X > 1 || uv.Y < 0 || uv.Y > 1)
                return;
            var c = Sampler.Bilinear(paint, uv);
            var o = pixel * 4;
            var a = (byte)Math.Clamp((int)MathF.Round(c.W * 255), 0, 255);
            if (a <= px[o + 3])
                return;
            px[o] = (byte)Math.Clamp((int)MathF.Round(c.X * 255), 0, 255);
            px[o + 1] = (byte)Math.Clamp((int)MathF.Round(c.Y * 255), 0, 255);
            px[o + 2] = (byte)Math.Clamp((int)MathF.Round(c.Z * 255), 0, 255);
            px[o + 3] = a;
        });
        for (var step = 0; step < 3; step++)
        {
            var before = (bool[])known.Clone();
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var at = y * w + x;
                    if (before[at])
                        continue;
                    var from = x > 0 && before[at - 1] ? at - 1 : x + 1 < w && before[at + 1] ? at + 1
                             : y > 0 && before[at - w] ? at - w : y + 1 < h && before[at + w] ? at + w : -1;
                    if (from < 0)
                        continue;
                    px.AsSpan(from * 4, 4).CopyTo(px.AsSpan(at * 4));
                    known[at] = true;
                }
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static Vector3 At(BakeSurface s, int i0, int i1, int i2, Vector3 w) => s.Positions[i0] * w.X + s.Positions[i1] * w.Y + s.Positions[i2] * w.Z;

    private static byte Alpha(RgbaImage img, int pixel)
    {
        int x = pixel % Side * img.Width / Side, y = pixel / Side * img.Height / Side;
        return img.Pixels[(y * img.Width + x) * 4 + 3];
    }

    private static float Oval(Vector3 d, float rx, float ry) => MathF.Sqrt(d.X * d.X / (rx * rx) + d.Y * d.Y / (ry * ry));

    private static float Fall(float distance, float soft = 0.2f)
    {
        var t = Math.Clamp((1 + soft - distance) / (2 * soft), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private static void Spread(float[] map, bool[] known, int steps)
    {
        known = (bool[])known.Clone();
        for (var step = 0; step < steps; step++)
        {
            var before = (bool[])known.Clone();
            for (var y = 1; y < Side - 1; y++)
                for (var x = 1; x < Side - 1; x++)
                {
                    var at = y * Side + x;
                    if (before[at])
                        continue;
                    foreach (var from in new[] { at - 1, at + 1, at - Side, at + Side })
                        if (before[from])
                        {
                            map[at] = known[at] ? MathF.Max(map[at], map[from]) : map[from];
                            known[at] = true;
                        }
                }
        }
    }

    private static float Sample(float[] map, float u, float v)
    {
        float x = Math.Clamp(u * Side - 0.5f, 0, Side - 1), y = Math.Clamp(v * Side - 0.5f, 0, Side - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(Side - 1, x0 + 1), y1 = Math.Min(Side - 1, y0 + 1);
        float tx = x - x0, ty = y - y0;
        return (map[y0 * Side + x0] * (1 - tx) + map[y0 * Side + x1] * tx) * (1 - ty) + (map[y1 * Side + x0] * (1 - tx) + map[y1 * Side + x1] * tx) * ty;
    }
}
