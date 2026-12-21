using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Ready-made cybersigilism designs (sharp, thorny, mostly symmetric linework: spines, gothic crosses, blades, curls,
/// four-pointed sparkles, chains), drawn from a number so the plugin carries none as files. Each one is black ink on a
/// transparent picture, for a tattoo, or tinted and raised for a scar. The same number always draws the same design.
/// </summary>
public static class Sigils
{
    public const int Count = 200;

    /// <summary>The kinds of design, each drawn its own way.</summary>
    public enum Kind { Spine, Cross, Wings, Band, Crescent, Star, Flow, Vine }

    /// <summary>The kind of design <paramref name="index"/> is (0 … <see cref="Count"/> − 1).</summary>
    public static Kind KindOf(int index) => (Kind)(Math.Abs(index) % 8);

    /// <summary>Width ÷ height of the design's picture.</summary>
    public static float Aspect(int index) => KindOf(index) switch
    {
        Kind.Spine => 0.45f,
        Kind.Cross => 0.6f,
        Kind.Wings => 1.9f,
        Kind.Band => 3.2f,
        Kind.Crescent => 0.75f,
        Kind.Star => 1f,
        Kind.Flow => 0.62f,
        _ => 0.5f,
    };

    /// <summary>Design <paramref name="index"/> drawn <paramref name="height"/> pixels tall (black ink, its alpha the coverage).</summary>
    public static RgbaImage Draw(int index, int height)
    {
        height = Math.Max(16, height);
        var width = Math.Max(16, (int)MathF.Round(height * Aspect(index)));
        var ink = new Ink(width, height, 2);
        var rng = new Rng((uint)(index * 7919 + 17));
        var d = new Designer(ink, rng, Aspect(index));
        switch (KindOf(index))
        {
            case Kind.Spine: d.Spine(); break;
            case Kind.Cross: d.CrossPiece(); break;
            case Kind.Wings: d.Wings(); break;
            case Kind.Band: d.Band(); break;
            case Kind.Crescent: d.Crescent(); break;
            case Kind.Star: d.Star(); break;
            case Kind.Flow: d.Flow(); break;
            default: d.Vine(); break;
        }
        // Some designs are drawn hollow: thick parts become outlines (the inside left as skin).
        if (rng.Next() < 0.3f)
            ink.Hollow(MathF.Max(1.5f, height * 0.0045f));
        return ink.ToImage();
    }

    // ------------------------------------------------------------------ drawing

    /// <summary>A small, fixed random number source (the same on every machine).</summary>
    private sealed class Rng
    {
        private ulong state;
        public Rng(uint seed) => state = seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;

        public float Next()
        {
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 40) / (float)(1UL << 24);
        }

        public float Range(float a, float b) => a + (b - a) * Next();
        public int Int(int a, int b) => a + (int)MathF.Floor(Next() * (b - a + 1)) % (b - a + 1);
        public bool Chance(float p) => Next() < p;
    }

    /// <summary>
    /// Coverage drawn supersampled, in design units: x from −aspect to aspect, y from −1 (top) to 1 (bottom), with a
    /// margin around.
    /// </summary>
    private sealed class Ink
    {
        private readonly int w, h, ss;
        private readonly float[] cover;
        private readonly float scale;
        private readonly Vector2 centre;

        public Ink(int width, int height, int supersample)
        {
            ss = supersample;
            w = width * ss;
            h = height * ss;
            cover = new float[w * h];
            // A margin of 6% of the height on every side.
            scale = h / 2f * 0.88f;
            centre = new Vector2(w / 2f, h / 2f);
        }

        public float PixelsPerUnit => scale;

        private Vector2 Px(Vector2 p) => centre + p * scale;

        /// <summary>A stroke through <paramref name="pts"/> whose half-width at each point is given (design units).</summary>
        public void Stroke(IReadOnlyList<Vector2> pts, IReadOnlyList<float> halfWidths)
        {
            for (var i = 0; i + 1 < pts.Count; i++)
                Capsule(Px(pts[i]), Px(pts[i + 1]), halfWidths[i] * scale, halfWidths[i + 1] * scale);
        }

        /// <summary>A segment with round ends, its half-width going from <paramref name="ra"/> to <paramref name="rb"/> (pixels).</summary>
        private void Capsule(Vector2 a, Vector2 b, float ra, float rb)
        {
            // Hairlines stay a supersampled pixel wide, fainter.
            var faint = 1f;
            var rmax = MathF.Max(ra, rb);
            if (rmax < 0.5f)
            {
                faint = MathF.Max(rmax / 0.5f, 0.15f);
                ra = MathF.Max(ra, 0.5f * ra / MathF.Max(rmax, 1e-6f));
                rb = MathF.Max(rb, 0.5f * rb / MathF.Max(rmax, 1e-6f));
            }
            var reach = MathF.Max(ra, rb) + 1;
            var x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, b.X) - reach));
            var x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, b.X) + reach));
            var y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, b.Y) - reach));
            var y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, b.Y) + reach));
            var ab = b - a;
            var len2 = MathF.Max(ab.LengthSquared(), 1e-9f);
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var t = Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f);
                    var r = ra + (rb - ra) * t;
                    var dist = Vector2.Distance(p, a + ab * t);
                    var c = Math.Clamp(r - dist + 0.5f, 0f, 1f) * faint;
                    var i = y * w + x;
                    if (c > cover[i])
                        cover[i] = c;
                }
        }

        /// <summary>A filled disc (design units).</summary>
        public void Dot(Vector2 at, float radius) => Capsule(Px(at), Px(at), radius * scale, radius * scale);

        /// <summary>A ring (design units).</summary>
        public void Ring(Vector2 at, float radius, float half)
        {
            var pts = new List<Vector2>();
            var hw = new List<float>();
            for (var i = 0; i <= 48; i++)
            {
                var a = i / 48f * MathF.PI * 2;
                pts.Add(at + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius);
                hw.Add(half);
            }
            Stroke(pts, hw);
        }

        /// <summary>Keeps only the outline of thick parts: what is more than <paramref name="pixels"/> inside the ink is taken out.</summary>
        public void Hollow(float pixels)
        {
            var k = Math.Max(1, (int)MathF.Round(pixels * ss));
            var eroded = Erode(cover, k);
            // Only parts thick enough to keep an inside get hollow; thin lines stay whole.
            for (var i = 0; i < cover.Length; i++)
                cover[i] = Math.Clamp(cover[i] - eroded[i], 0f, 1f);
        }

        private float[] Erode(float[] src, int k)
        {
            var tmp = new float[src.Length];
            var dst = new float[src.Length];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var m = 1f;
                    for (var d = -k; d <= k && m > 0; d++)
                    {
                        var xx = x + d;
                        m = MathF.Min(m, xx < 0 || xx >= w ? 0f : src[y * w + xx]);
                    }
                    tmp[y * w + x] = m;
                }
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var m = 1f;
                    for (var d = -k; d <= k && m > 0; d++)
                    {
                        var yy = y + d;
                        m = MathF.Min(m, yy < 0 || yy >= h ? 0f : tmp[yy * w + x]);
                    }
                    dst[y * w + x] = m;
                }
            return dst;
        }

        public RgbaImage ToImage()
        {
            int ow = w / ss, oh = h / ss;
            var px = new byte[ow * oh * 4];
            for (var y = 0; y < oh; y++)
                for (var x = 0; x < ow; x++)
                {
                    var sum = 0f;
                    for (var sy = 0; sy < ss; sy++)
                        for (var sx = 0; sx < ss; sx++)
                            sum += cover[(y * ss + sy) * w + x * ss + sx];
                    var a = sum / (ss * ss);
                    px[(y * ow + x) * 4 + 3] = (byte)Math.Clamp((int)MathF.Round(a * 255f), 0, 255);
                }
            return new RgbaImage { Width = ow, Height = oh, Pixels = px };
        }
    }

    /// <summary>The motifs of the style, and the designs made of them.</summary>
    private sealed class Designer
    {
        private readonly Ink ink;
        private readonly Rng rng;
        private readonly float aspect;
        /// <summary>The thinnest line (design units), about a pixel at 1024 px tall.</summary>
        private readonly float hair;
        /// <summary>The line weight of this design: some are finer, some bolder.</summary>
        private readonly float weight;
        /// <summary>Mirror every motif across x = 0.</summary>
        private bool symmetric;

        public Designer(Ink ink, Rng rng, float aspect)
        {
            this.ink = ink;
            this.rng = rng;
            this.aspect = aspect;
            hair = 1.1f / 512f;
            weight = rng.Range(0.95f, 1.6f);
        }

        private float W(float units) => units * weight;

        private static Vector2 Mx(Vector2 p) => new(-p.X, p.Y);

        // ---- strokes

        /// <summary>
        /// A stroke along a cubic curve whose half-width follows a profile: <paramref name="w0"/> at the start,
        /// <paramref name="wMid"/> in the middle, <paramref name="w1"/> at the end (0: a sharp point).
        /// </summary>
        private void Curve(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float w0, float wMid, float w1, bool mirror = true)
        {
            const int n = 40;
            var pts = new List<Vector2>(n + 1);
            var hw = new List<float>(n + 1);
            for (var i = 0; i <= n; i++)
            {
                var t = i / (float)n;
                pts.Add(Bezier(a, b, c, d, t));
                var mid = MathF.Sin(t * MathF.PI);
                var ends = t < 0.5f ? w0 + (wMid - w0) * mid : w1 + (wMid - w1) * mid;
                hw.Add(MathF.Max(ends, 0f));
            }
            ink.Stroke(pts, hw);
            if (mirror && symmetric && MathF.Abs(a.X) + MathF.Abs(d.X) + MathF.Abs(b.X) + MathF.Abs(c.X) > 1e-4f)
                ink.Stroke(pts.ConvertAll(Mx), hw);
        }

        private static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            var u = 1 - t;
            return a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t);
        }

        private static Vector2 BezierTangent(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            var u = 1 - t;
            var v = (b - a) * (3 * u * u) + (c - b) * (6 * u * t) + (d - c) * (3 * t * t);
            return v.LengthSquared() > 1e-12f ? Vector2.Normalize(v) : Vector2.UnitY;
        }

        /// <summary>A straight line tapering from <paramref name="w0"/> to <paramref name="w1"/>.</summary>
        private void Line(Vector2 a, Vector2 b, float w0, float w1, bool mirror = true) =>
            Curve(a, Vector2.Lerp(a, b, 1 / 3f), Vector2.Lerp(a, b, 2 / 3f), b, w0, (w0 + w1) / 2, w1, mirror);

        /// <summary>A thorn: from a base of <paramref name="half"/> half-width to a sharp point, slightly curved.</summary>
        private void Thorn(Vector2 at, Vector2 dir, float length, float half, float bend = 0.15f, bool mirror = true)
        {
            dir = Vector2.Normalize(dir);
            var side = new Vector2(-dir.Y, dir.X);
            var tip = at + dir * length + side * (length * bend);
            Curve(at, at + dir * length * 0.4f, at + dir * length * 0.75f + side * length * bend * 0.6f, tip, half, half * 0.55f, 0f, mirror);
        }

        /// <summary>A blade: a long curved leaf, pointed at both ends, widest in the middle.</summary>
        private void Blade(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float widest, bool mirror = true) =>
            Curve(a, b, c, d, hair * 0.6f, widest, 0f, mirror);

        /// <summary>A four-pointed sparkle: a long vertical ray, a shorter horizontal one, and short diagonals.</summary>
        private void Sparkle(Vector2 at, float size, bool mirror = true)
        {
            var v = size * rng.Range(1.0f, 1.8f);
            var hz = size * rng.Range(0.55f, 1.0f);
            var core = W(0.006f) * rng.Range(0.8f, 1.3f);
            Line(at, at + new Vector2(0, -v), core, 0, mirror);
            Line(at, at + new Vector2(0, v * rng.Range(0.6f, 1.3f)), core, 0, mirror);
            Line(at, at + new Vector2(hz, 0), core, 0, mirror);
            Line(at, at + new Vector2(-hz, 0), core, 0, mirror);
            if (rng.Chance(0.6f))
            {
                var dg = size * rng.Range(0.2f, 0.35f);
                foreach (var s in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
                    Line(at, at + Vector2.Normalize(s) * dg, core * 0.6f, 0, mirror);
            }
            if (rng.Chance(0.4f))
                Line(at + new Vector2(-hz * 0.5f, -v * 0.55f), at + new Vector2(hz * 0.5f, -v * 0.55f), hair, hair * 0.5f, mirror);
        }

        /// <summary>A curl: a tightening spiral ending in a point, thorns on its back.</summary>
        private void Curl(Vector2 at, float radius, float startAngle, bool clockwise, float width, bool mirror = true)
        {
            var pts = new List<Vector2>();
            var hw = new List<float>();
            var turns = rng.Range(0.9f, 1.6f);
            const int n = 60;
            var sign = clockwise ? 1f : -1f;
            for (var i = 0; i <= n; i++)
            {
                var t = i / (float)n;
                var a = startAngle + sign * t * turns * MathF.PI * 2;
                var r = radius * MathF.Pow(1 - t * 0.85f, 1.3f);
                pts.Add(at + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r);
                hw.Add(width * (1 - t * 0.9f) * MathF.Min(1, t * 6 + 0.25f));
            }
            ink.Stroke(pts, hw);
            if (mirror && symmetric)
                ink.Stroke(pts.ConvertAll(Mx), hw);
            // Thorns on the outside of the first turn.
            if (rng.Chance(0.6f))
                for (var i = 1; i <= 2; i++)
                {
                    // On the spiral itself, where it is still wide: the thorn grows out of the line.
                    var t = i * 0.22f / turns;
                    var a = startAngle + sign * t * turns * MathF.PI * 2;
                    var p = at + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius * MathF.Pow(1 - t * 0.85f, 1.3f);
                    var outward = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    var along = new Vector2(-MathF.Sin(a), MathF.Cos(a)) * sign;
                    Thorn(p, outward * 0.6f - along * 0.8f, radius * 0.45f, width * 0.8f, 0.1f, mirror);
                }
        }

        /// <summary>A thorny curve: a stroke with thorns leaning back along it, on alternating sides.</summary>
        private void ThornyCurve(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float width, int thorns, bool mirror = true)
        {
            Curve(a, b, c, d, width, width * 1.1f, 0f, mirror);
            for (var i = 0; i < thorns; i++)
            {
                var t = (i + 0.7f) / (thorns + 0.6f);
                var p = Bezier(a, b, c, d, t);
                var tan = BezierTangent(a, b, c, d, t);
                var side = new Vector2(-tan.Y, tan.X) * (i % 2 == 0 ? 1 : -1);
                var len = Vector2.Distance(a, d) * rng.Range(0.07f, 0.16f) * (1.1f - t * 0.5f);
                Thorn(p, side * 0.8f + tan * 0.6f, len, width * 0.9f, 0.1f * (i % 2 == 0 ? 1 : -1), mirror);
            }
        }

        /// <summary>A gothic cross: bars with pointed, flared ends and a diamond at the middle.</summary>
        private void GothicCross(Vector2 at, float size, float width)
        {
            var up = size * rng.Range(0.8f, 1.1f);
            var down = size * rng.Range(1.5f, 2.3f);
            var arm = size * rng.Range(0.6f, 0.9f);
            // Bars: widest near the middle, pointed tips.
            Curve(at, at + new Vector2(0, -up * 0.3f), at + new Vector2(0, -up * 0.7f), at + new Vector2(0, -up), width, width * 0.8f, 0, false);
            Curve(at, at + new Vector2(0, down * 0.3f), at + new Vector2(0, down * 0.7f), at + new Vector2(0, down), width, width * 0.9f, 0, false);
            Curve(at, at + new Vector2(arm * 0.3f, 0), at + new Vector2(arm * 0.7f, 0), at + new Vector2(arm, 0), width, width * 0.8f, 0, false);
            Curve(at, at + new Vector2(-arm * 0.3f, 0), at + new Vector2(-arm * 0.7f, 0), at + new Vector2(-arm, 0), width, width * 0.8f, 0, false);
            // Flares near each tip: small thorns pointing back.
            foreach (var (dir, len) in new[] { (new Vector2(0, -1), up), (new Vector2(1, 0), arm), (new Vector2(-1, 0), arm), (new Vector2(0, 1), down * 0.55f) })
            {
                var side = new Vector2(-dir.Y, dir.X);
                var p = at + dir * len * 0.72f;
                Thorn(p, side - dir * 0.5f, len * 0.22f, width * 0.6f, 0.1f, false);
                Thorn(p, -side - dir * 0.5f, len * 0.22f, width * 0.6f, -0.1f, false);
            }
            ink.Dot(at, width * 1.6f);
            if (rng.Chance(0.5f))
                ink.Ring(at, size * 0.32f, hair * 1.2f);
        }

        /// <summary>A chain of small links hanging from <paramref name="from"/>, with a little cross at its end.</summary>
        private void Chain(Vector2 from, float length, bool mirror = true)
        {
            var links = (int)(length / 0.022f);
            var sway = rng.Range(-0.08f, 0.08f);
            for (var i = 0; i < links; i++)
            {
                var t = i / (float)Math.Max(1, links);
                var p = from + new Vector2(sway * MathF.Sin(t * MathF.PI), length * t);
                ink.Dot(p, W(0.0042f));
                if (mirror && symmetric)
                    ink.Dot(Mx(p), W(0.0042f));
            }
            var end = from + new Vector2(0, length);
            var s = rng.Range(0.03f, 0.055f);
            Line(end, end + new Vector2(0, s * 1.6f), W(0.006f), 0, mirror);
            Line(end + new Vector2(0, s * 0.35f), end + new Vector2(s * 0.55f, s * 0.35f), W(0.005f), 0, mirror);
            Line(end + new Vector2(0, s * 0.35f), end + new Vector2(-s * 0.55f, s * 0.35f), W(0.005f), 0, mirror);
            Line(end, end + new Vector2(0, -s * 0.3f), W(0.005f), 0, mirror);
        }

        /// <summary>An orb: a ring with a crescent shade inside, sometimes with a sparkle.</summary>
        private void Orb(Vector2 at, float radius, bool mirror = true)
        {
            var pts = new List<Vector2>();
            var hw = new List<float>();
            for (var i = 0; i <= 48; i++)
            {
                var a = i / 48f * MathF.PI * 2;
                pts.Add(at + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius);
                // Thicker on one side, like the refs' shaded orbs.
                hw.Add(W(0.003f) + W(0.006f) * MathF.Max(0, MathF.Cos(a - 2.4f)));
            }
            ink.Stroke(pts, hw);
            if (mirror && symmetric)
                ink.Stroke(pts.ConvertAll(Mx), hw);
            if (rng.Chance(0.5f))
                Sparkle(at + new Vector2(radius * 0.9f, radius * 0.9f), radius * 0.9f, mirror);
        }

        // ---- designs

        /// <summary>A tall spine: a central axis with mirrored blades, thorns and curls along it, ending in points.</summary>
        public void Spine()
        {
            symmetric = true;
            var nodes = rng.Int(3, 5);
            var top = -0.97f;
            var bottom = 0.97f;
            var core = W(0.009f);
            Line(new Vector2(0, -0.1f), new Vector2(0, top), core, 0, false);
            Line(new Vector2(0, -0.1f), new Vector2(0, bottom), core, 0, false);
            for (var i = 0; i < nodes; i++)
            {
                var y = -0.75f + 1.45f * i / Math.Max(1, nodes - 1);
                var spread = aspect * rng.Range(0.55f, 0.95f);
                var at = new Vector2(0, y);
                switch (rng.Int(0, 4))
                {
                    case 0:
                        Blade(at, at + new Vector2(spread * 0.4f, -0.05f), at + new Vector2(spread * 0.8f, -0.2f), at + new Vector2(spread, rng.Range(-0.35f, -0.1f)), W(0.018f));
                        break;
                    case 1:
                        Curl(at + new Vector2(spread * 0.45f, rng.Range(-0.05f, 0.05f)), spread * 0.35f, rng.Range(0, 6.28f), rng.Chance(0.5f), W(0.007f));
                        Line(at, at + new Vector2(spread * 0.2f, 0), W(0.006f), W(0.004f));
                        break;
                    case 2:
                        ThornyCurve(at, at + new Vector2(spread * 0.3f, 0.08f), at + new Vector2(spread * 0.7f, 0.1f), at + new Vector2(spread, rng.Range(0.1f, 0.3f)), W(0.006f), rng.Int(2, 4));
                        break;
                    case 3:
                        Thorn(at, new Vector2(1, rng.Range(-0.6f, 0.4f)), spread * 0.8f, W(0.012f), rng.Range(-0.2f, 0.2f));
                        Thorn(at + new Vector2(0, 0.05f), new Vector2(1, 0.7f), spread * 0.45f, W(0.008f), 0.15f);
                        break;
                    default:
                        Blade(at, at + new Vector2(spread * 0.3f, 0.1f), at + new Vector2(spread * 0.7f, 0.15f), at + new Vector2(spread * 0.9f, -0.15f), W(0.014f));
                        Blade(at, at + new Vector2(spread * 0.25f, -0.1f), at + new Vector2(spread * 0.55f, -0.2f), at + new Vector2(spread * 0.6f, -0.35f), W(0.009f));
                        break;
                }
                if (rng.Chance(0.45f))
                    ink.Dot(at, core * 1.8f);
            }
            if (rng.Chance(0.6f))
                Sparkle(new Vector2(0, top * 0.82f), rng.Range(0.1f, 0.18f), false);
            if (rng.Chance(0.4f))
                Orb(new Vector2(0, rng.Range(-0.2f, 0.3f)), rng.Range(0.06f, 0.1f), false);
            if (rng.Chance(0.35f))
                Chain(new Vector2(aspect * 0.5f, rng.Range(-0.6f, -0.2f)), rng.Range(0.2f, 0.45f));
        }

        /// <summary>A gothic cross framed by mirrored thorny curves, blades and sparkles.</summary>
        public void CrossPiece()
        {
            symmetric = true;
            var at = new Vector2(0, rng.Range(-0.3f, -0.1f));
            GothicCross(at, rng.Range(0.28f, 0.4f), W(0.012f));
            var frames = rng.Int(1, 3);
            for (var i = 0; i < frames; i++)
            {
                var y0 = at.Y + rng.Range(-0.2f, 0.4f);
                var r = aspect * rng.Range(0.5f, 0.95f);
                if (rng.Chance(0.5f))
                    ThornyCurve(new Vector2(0.03f, y0 - 0.55f), new Vector2(r * 1.1f, y0 - 0.4f), new Vector2(r * 1.05f, y0 + 0.35f),
                                new Vector2(rng.Range(0.05f, 0.25f), y0 + rng.Range(0.6f, 0.9f)), W(0.006f), rng.Int(2, 5));
                else
                    Blade(new Vector2(0.05f, y0 + 0.5f), new Vector2(r, y0 + 0.4f), new Vector2(r * 1.1f, y0 - 0.2f), new Vector2(r * 0.5f, y0 - rng.Range(0.5f, 0.8f)), W(0.016f));
            }
            if (rng.Chance(0.7f))
                Sparkle(new Vector2(aspect * rng.Range(0.45f, 0.75f), rng.Range(-0.8f, -0.4f)), rng.Range(0.08f, 0.14f));
            if (rng.Chance(0.5f))
                Curl(new Vector2(aspect * rng.Range(0.35f, 0.6f), rng.Range(0.3f, 0.7f)), rng.Range(0.08f, 0.15f), rng.Range(0, 6.28f), rng.Chance(0.5f), W(0.006f));
            if (rng.Chance(0.4f))
                Chain(new Vector2(aspect * rng.Range(0.3f, 0.5f), at.Y), rng.Range(0.3f, 0.6f));
        }

        /// <summary>Wings: blades and thorny curves sweeping out from the middle, for the chest, back or neck.</summary>
        public void Wings()
        {
            symmetric = true;
            var centre = new Vector2(0, rng.Range(-0.2f, 0.1f));
            var feathers = rng.Int(3, 6);
            for (var i = 0; i < feathers; i++)
            {
                var t = i / (float)Math.Max(1, feathers - 1);
                var reach = aspect * rng.Range(0.75f, 0.97f) * (1 - t * 0.35f);
                var lift = -0.75f + t * 1.1f + rng.Range(-0.08f, 0.08f);
                var start = centre + new Vector2(rng.Range(0.02f, 0.12f), t * 0.25f);
                if (i % 2 == 0 || rng.Chance(0.3f))
                    Blade(start, start + new Vector2(reach * 0.3f, -0.15f), start + new Vector2(reach * 0.7f, lift * 0.6f), new Vector2(reach, lift), W(0.02f) * (1 - t * 0.4f));
                else
                    ThornyCurve(start, start + new Vector2(reach * 0.35f, -0.05f), start + new Vector2(reach * 0.75f, lift * 0.5f), new Vector2(reach, lift), W(0.007f), rng.Int(2, 4));
            }
            if (rng.Chance(0.6f))
                GothicCross(centre, rng.Range(0.18f, 0.28f), W(0.01f));
            else
            {
                Line(centre + new Vector2(0, -0.6f), centre + new Vector2(0, 0.9f), W(0.008f), 0, false);
                Sparkle(centre, rng.Range(0.15f, 0.25f), false);
            }
            if (rng.Chance(0.6f))
                Sparkle(new Vector2(aspect * rng.Range(0.4f, 0.7f), rng.Range(0.2f, 0.6f)), rng.Range(0.08f, 0.13f));
            if (rng.Chance(0.4f))
                Curl(new Vector2(aspect * rng.Range(0.25f, 0.45f), rng.Range(0.25f, 0.55f)), rng.Range(0.08f, 0.14f), rng.Range(0, 6.28f), rng.Chance(0.5f), W(0.006f));
        }

        /// <summary>A band: a horizontal piece for an arm, a leg or the waist, mirrored both ways.</summary>
        public void Band()
        {
            symmetric = true;
            var core = W(0.012f);
            Line(new Vector2(0, 0), new Vector2(aspect * 0.97f, rng.Range(-0.05f, 0.05f)), core, 0);
            // Small barbs along the line, leaning outwards.
            var barbs = rng.Int(4, 9);
            for (var i = 0; i < barbs; i++)
            {
                var x = aspect * rng.Range(0.1f, 0.9f);
                var up = rng.Chance(0.5f) ? -1f : 1f;
                Thorn(new Vector2(x, 0), new Vector2(0.8f, up), rng.Range(0.12f, 0.25f), core * 0.8f, 0.1f);
            }
            var nodes = rng.Int(3, 5);
            for (var i = 0; i < nodes; i++)
            {
                var x = aspect * (0.12f + 0.78f * i / Math.Max(1, nodes - 1));
                var at = new Vector2(x, 0);
                var h = rng.Range(0.45f, 0.85f);
                switch (rng.Int(0, 2))
                {
                    case 0:
                        Blade(at, at + new Vector2(0.1f, -h * 0.4f), at + new Vector2(0.3f, -h * 0.8f), at + new Vector2(rng.Range(0.2f, 0.5f), -h), W(0.016f));
                        Blade(at, at + new Vector2(0.1f, h * 0.4f), at + new Vector2(0.3f, h * 0.8f), at + new Vector2(rng.Range(0.2f, 0.5f), h), W(0.016f));
                        break;
                    case 1:
                        Thorn(at, new Vector2(0.3f, -1), h, W(0.01f), 0.2f);
                        Thorn(at, new Vector2(0.3f, 1), h * 0.8f, W(0.01f), -0.2f);
                        break;
                    default:
                        Curl(at + new Vector2(0.1f, -h * 0.5f), h * 0.35f, rng.Range(0, 6.28f), true, W(0.006f));
                        Curl(at + new Vector2(0.1f, h * 0.5f), h * 0.35f, rng.Range(0, 6.28f), false, W(0.006f));
                        break;
                }
            }
            Sparkle(Vector2.Zero, rng.Range(0.35f, 0.6f), false);
            if (rng.Chance(0.5f))
                ink.Ring(Vector2.Zero, rng.Range(0.18f, 0.3f), hair * 1.3f);
        }

        /// <summary>A crescent: a large curved blade with thorns, a sparkle or an orb in its curve.</summary>
        public void Crescent()
        {
            symmetric = false;
            var r = 0.85f;
            var open = rng.Range(0.6f, 1.1f);
            var a0 = -MathF.PI / 2 - open;
            var a1 = MathF.PI / 2 + open * 0.3f;
            var c = new Vector2(aspect * 0.25f, 0);
            var pts = new List<Vector2>();
            var hw = new List<float>();
            const int n = 80;
            for (var i = 0; i <= n; i++)
            {
                var t = i / (float)n;
                var a = a0 + (a1 - a0) * t;
                pts.Add(c + new Vector2(-MathF.Cos(a) * r * aspect * 0.9f, MathF.Sin(a) * r));
                hw.Add(W(0.03f) * MathF.Pow(MathF.Sin(t * MathF.PI), 1.4f));
            }
            ink.Stroke(pts, hw);
            // An inner, thinner arc.
            for (var i = 0; i < pts.Count; i++)
            {
                pts[i] = c + (pts[i] - c) * 0.86f;
                hw[i] = MathF.Max(hw[i] * 0.25f, 0);
            }
            ink.Stroke(pts, hw);
            var thorns = rng.Int(3, 6);
            for (var i = 0; i < thorns; i++)
            {
                var t = (i + 1) / (float)(thorns + 1);
                var a = a0 + (a1 - a0) * t;
                var p = c + new Vector2(-MathF.Cos(a) * r * aspect * 0.9f, MathF.Sin(a) * r);
                var outward = Vector2.Normalize(p - c);
                Thorn(p, outward + new Vector2(0, rng.Range(-0.5f, 0.5f)), rng.Range(0.1f, 0.25f), W(0.008f), 0.15f, false);
            }
            if (rng.Chance(0.6f))
                Sparkle(c + new Vector2(aspect * 0.05f, rng.Range(-0.2f, 0.2f)), rng.Range(0.18f, 0.3f), false);
            else
                Orb(c + new Vector2(0, rng.Range(-0.2f, 0.2f)), rng.Range(0.12f, 0.2f), false);
            if (rng.Chance(0.5f))
                Chain(c + new Vector2(-aspect * 0.1f, 0.3f), rng.Range(0.25f, 0.5f), false);
        }

        /// <summary>A star sigil: radial spikes, blades and curls around a middle, 4, 6 or 8 ways.</summary>
        public void Star()
        {
            symmetric = false;
            var ways = new[] { 4, 6, 8 }[rng.Int(0, 2)];
            var start = rng.Chance(0.5f) ? -MathF.PI / 2 : -MathF.PI / 2 + MathF.PI / ways;
            var longR = rng.Range(0.8f, 0.97f);
            var motif = rng.Int(0, 2);
            for (var i = 0; i < ways; i++)
            {
                var a = start + i * MathF.PI * 2 / ways;
                var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
                var side = new Vector2(-dir.Y, dir.X);
                var len = (i % 2 == 0 ? longR : longR * rng.Range(0.45f, 0.7f));
                Line(Vector2.Zero, dir * len, W(0.009f), 0, false);
                switch (motif)
                {
                    case 0:
                        Blade(dir * 0.12f, dir * 0.25f + side * 0.12f, dir * 0.45f + side * 0.18f, dir * len * 0.7f + side * 0.08f, W(0.012f), false);
                        break;
                    case 1:
                        Thorn(dir * len * 0.5f, side + dir * 0.5f, len * 0.2f, W(0.007f), 0.1f, false);
                        Thorn(dir * len * 0.5f, -side + dir * 0.5f, len * 0.2f, W(0.007f), -0.1f, false);
                        break;
                    default:
                        Curl(dir * len * 0.45f + side * len * 0.12f, len * 0.12f, a, true, W(0.005f), false);
                        break;
                }
            }
            if (rng.Chance(0.6f))
                ink.Ring(Vector2.Zero, rng.Range(0.18f, 0.32f), hair * 1.4f);
            ink.Dot(Vector2.Zero, W(0.016f));
            if (rng.Chance(0.5f))
                Sparkle(Vector2.Zero, rng.Range(0.25f, 0.4f), false);
        }

        /// <summary>A flowing corner piece: a main curve with branches, sparkles where they meet, and hanging chains.</summary>
        public void Flow()
        {
            symmetric = false;
            var flip = rng.Chance(0.5f) ? -1f : 1f;
            Vector2 F(float x, float y) => new(x * flip * aspect, y);
            var a = F(-0.75f, -0.75f);
            var b = F(0.1f, rng.Range(-1f, -0.7f));
            var c = F(0.75f, rng.Range(-0.6f, -0.2f));
            var d = F(rng.Range(0.3f, 0.7f), rng.Range(0.4f, 0.9f));
            ThornyCurve(a, b, c, d, W(0.007f), rng.Int(4, 7), false);
            var branches = rng.Int(2, 4);
            for (var i = 0; i < branches; i++)
            {
                var t = rng.Range(0.2f, 0.85f);
                var p = Bezier(a, b, c, d, t);
                var tan = BezierTangent(a, b, c, d, t);
                var side = new Vector2(-tan.Y, tan.X) * (rng.Chance(0.5f) ? 1 : -1);
                var len = rng.Range(0.25f, 0.5f);
                // Branch towards the inside when the other way would leave the picture.
                var reach = p + side * len;
                if (MathF.Abs(reach.X) > aspect * 0.8f || MathF.Abs(reach.Y) > 0.9f)
                    side = -side;
                if (rng.Chance(0.5f))
                    Curl(p + side * len * 0.6f, len * 0.35f, rng.Range(0, 6.28f), rng.Chance(0.5f), W(0.006f), false);
                else
                    Blade(p, p + side * len * 0.3f + tan * 0.05f, p + side * len * 0.7f + tan * 0.1f, p + side * len + tan * rng.Range(-0.15f, 0.15f), W(0.013f), false);
                if (rng.Chance(0.6f))
                    Sparkle(p, rng.Range(0.1f, 0.18f), false);
            }
            var chains = rng.Int(0, 2);
            for (var i = 0; i < chains; i++)
            {
                var p = Bezier(a, b, c, d, rng.Range(0.05f, 0.3f));
                Chain(p, rng.Range(0.3f, 0.9f - MathF.Max(0, p.Y)), false);
            }
            Thorn(a, a - BezierTangent(a, b, c, d, 0) * 0.1f, 0.12f, W(0.007f), 0, false);
        }

        /// <summary>A vine: a long S-curve with thorns, curls and a pointed end, for an arm or a leg.</summary>
        public void Vine()
        {
            symmetric = false;
            var sway = aspect * rng.Range(0.5f, 0.85f) * (rng.Chance(0.5f) ? 1 : -1);
            var a = new Vector2(-sway * 0.3f, -0.97f);
            var b = new Vector2(sway, -0.4f);
            var c = new Vector2(-sway, 0.4f);
            var d = new Vector2(sway * 0.3f, 0.97f);
            ThornyCurve(a, b, c, d, W(0.008f), rng.Int(5, 9), false);
            var extras = rng.Int(2, 4);
            for (var i = 0; i < extras; i++)
            {
                var t = rng.Range(0.15f, 0.85f);
                var p = Bezier(a, b, c, d, t);
                var tan = BezierTangent(a, b, c, d, t);
                var side = new Vector2(-tan.Y, tan.X) * (p.X > 0 ? -1 : 1);
                if (rng.Chance(0.5f))
                    Curl(p + side * 0.14f, rng.Range(0.07f, 0.12f), rng.Range(0, 6.28f), rng.Chance(0.5f), W(0.005f), false);
                else
                    Blade(p, p + side * 0.08f + tan * 0.05f, p + side * 0.2f + tan * 0.12f, p + side * rng.Range(0.25f, 0.4f) + tan * 0.2f, W(0.012f), false);
            }
            if (rng.Chance(0.6f))
                Sparkle(Bezier(a, b, c, d, rng.Range(0.3f, 0.7f)), rng.Range(0.1f, 0.16f), false);
            if (rng.Chance(0.35f))
                Orb(Bezier(a, b, c, d, rng.Range(0.2f, 0.8f)) + new Vector2(sway * 0.2f, 0), rng.Range(0.05f, 0.08f), false);
        }
    }
}
