using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public enum MakeupPart
{
    None,
    Bare,
    Eyes,
    Lips,
    Rest,
    Shine,
    Relief,
    Face,
}

/// <summary>
/// Takes the make-up out of a whole face texture by comparing it with the same face without it: what is left is a
/// see-through picture that gives the made-up face back when it is painted over the bare one.
/// </summary>
public static class MakeupExtract
{
    public const float DefaultThreshold = 3f, MaxThreshold = 40f;
    private const int Blur = 2;

    /// <summary>
    /// Whether a loose picture is make-up alone, with a clear background. Many whole faces are cut out along the skin
    /// too: those show bare skin in most of what they paint, make-up does not.
    /// </summary>
    public static bool IsOverlay(RgbaImage img, RgbaImage? bare = null, bool[]? face = null, int faceWidth = 0)
    {
        int clear = 0, solid = 0, skin = 0, n = 0;
        if (bare != null)
            bare = MatchTone(bare, img, face, faceWidth);
        foreach (var (x, y) in Spots(face, faceWidth))
        {
            n++;
            var p = At(img, x, y);
            if (p.W < 16)
                clear++;
            if (p.W < 200)
                continue;
            solid++;
            if (bare == null)
                continue;
            var d = Vector4.Abs(p - At(bare, x, y));
            if (d.X < 14 && d.Y < 14 && d.Z < 14)
                skin++;
        }
        if (clear < n * 0.05f || clear == n)
            return false;
        return bare != null ? skin < solid * 0.4f || solid < n * 0.05f : solid < n * 0.4f;
    }

    /// <summary>The middle difference between two pictures on the face (0–255), where both show something: 0 when most of it is the same.</summary>
    public static float Difference(RgbaImage a, RgbaImage b, bool[]? face = null, int faceWidth = 0)
    {
        var histogram = new int[256];
        var n = 0;
        foreach (var (x, y) in Spots(face, faceWidth))
        {
            Vector4 p = At(a, x, y), q = At(b, x, y);
            if (p.W < 128 || q.W < 128)
                continue;
            var d = Vector4.Abs(p - q);
            histogram[(int)MathF.Min(255, MathF.Max(d.X, MathF.Max(d.Y, d.Z)))]++;
            n++;
        }
        return Median(histogram, n);
    }

    /// <summary>The share of the face (0–1) that is clearly different in the two pictures.</summary>
    public static float Changed(RgbaImage a, RgbaImage b, bool[]? face = null, int faceWidth = 0, int channels = 3)
    {
        int n = 0, changed = 0;
        foreach (var (x, y) in Spots(face, faceWidth))
        {
            var d = Vector4.Abs(At(a, x, y) - At(b, x, y));
            n++;
            if (d.X > 8 || d.Y > 8 || channels > 2 && d.Z > 8)
                changed++;
        }
        return n == 0 ? 0 : changed / (float)n;
    }

    /// <summary>The bare face in the skin tone of the made-up one, so that a different skin is not taken for make-up.</summary>
    public static RgbaImage MatchTone(RgbaImage bare, RgbaImage made, bool[]? face = null, int faceWidth = 0)
    {
        var ratios = new[] { new List<float>(), new List<float>(), new List<float>() };
        foreach (var (x, y) in Spots(face, faceWidth))
        {
            Vector4 b = At(bare, x, y), m = At(made, x, y);
            if (m.W < 128)
                continue;
            for (var c = 0; c < 3; c++)
                if (b[c] > 16)
                    ratios[c].Add(m[c] / b[c]);
        }
        var gain = new float[3];
        for (var c = 0; c < 3; c++)
        {
            ratios[c].Sort();
            gain[c] = ratios[c].Count == 0 ? 1f : Math.Clamp(ratios[c][ratios[c].Count / 2], 0.4f, 2.5f);
        }
        if (gain.All(g => MathF.Abs(g - 1) < 0.012f))
            return bare;
        var px = (byte[])bare.Pixels.Clone();
        for (var i = 0; i < px.Length; i += 4)
            for (var c = 0; c < 3; c++)
                px[i + c] = ToByte(px[i + c] * gain[c]);
        return new RgbaImage { Width = bare.Width, Height = bare.Height, Pixels = px };
    }

