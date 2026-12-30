using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Formats;

/// <summary>
/// Repairs the light of a normal map compressed to BC7. The compressor gives the alpha no more care than the colours, and on
/// skin with light it is multiplied by its brightness: a few steps of 255 are specks in the creases and lumps at the edges
/// of what is painted, others in each smaller copy. Blocks without light are made dark again, and those with some are
/// compressed again, measuring the light as it is seen, when that comes out better.
/// </summary>
public static class Bc7Light
{
    private const uint Format = 0x6432;
    private const int Header = 80, Block = 16;
    /// <summary>Light nobody would see out of place.</summary>
    private const float Unseen = 0.02f;

    private static readonly int[] Four = { 0, 21, 43, 64 }, Eight = { 0, 9, 18, 27, 37, 46, 55, 64 },
                                  Sixteen = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    /// <param name="dazzle">How bright the light is (<see cref="LightFade.Dazzle"/>); null when the alpha is not light.</param>
    /// <returns>How many blocks were changed.</returns>
    public static int Repair(byte[] tex, RgbaImage from, float? dazzle)
    {
        if (tex.Length < Header || BitConverter.ToUInt32(tex, 4) != Format)
            return 0;
        int w = BitConverter.ToUInt16(tex, 8), h = BitConverter.ToUInt16(tex, 10), levels = Math.Max(1, tex[14] & 0x7F);
        if (w != from.Width || h != from.Height)
            throw new InvalidDataException("the texture is not that picture");
        var seen = LightFade.Table(dazzle ?? 0f);
        var at = Math.Max(Header, (int)BitConverter.ToUInt32(tex, 28));
        var pixels = from.Pixels;
        var changed = 0;
        for (var level = 0; level < levels; level++)
        {
            int columns = (w + 3) / 4, rows = (h + 3) / 4, start = at, lw = w, lh = h;
            if (start + (long)columns * rows * Block > tex.Length)
                break;
            var target = pixels;
            Parallel.For(0, rows, Work.Calm(), () => 0, (y, _, sum) =>
            {
                Span<byte> want = stackalloc byte[64];
                for (var x = 0; x < columns; x++)
                {
                    var lit = false;
                    for (var i = 0; i < 16; i++)
                    {
                        var o = (Math.Min(lh - 1, y * 4 + i / 4) * lw + Math.Min(lw - 1, x * 4 + i % 4)) * 4;
                        target.AsSpan(o, 4).CopyTo(want[(i * 4)..]);
                        lit |= target[o + 3] != 0;
                    }
                    var block = tex.AsSpan(start + (y * columns + x) * Block, Block);
                    if (lit ? dazzle != null && Relight(block, want, seen) : Darken(block))
                        sum++;
                }
                return sum;
            }, sum => Interlocked.Add(ref changed, sum));
            at += columns * rows * Block;
            if (level + 1 < levels)
                (pixels, w, h) = TexWriter.Downsample(pixels, w, h, dazzle ?? 0f);
        }
        return changed;
    }

    /// <summary>Puts the ends that the alpha is mixed from at 0. The colours stay, or go down by the one bit they shared with it.</summary>
    private static bool Darken(Span<byte> block)
    {
        var mode = 0;
        while (mode < 8 && (block[0] >> mode & 1) == 0)
            mode++;
        // Modes 4 and 5 can keep the alpha in the place of a colour.
        switch (mode)
        {
            case 4:
                var turned = block[0] >> 5 & 3;
                return turned == 0 ? Clear(block, 38, 12) : Clear(block, 8 + (turned - 1) * 10, 10);
            case 5:
                turned = block[0] >> 6 & 3;
                return turned == 0 ? Clear(block, 50, 16) : Clear(block, 8 + (turned - 1) * 14, 14);
            case 6:
                return Clear(block, 49, 16);
            case 7:
                return Clear(block, 74, 24);
            // The others have no alpha: no encoder chooses them for a block without any.
            default:
                return false;
        }
    }

    private static bool Clear(Span<byte> block, int from, int count)
    {
        var any = false;
        for (var bit = from; bit < from + count; bit++)
        {
            any |= (block[bit >> 3] >> (bit & 7) & 1) != 0;
            block[bit >> 3] &= (byte)~(1 << (bit & 7));
        }
        return any;
    }

    private static bool Relight(Span<byte> block, ReadOnlySpan<byte> want, float[] seen)
    {
        var best = Error(block, want, seen, out var worst);
        if (worst < Unseen)
            return false;
        Span<byte> tried = stackalloc byte[Block];
        var better = false;
        for (var way = 0; way < 3; way++)
        {
            if (way == 0)
                Apart(want, seen, 5, tried);
            else if (way == 1)
                Apart(want, seen, 4, tried);
            else
                Together(want, seen, tried);
            var error = Error(tried, want, seen, out _);
            if (error >= best)
                continue;
            best = error;
            tried.CopyTo(block);
            better = true;
        }
        return better;
    }

    /// <summary>How far a block is from its picture: the light as it is seen, and the relief, which bright light hides.</summary>
    private static float Error(ReadOnlySpan<byte> block, ReadOnlySpan<byte> want, float[] seen, out float worst)
    {
        Span<byte> got = stackalloc byte[64];
        TexReader.Bc7(block, got);
        var sum = 0f;
        worst = 0f;
        for (var o = 0; o < 64; o += 4)
        {
            var light = MathF.Abs(seen[got[o + 3]] - seen[want[o + 3]]);
            worst = MathF.Max(worst, light);
            float r = got[o] - want[o], g = got[o + 1] - want[o + 1], b = got[o + 2] - want[o + 2];
            sum += light * light + (r * r + g * g + b * b) / (255f * 255f) * Weight(seen[want[o + 3]]);
        }
        return sum;
    }

    private static float Weight(float light) => MathF.Max(0.1f, 1f - light);

    /// <summary>Modes 5 (finer colours) and 4 (more steps of light): each has the light on its own.</summary>
    private static void Apart(ReadOnlySpan<byte> want, float[] seen, int mode, Span<byte> block)
    {
        Span<int> light = stackalloc int[16], colour = stackalloc int[16], ends = stackalloc int[6];
        var steps = mode == 5 ? Four : Eight;
        var (dark, bright) = Light(want, seen, steps, mode == 5 ? 8 : 6, light);
        var bits = mode == 5 ? 7 : 5;
        Colours(want, seen, bits, colour, ends);
        if (light[0] >= steps.Length / 2)
        {
            (dark, bright) = (bright, dark);
            Turn(light, steps.Length);
        }
        if (colour[0] >= 2)
        {
            for (var c = 0; c < 3; c++)
                (ends[c], ends[c + 3]) = (ends[c + 3], ends[c]);
            Turn(colour, 4);
        }
        var to = new Bits();
        // The rotation, and in mode 4 the choice of which of the two has more steps, stay at 0: the light has them.
        to.Add(1 << mode, 8);
        for (var c = 0; c < 3; c++)
        {
            to.Add(ends[c], bits);
            to.Add(ends[c + 3], bits);
        }
        to.Add(dark, mode == 5 ? 8 : 6);
        to.Add(bright, mode == 5 ? 8 : 6);
        to.Indices(colour, 2);
        to.Indices(light, mode == 5 ? 2 : 3);
        to.Write(block);
    }

    /// <summary>Mode 6: sixteen steps shared by the light and the colours, for where the relief is even.</summary>
    private static void Together(ReadOnlySpan<byte> want, float[] seen, Span<byte> block)
    {
        Span<int> steps = stackalloc int[16];
        var (dark, bright) = Light(want, seen, Sixteen, 8, steps);
        Span<float> ends = stackalloc float[6];
        if (!Fit(want, seen, steps, Sixteen, ends))
        {
            steps.Clear();
            Average(want, seen, ends);
            ends[..3].CopyTo(ends[3..]);
        }
        if (steps[0] >= 8)
        {
            (dark, bright) = (bright, dark);
            for (var c = 0; c < 3; c++)
                (ends[c], ends[c + 3]) = (ends[c + 3], ends[c]);
            Turn(steps, 16);
        }
        var to = new Bits();
        to.Add(1 << 6, 7);
        // The last bit of each end is shared by its four values: the light decides it.
        for (var c = 0; c < 3; c++)
        {
            to.Add(Near((ends[c] - (dark & 1)) / 2f, 127), 7);
            to.Add(Near((ends[c + 3] - (bright & 1)) / 2f, 127), 7);
        }
        to.Add(dark >> 1, 7);
        to.Add(bright >> 1, 7);
        to.Add(dark & 1, 1);
        to.Add(bright & 1, 1);
        to.Indices(steps, 4);
        to.Write(block);
    }