    /// <summary>
    /// The make-up alone. Each pixel gets the lowest opacity that can turn the bare face into the made-up one, so the
    /// skin under it shows through as much as possible. Differences below the threshold are left out.
    /// </summary>
    public static RgbaImage Colour(RgbaImage made, RgbaImage bare, float threshold)
    {
        int w = made.Width, h = made.Height;
        bare = Fit(bare, w, h);
        byte[] m = made.Pixels, b = bare.Pixels, px = new byte[w * h * 4];
        var amount = Amount(m, b, w, h, 3);
        Parallel.For(0, h, Work.Calm(), y =>
        {
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4;
                var keep = Keep(amount[y * w + x], threshold);
                if (keep <= 0)
                    continue;
                var alpha = 0f;
                for (var c = 0; c < 3; c++)
                {
                    float to = m[o + c], from = b[o + c];
                    alpha = MathF.Max(alpha, to > from ? (to - from) / (255 - from) : to < from ? (from - to) / from : 0);
                }
                var a = MathF.Ceiling(alpha * 255 - 1e-3f) / 255f;
                if (a <= 0)
                    continue;
                for (var c = 0; c < 3; c++)
                    px[o + c] = ToByte(b[o + c] + (m[o + c] - b[o + c]) / a);
                px[o + 3] = ToByte(a * keep * 255);
            }
        });
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    /// <summary>One channel of a mask texture where it changed: a grey picture for a shine layer. Null when nothing did.</summary>
    public static RgbaImage? Channel(RgbaImage made, RgbaImage bare, MaskChannel channel, float threshold, bool[]? face = null, int faceWidth = 0)
    {
        int w = made.Width, h = made.Height, k = (int)channel;
        bare = Fit(bare, w, h);
        byte[] m = made.Pixels, b = bare.Pixels, px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = px[i + 1] = px[i + 2] = m[i + k];
            px[i + 3] = ToByte(255 * Keep(Math.Abs(m[i + k] - b[i + k]), threshold));
        }
        var result = new RgbaImage { Width = w, Height = h, Pixels = px };
        return Covers(result, face, faceWidth) ? result : null;
    }

    /// <summary>The relief a normal map adds to another one. Null when they are the same.</summary>
    public static RgbaImage? Relief(RgbaImage made, RgbaImage bare, float threshold, bool[]? face = null, int faceWidth = 0)
    {
        int w = made.Width, h = made.Height;
        bare = Fit(bare, w, h);
        byte[] m = made.Pixels, b = bare.Pixels, px = new byte[w * h * 4];
        Parallel.For(0, h, Work.Calm(), y =>
        {
            for (int o = y * w * 4, end = o + w * 4; o < end; o += 4)
            {
                var (from, to) = (NormalMath.Decode(b[o], b[o + 1], false), NormalMath.Decode(m[o], m[o + 1], false));
                var (r, g) = NormalMath.Encode(NormalMath.Rnm(new Vector3(-from.X, -from.Y, from.Z), to), false);
                px[o] = r;
                px[o + 1] = g;
                px[o + 2] = 255;
                px[o + 3] = ToByte(255 * Keep(Math.Max(Math.Abs(m[o] - b[o]), Math.Abs(m[o + 1] - b[o + 1])), threshold));
            }
        });
        var result = new RgbaImage { Width = w, Height = h, Pixels = px };
        return Covers(result, face, faceWidth) ? result : null;
    }

    /// <summary>
    /// Splits a picture by weights (each between 0 and 1, adding up to 1). Painted one over another in this order, the
    /// pieces give exactly the whole picture back, also where they fade into each other.
    /// </summary>
    public static List<RgbaImage> Split(RgbaImage img, IReadOnlyList<Func<float, float, float>> weights)
    {
        int w = img.Width, h = img.Height;
        var parts = weights.Select(_ => (byte[])img.Pixels.Clone()).ToList();
        Parallel.For(0, h, Work.Calm(), y =>
        {
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4 + 3;
                var a = img.Pixels[o] / 255f;
                if (a <= 0)
                    continue;
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h, before = 0, sum = 0;
                for (var i = 0; i < parts.Count; i++)
                {
                    sum = i == parts.Count - 1 ? 1f : MathF.Min(1f, sum + Math.Clamp(weights[i](u, v), 0f, 1f));
                    var upTo = a * sum;
                    var own = before >= 0.9999f ? 0f : (upTo - before) / (1 - before);
                    var stored = ToByte(own * 255);
                    parts[i][o] = stored;
                    before += (1 - before) * (stored / 255f);
                }
            }
        });
        return parts.Select(p => new RgbaImage { Width = w, Height = h, Pixels = p }).ToList();
    }

    /// <summary>The make-up over a face, to look at.</summary>
    public static RgbaImage Over(RgbaImage makeup, RgbaImage under)
    {
        int w = makeup.Width, h = makeup.Height;
        under = Fit(under, w, h);
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4)
        {
            var a = makeup.Pixels[i + 3] / 255f;
            for (var c = 0; c < 3; c++)
                px[i + c] = ToByte(under.Pixels[i + c] + (makeup.Pixels[i + c] - under.Pixels[i + c]) * a);
            px[i + 3] = 255;
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    public static bool Covers(RgbaImage img, bool[]? face = null, int faceWidth = 0)
    {
        int n = 0, on = 0;
        foreach (var (x, y) in Spots(face, faceWidth))
        {
            n++;
            if (At(img, x, y).W > 16)
                on++;
        }
        return on > n * 0.0005f;
    }

    public static RgbaImage Fit(RgbaImage img, int w, int h)
    {
        while (img.Width >= w * 2 && img.Height >= h * 2)
        {
            var (px, nw, nh) = Formats.TexWriter.Downsample(img.Pixels, img.Width, img.Height);
            img = new RgbaImage { Width = nw, Height = nh, Pixels = px };
        }
        return img.Width == w && img.Height == h ? img : WorkSize.Resize(img, w, h);
    }

    /// <summary>
    /// How much each pixel changed. The change is averaged over its neighbours, so a soft blush counts whole while the
    /// speckles of a compressed or enlarged texture cancel out; half the change of the pixel itself keeps thin lines.
    /// </summary>
    private static float[] Amount(byte[] m, byte[] b, int w, int h, int channels)
    {
        var result = new float[w * h];
        for (var c = 0; c < channels; c++)
        {
            var k = c;
            var rows = new float[w * h];
            Parallel.For(0, h, Work.Calm(), y =>
            {
                for (var x = 0; x < w; x++)
                {
                    var sum = 0;
                    for (var i = -Blur; i <= Blur; i++)
                    {
                        var o = (y * w + Math.Clamp(x + i, 0, w - 1)) * 4 + k;
                        sum += m[o] - b[o];
                    }
                    rows[y * w + x] = sum / (2f * Blur + 1);
                }
            });
            Parallel.For(0, h, Work.Calm(), y =>
            {
                for (var x = 0; x < w; x++)
                {
                    var sum = 0f;
                    for (var i = -Blur; i <= Blur; i++)
                        sum += rows[Math.Clamp(y + i, 0, h - 1) * w + x];
                    var at = y * w + x;
                    var own = Math.Abs(m[at * 4 + k] - b[at * 4 + k]);
                    result[at] = MathF.Max(result[at], MathF.Max(MathF.Abs(sum) / (2f * Blur + 1), own * 0.5f));
                }
            });
        }
        return result;
    }

    private static float Keep(float amount, float threshold)
    {
        if (threshold <= 0)
            return amount > 0 ? 1 : 0;
        var t = Math.Clamp(amount / threshold - 1, 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private const int Grid = 192;

    private static IEnumerable<(float X, float Y)> Spots(bool[]? face, int faceWidth)
    {
        if (face != null && !face.Any(f => f))
            face = null;
        var faceHeight = face == null ? 0 : face.Length / faceWidth;
        for (var y = 0; y < Grid; y++)
            for (var x = 0; x < Grid; x++)
            {
                float u = (x + 0.5f) / Grid, v = (y + 0.5f) / Grid;
                if (face == null || face[(int)(v * faceHeight) * faceWidth + (int)(u * faceWidth)])
                    yield return (u, v);
            }
    }

    private static Vector4 At(RgbaImage img, float u, float v)
    {
        var o = (Math.Min(img.Height - 1, (int)(v * img.Height)) * img.Width + Math.Min(img.Width - 1, (int)(u * img.Width))) * 4;
        return new Vector4(img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]);
    }

    private static float Median(int[] histogram, int n)
    {
        var sum = 0;
        for (var i = 0; i < histogram.Length; i++)
            if ((sum += histogram[i]) * 2 >= n)
                return i;
        return 0;
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
}