    private static void Turn(Span<int> steps, int count)
    {
        for (var i = 0; i < 16; i++)
            steps[i] = count - 1 - steps[i];
    }

    private static int Near(float v, int max) => Math.Clamp((int)MathF.Round(v), 0, max);

    private static int Expand(int v, int bits) => v << (8 - bits) | v >> (2 * bits - 8);

    /// <summary>The two ends whose mixes look most like the light of the block, and which mix each texel takes.</summary>
    private static (int Dark, int Bright) Light(ReadOnlySpan<byte> want, float[] seen, int[] factors, int bits, Span<int> steps)
    {
        int min = 255, max = 0, top = (1 << bits) - 1;
        for (var i = 0; i < 16; i++)
        {
            min = Math.Min(min, want[i * 4 + 3]);
            max = Math.Max(max, want[i * 4 + 3]);
        }
        Span<int> now = stackalloc int[16];
        int dark = Near(min * top / 255f, top), bright = Near(max * top / 255f, top);
        var best = Try(want, seen, factors, bits, dark, bright, steps);
        // With both dark skin and full light in a block, the soft edge between them needs steps more than the light does.
        foreach (var part in stackalloc[] { 0.6f, 0.35f, 0.2f, 0.1f, 0.05f })
            Take(Near(min * top / 255f, top), Near((min + (max - min) * part) * top / 255f, top), want, steps, now);
        for (var by = Math.Max(1, top / 16); by > 0; by /= 2)
        {
            Take(dark - by, bright, want, steps, now);
            Take(dark + by, bright, want, steps, now);
            Take(dark, bright - by, want, steps, now);
            Take(dark, bright + by, want, steps, now);
        }
        return (dark, bright);

        void Take(int d, int b, ReadOnlySpan<byte> px, Span<int> kept, Span<int> trial)
        {
            if (d < 0 || b < 0 || d > top || b > top)
                return;
            var error = Try(px, seen, factors, bits, d, b, trial);
            if (error >= best)
                return;
            (best, dark, bright) = (error, d, b);
            trial.CopyTo(kept);
        }
    }

    private static float Try(ReadOnlySpan<byte> want, float[] seen, int[] factors, int bits, int dark, int bright, Span<int> steps)
    {
        if (bits < 8)
            (dark, bright) = (Expand(dark, bits), Expand(bright, bits));
        Span<float> mixes = stackalloc float[factors.Length];
        for (var s = 0; s < mixes.Length; s++)
            mixes[s] = seen[(dark * (64 - factors[s]) + bright * factors[s] + 32) >> 6];
        var sum = 0f;
        for (var i = 0; i < 16; i++)
        {
            var light = seen[want[i * 4 + 3]];
            var near = float.MaxValue;
            for (var s = 0; s < mixes.Length; s++)
                if (MathF.Abs(mixes[s] - light) is var off && off < near)
                    (near, steps[i]) = (off, s);
            sum += near * near;
        }
        return sum;
    }

    /// <summary>The colours along the line where they vary most, in four steps.</summary>
    private static void Colours(ReadOnlySpan<byte> want, float[] seen, int bits, Span<int> steps, Span<int> ends)
    {
        Span<float> middle = stackalloc float[3], line = stackalloc float[3], next = stackalloc float[3], exact = stackalloc float[6];
        Average(want, seen, middle);
        exact.Clear();
        // It starts along the colour that varies most, which can't be at right angles to the answer.
        for (var i = 0; i < 64; i++)
            if (i % 4 != 3)
                exact[i % 4] += (want[i] - middle[i % 4]) * (want[i] - middle[i % 4]);
        line.Clear();
        line[exact[0] >= exact[1] && exact[0] >= exact[2] ? 0 : exact[1] >= exact[2] ? 1 : 2] = 1f;
        for (var turn = 0; turn < 6; turn++)
        {
            next.Clear();
            for (var i = 0; i < 16; i++)
            {
                float r = want[i * 4] - middle[0], g = want[i * 4 + 1] - middle[1], b = want[i * 4 + 2] - middle[2];
                var along = r * line[0] + g * line[1] + b * line[2];
                along *= Weight(seen[want[i * 4 + 3]]);
                next[0] += r * along;
                next[1] += g * along;
                next[2] += b * along;
            }
            var length = MathF.Sqrt(next[0] * next[0] + next[1] * next[1] + next[2] * next[2]);
            if (length < 1e-4f)
                break;
            for (var c = 0; c < 3; c++)
                line[c] = next[c] / length;
        }
        float low = 0f, high = 0f;
        for (var i = 0; i < 16; i++)
        {
            var along = (want[i * 4] - middle[0]) * line[0] + (want[i * 4 + 1] - middle[1]) * line[1] + (want[i * 4 + 2] - middle[2]) * line[2];
            low = MathF.Min(low, along);
            high = MathF.Max(high, along);
        }
        for (var c = 0; c < 3; c++)
            (exact[c], exact[c + 3]) = (middle[c] + line[c] * low, middle[c] + line[c] * high);
        var top = (1 << bits) - 1;
        for (var pass = 0; ; pass++)
        {
            for (var c = 0; c < 6; c++)
                ends[c] = Near(exact[c] * top / 255f, top);
            for (var i = 0; i < 16; i++)
            {
                var near = float.MaxValue;
                for (var s = 0; s < 4; s++)
                {
                    var off = 0f;
                    for (var c = 0; c < 3; c++)
                    {
                        var d = ((Expand(ends[c], bits) * (64 - Four[s]) + Expand(ends[c + 3], bits) * Four[s] + 32) >> 6) - want[i * 4 + c];
                        off += d * d;
                    }
                    if (off < near)
                        (near, steps[i]) = (off, s);
                }
            }
            if (pass == 1 || !Fit(want, seen, steps, Four, exact))
                return;
        }
    }

    private static void Average(ReadOnlySpan<byte> want, float[] seen, Span<float> to)
    {
        var all = 0f;
        to[..3].Clear();
        for (var i = 0; i < 16; i++)
        {
            var weight = Weight(seen[want[i * 4 + 3]]);
            all += weight;
            for (var c = 0; c < 3; c++)
                to[c] += want[i * 4 + c] * weight;
        }
        for (var c = 0; c < 3; c++)
            to[c] /= all;
    }

    /// <summary>The two colours that come closest with the mixes already chosen; false when all texels take the same.</summary>
    private static bool Fit(ReadOnlySpan<byte> want, float[] seen, ReadOnlySpan<int> steps, int[] factors, Span<float> ends)
    {
        float aa = 0f, ab = 0f, bb = 0f;
        Span<float> a = stackalloc float[3], b = stackalloc float[3];
        a.Clear();
        b.Clear();
        for (var i = 0; i < 16; i++)
        {
            float t = factors[steps[i]] / 64f, u = 1f - t, weight = Weight(seen[want[i * 4 + 3]]);
            aa += u * u * weight;
            ab += u * t * weight;
            bb += t * t * weight;
            for (var c = 0; c < 3; c++)
            {
                a[c] += want[i * 4 + c] * u * weight;
                b[c] += want[i * 4 + c] * t * weight;
            }
        }
        var det = aa * bb - ab * ab;
        if (det < 1e-4f)
            return false;
        for (var c = 0; c < 3; c++)
        {
            ends[c] = Math.Clamp((a[c] * bb - b[c] * ab) / det, 0f, 255f);
            ends[c + 3] = Math.Clamp((b[c] * aa - a[c] * ab) / det, 0f, 255f);
        }
        return true;
    }

    private struct Bits
    {
        private UInt128 all;
        private int count;

        public void Add(int value, int bits)
        {
            all |= (UInt128)(uint)value << count;
            count += bits;
        }

        /// <summary>The first one always has a 0 on top, which is not written.</summary>
        public void Indices(ReadOnlySpan<int> steps, int bits)
        {
            for (var i = 0; i < 16; i++)
                Add(steps[i], i == 0 ? bits - 1 : bits);
        }

        public readonly void Write(Span<byte> block)
        {
            for (var i = 0; i < Block; i++)
                block[i] = (byte)(all >> (i * 8));
        }
    }
}
