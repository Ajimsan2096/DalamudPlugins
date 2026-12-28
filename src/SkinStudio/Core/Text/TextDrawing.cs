using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <param name="Size">How much the picture takes, in sizes of the letters: with it, a text that changes keeps their size on the skin.</param>
public sealed record TextPicture(RgbaImage Image, Vector2 Size);

/// <summary>Paints a text and its effects as a picture with a transparent background.</summary>
public static class TextDrawing
{
    /// <summary>A lone letter is not drawn larger than this.</summary>
    private const float MostPerEm = 1400f;
    private const float Hundredth = 0.01f;

    /// <param name="side">The longest side of the picture, in pixels.</param>
    /// <param name="height">For relief or shine: white letters.</param>
    /// <param name="perEm">The size of the letters in pixels, while they fit.</param>
    public static TextPicture? Draw(TextStyle style, TextFonts fonts, int side, bool height = false, CancellationToken ct = default, float perEm = MostPerEm)
    {
        style = style.Repaired();
        var shape = TextLayout.Build(style, fonts, ct);
        return shape.Empty ? null : Paint(shape, style, side, height, perEm, ct);
    }

    /// <summary>How far the effects go out of the letters, in sizes of them.</summary>
    public static float Reach(TextStyle style)
    {
        var l = style.Look;
        float Line(TextStroke s) => s.On ? s.Size * (s.Place == StrokePlace.Outside ? 1f : s.Place == StrokePlace.Centre ? 0.5f : 0f) : 0f;
        var reach = MathF.Max(Line(l.Stroke), Line(l.Stroke2));
        if (l.Shadow.On)
            reach = MathF.Max(reach, l.Shadow.Distance + l.Shadow.Size * 1.8f);
        if (l.Glow.On)
            reach = MathF.Max(reach, l.Glow.Size * 1.8f);
        if (l.Bevel is { On: true, Kind: BevelKind.Outside })
            reach = MathF.Max(reach, l.Bevel.Size + l.Bevel.Soften);
        if (l.Wear.On)
            reach += l.Wear.Rough * 3f;
        return (reach + MathF.Max(0, style.Embolden)) * Hundredth;
    }

    private static TextPicture Paint(TextShape shape, TextStyle style, int side, bool height, float most, CancellationToken ct)
    {
        var look = height ? style.Look.AsHeight() : style.Look;
        var pad = Reach(style with { Look = look }) + 0.02f;
        // As far on both sides of the middle, so the text stays where it is when what sticks out changes. A warp has no such middle.
        Vector2 centre, half;
        if (new TextWarper(style, shape.Min, shape.Max).Active)
        {
            centre = (shape.InkMin + shape.InkMax) / 2;
            half = (shape.InkMax - shape.InkMin) / 2;
        }
        else
        {
            centre = (shape.Min + shape.Max) / 2;
            half = Vector2.Max(centre - shape.InkMin, shape.InkMax - centre);
        }
        half += new Vector2(pad);
        var perEm = MathF.Min(most, (side - 2) / (MathF.Max(half.X, half.Y) * 2));
        int w = Math.Clamp((int)MathF.Ceiling(half.X * 2 * perEm) + 2, 4, side), h = Math.Clamp((int)MathF.Ceiling(half.Y * 2 * perEm) + 2, 4, side);
        var toPicture = Matrix3x2.CreateTranslation(-centre) * Matrix3x2.CreateScale(perEm) * Matrix3x2.CreateTranslation(w / 2f, h / 2f);
        var outlines = new System.Collections.Generic.List<Vector2[]>(shape.Outlines.Count);
        foreach (var o in shape.Outlines)
            outlines.Add(Array.ConvertAll(o, p => Vector2.Transform(p, toPicture)));

        var px = perEm * Hundredth;
        var cover = TextRaster.Cover(outlines, w, h, ct);
        float[]? far = null;
        float[] Far() => far ??= TextRaster.Distance(cover, w, h, ct);
        if (MathF.Abs(style.Embolden) > 0.01f || look.Wear is { On: true, Rough: > 0 })
        {
            Reshape(cover, Far(), w, h, style.Embolden * px, look.Wear, px);
            far = null;
        }
        Sharpen(cover, style.Edge);
        ct.ThrowIfCancellationRequested();

        var canvas = new Canvas(w, h);
        if (look.Shadow.On)
            canvas.Flat(Cast(cover, Far, w, h, look.Shadow, px, ct), look.Shadow.Colour, look.Shadow.Opacity, ct);
        if (look.Glow is { On: true, Size: > 0 } glow)
        {
            var light = Grow(cover, Far, glow.Size * glow.Spread * px);
            TextRaster.Blur(light, w, h, glow.Size * (1 - glow.Spread * 0.7f) * px, ct);
            Parallel.For(0, light.Length, Work.Quick(), i => light[i] = MathF.Min(1, light[i] * 1.6f));
            canvas.Flat(light, glow.Colour, glow.Opacity, ct);
        }
        if (look.Stroke2.On)
            canvas.Flat(Band(cover, Far(), look.Stroke2, px), look.Stroke2.Colour, look.Stroke2.Opacity, ct);
        if (look.Stroke is { On: true, Place: StrokePlace.Outside })
            canvas.Flat(Band(cover, Far(), look.Stroke, px), look.Stroke.Colour, look.Stroke.Opacity, ct);

        if (look.Fill is { Kind: not FillKind.None, Opacity: > 0 })
        {
            var ink = new Ink(look.Fill, shape, toPicture, perEm, style.Flow != TextFlow.Horizontal);
            canvas.Over(cover, look.Fill.Opacity, ink.At, ct);
        }
        if (look.InnerGlow is { On: true, Size: > 0 } inner)
        {
            var distance = Far();
            var size = inner.Size * px;
            canvas.Within(cover, i => Math.Clamp(1 - (-distance[i] - size * inner.Spread) / MathF.Max(0.5f, size * (1.02f - inner.Spread)), 0, 1) is var v ? v * v : 0, inner.Colour, inner.Opacity, ct);
        }
        if (look.InnerShadow.On)
        {
            var shade = new float[cover.Length];
            Parallel.For(0, shade.Length, Work.Quick(), i => shade[i] = 1 - cover[i]);
            var (dx, dy) = Away(look.InnerShadow, px);
            var moved = Moved(shade, w, h, dx, dy, 1f);
            TextRaster.Blur(moved, w, h, look.InnerShadow.Size * px, ct);
            var choke = 1f / MathF.Max(0.05f, 1 - look.InnerShadow.Spread * 0.95f);
            canvas.Within(cover, i => MathF.Min(1, moved[i] * choke), look.InnerShadow.Colour, look.InnerShadow.Opacity, ct);
        }
        if (look.Bevel.On)
            Bevel(canvas, cover, Far(), w, h, look.Bevel, px, ct);
        if (look.Stroke is { On: true, Place: not StrokePlace.Outside })
            canvas.Flat(Band(cover, Far(), look.Stroke, px), look.Stroke.Colour, look.Stroke.Opacity, ct);
        if (look.Wear is { On: true, Missing: > 0 })
            canvas.Wear(look.Wear, px, ct);
        return new TextPicture(canvas.Image(), new Vector2(w, h) / perEm);
    }

    // ---------------------------------------------------------------- shapes

    private static void Reshape(float[] cover, float[] far, int w, int h, float grow, TextWear wear, float px)
    {
        var rough = wear.On ? wear.Rough * 2.2f * px : 0f;
        var grain = 1f / MathF.Max(0.5f, (0.6f + wear.Grain * 5f) * px);
        Parallel.For(0, h, Work.Quick(), y =>
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var d = far[i] - grow;
                if (rough > 0 && MathF.Abs(d) < rough * 2 + 1)
                    d += rough * (1.4f * TextRaster.Noise(x * grain, y * grain, wear.Seed) + 0.6f * TextRaster.Noise(x * grain * 2.7f, y * grain * 2.7f, wear.Seed + 7) - 1f) * 1.6f;
                cover[i] = Math.Clamp(0.5f - d, 0, 1);
            }
        });
    }

    private static void Sharpen(float[] cover, TextEdge edge)
    {
        if (edge == TextEdge.Smooth)
            return;
        Parallel.For(0, cover.Length, Work.Quick(), i =>
        {
            var a = cover[i];
            if (a is <= 0 or >= 1)
                return;
            cover[i] = edge switch
            {
                TextEdge.Crisp => Math.Clamp((a - 0.5f) * 1.7f + 0.5f, 0, 1),
                TextEdge.Strong => MathF.Min(1, a * 1.6f),
                _ => a >= 0.5f ? 1 : 0,
            };
        });
    }

    private static float[] Grow(float[] cover, Func<float[]> far, float by)
    {
        if (by < 0.05f)
            return (float[])cover.Clone();
        var distance = far();
        var made = new float[cover.Length];
        Parallel.For(0, made.Length, Work.Quick(), i => made[i] = Math.Clamp(0.5f + by - distance[i], 0, 1));
        return made;
    }

    private static float[] Band(float[] cover, float[] far, TextStroke stroke, float px)
    {
        var size = stroke.Size * px;
        var (from, to) = stroke.Place switch { StrokePlace.Outside => (0f, size), StrokePlace.Inside => (-size, 0f), _ => (-size / 2, size / 2) };
        var made = new float[cover.Length];
        // One outside goes on under the letters: with the fill over it, no thread of skin shows between both.
        Parallel.For(0, made.Length, Work.Quick(), i => made[i] = Math.Clamp(0.5f + to - far[i], 0, 1) *
                                                    (stroke.Place == StrokePlace.Outside ? 1 - Math.Clamp(-far[i] - 0.5f, 0, 1) : Math.Clamp(0.5f + far[i] - from, 0, 1)) *
                                                    (stroke.Place == StrokePlace.Inside ? MathF.Min(1, cover[i] * 2) : 1));
        return made;
    }

    private static (float X, float Y) Away(TextShadow s, float px)
    {
        var a = s.Angle * MathF.PI / 180;
        return (-MathF.Cos(a) * s.Distance * px, MathF.Sin(a) * s.Distance * px);
    }

    private static float[] Cast(float[] cover, Func<float[]> far, int w, int h, TextShadow s, float px, CancellationToken ct)
    {
        var (dx, dy) = Away(s, px);
        var made = Moved(Grow(cover, far, s.Size * s.Spread * px), w, h, dx, dy, 0f);
        TextRaster.Blur(made, w, h, s.Size * (1 - s.Spread * 0.8f) * px, ct);
        return made;
    }

    private static float[] Moved(float[] map, int w, int h, float dx, float dy, float outside)
    {
        var made = new float[map.Length];
        int ix = (int)MathF.Floor(dx), iy = (int)MathF.Floor(dy);
        float tx = dx - ix, ty = dy - iy;
        float At(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? outside : map[y * w + x];
        Parallel.For(0, h, Work.Quick(), y =>
        {
            for (var x = 0; x < w; x++)
            {
                int sx = x - ix, sy = y - iy;
                made[y * w + x] = (At(sx, sy) * (1 - tx) + At(sx - 1, sy) * tx) * (1 - ty) + (At(sx, sy - 1) * (1 - tx) + At(sx - 1, sy - 1) * tx) * ty;
            }
        });
        return made;
    }

    private static void Bevel(Canvas canvas, float[] cover, float[] far, int w, int h, TextBevel b, float px, CancellationToken ct)
    {
        var size = MathF.Max(1f, b.Size * px);
        var outside = b.Kind == BevelKind.Outside;
        var heights = new float[far.Length];
        Parallel.For(0, heights.Length, Work.Quick(), i =>
        {
            var t = Math.Clamp((outside ? size - far[i] : -far[i]) / size, 0, 1);
            // Round at the top: a chisel's flat edge shows every step of the outline.
            heights[i] = MathF.Sin(t * MathF.PI / 2) * size;
        });
        TextRaster.Blur(heights, w, h, MathF.Max(0.7f, b.Soften * px), ct);
        var (sin, cos) = MathF.SinCos(b.Angle * MathF.PI / 180);
        var (up, flat) = MathF.SinCos(b.Altitude * MathF.PI / 180);
        var light = new Vector3(cos * flat, -sin * flat, up);
        var depth = b.Depth * (b.Kind == BevelKind.Engraved ? -1 : 1);
        float At(int x, int y) => heights[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];
        var lit = new float[heights.Length];
        Parallel.For(0, h, Work.Quick(), y =>
        {
            for (var x = 0; x < w; x++)
            {
                float gx = (At(x + 1, y) - At(x - 1, y)) * 0.5f * depth, gy = (At(x, y + 1) - At(x, y - 1)) * 0.5f * depth;
                lit[y * w + x] = Vector3.Dot(Vector3.Normalize(new Vector3(-gx, -gy, 1)), light) - up;
            }
        });
        var bright = MathF.Max(0.15f, 1 - up);
        var dark = MathF.Max(0.15f, up + flat * 0.7f);
        float Where(int i) => outside ? Math.Clamp(0.5f + size - far[i], 0, 1) : 1f;
        void Paint(Func<int, float> amount, Vector3 colour, float opacity)
        {
            if (!outside)
            {
                canvas.Within(cover, amount, colour, opacity, ct);
                return;
            }
            var map = new float[cover.Length];
            Parallel.For(0, map.Length, Work.Quick(), i => map[i] = amount(i) * Where(i));
            canvas.Flat(map, colour, opacity, ct);
        }
        Paint(i => Math.Clamp(-lit[i] / dark, 0, 1), b.Dark, b.DarkOpacity);
        Paint(i => Math.Clamp(lit[i] / bright, 0, 1), b.Light, b.LightOpacity);
    }

    // ---------------------------------------------------------------- colour

    /// <summary>The colour of the letters at each pixel.</summary>
    private sealed class Ink
    {
        private readonly TextFill fill;
        private readonly TextShape shape;
        private readonly Matrix3x2 toText;
        private readonly Vector2 centre, half, along;
        private readonly float length;
        private readonly bool columns;

        public Ink(TextFill fill, TextShape shape, Matrix3x2 toPicture, float perEm, bool columns)
        {
            this.fill = fill;
            this.shape = shape;
            this.columns = columns;
            Matrix3x2.Invert(toPicture, out toText);
            centre = (shape.InkMin + shape.InkMax) / 2;
            half = Vector2.Max((shape.InkMax - shape.InkMin) / 2, new Vector2(1e-3f));
            if (fill.PerLine)
                half = columns ? half with { X = 0.5f } : half with { Y = 0.5f };
            var (sin, cos) = MathF.SinCos(fill.Angle * MathF.PI / 180);
            along = new Vector2(cos, sin);
            length = MathF.Max(1e-3f, (MathF.Abs(cos) * half.X + MathF.Abs(sin) * half.Y) * fill.Scale);
        }

        public Vector3 At(int x, int y)
        {
            if (fill.Kind == FillKind.Solid)
                return fill.Colour;
            var d = Vector2.Transform(new Vector2(x + 0.5f, y + 0.5f), toText) - centre;
            if (fill.PerLine && shape.Lines.Count > 1)
            {
                var side = columns ? d.X + centre.X : d.Y + centre.Y;
                var near = shape.Lines[0];
                foreach (var l in shape.Lines)
                    if (MathF.Abs(l - side) < MathF.Abs(near - side))
                        near = l;
                d = columns ? d with { X = side - near } : d with { Y = side - near };
            }
            var t = fill.Kind == FillKind.Radial ? (d / half).Length() / MathF.Sqrt(2) / fill.Scale : Vector2.Dot(d, along) / length / 2 + 0.5f;
            t = Math.Clamp(t, 0, 1);
            if (!fill.HasMiddle)
                return Vector3.Lerp(fill.Colour, fill.End, t);
            return t < fill.MiddleAt ? Vector3.Lerp(fill.Colour, fill.Middle, t / fill.MiddleAt) : Vector3.Lerp(fill.Middle, fill.End, (t - fill.MiddleAt) / (1 - fill.MiddleAt));
        }
    }

    /// <summary>The picture while it is painted, with its colours multiplied by their alpha.</summary>
    private sealed class Canvas
    {
        private readonly int w, h;
        private readonly Vector4[] pixels;

        public Canvas(int w, int h)
        {
            (this.w, this.h) = (w, h);
            pixels = new Vector4[w * h];
        }

        public void Flat(float[] cover, Vector3 colour, float opacity, CancellationToken ct) => Over(cover, opacity, (_, _) => colour, ct);

        public void Over(float[] cover, float opacity, Func<int, int, Vector3> colour, CancellationToken ct) =>
            Parallel.For(0, h, Work.Quick(ct), y =>
            {
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    var a = cover[i] * opacity;
                    if (a > 0)
                        pixels[i] = pixels[i] * (1 - a) + new Vector4(colour(x, y) * a, a);
                }
            });

        /// <summary>Changes the colour of the letters without making them larger or more solid.</summary>
        public void Within(float[] cover, Func<int, float> amount, Vector3 colour, float opacity, CancellationToken ct) =>
            Parallel.For(0, h, Work.Quick(ct), y =>
            {
                for (var i = y * w; i < (y + 1) * w; i++)
                {
                    if (cover[i] <= 0)
                        continue;
                    var a = amount(i) * opacity * cover[i];
                    // Letters with no fill still show it.
                    pixels[i] = pixels[i] * (1 - a) + new Vector4(colour * a, a);
                }
            });

        public void Wear(TextWear wear, float px, CancellationToken ct)
        {
            var scale = 1f / MathF.Max(0.5f, (1f + wear.Grain * 14f) * px);
            Parallel.For(0, h, Work.Quick(ct), y =>
            {
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    if (pixels[i].W <= 0)
                        continue;
                    var n = 0.5f * TextRaster.Noise(x * scale, y * scale, wear.Seed + 31) + 0.3f * TextRaster.Noise(x * scale * 2.9f, y * scale * 2.9f, wear.Seed + 53) + 0.2f * TextRaster.Noise(x * scale * 8.3f, y * scale * 8.3f, wear.Seed + 71);
                    // The three together stay mostly between 0.2 and 0.8.
                    var gone = 0.2f + wear.Missing * 0.6f;
                    pixels[i] *= Math.Clamp((n - gone) * 9 + 0.5f, 0, 1);
                }
            });
        }

        public RgbaImage Image()
        {
            var made = new byte[w * h * 4];
            Parallel.For(0, h, Work.Quick(), y =>
            {
                for (var i = y * w; i < (y + 1) * w; i++)
                {
                    var p = pixels[i];
                    if (p.W <= 0.001f)
                        continue;
                    var o = i * 4;
                    made[o] = Byte(p.X / p.W);
                    made[o + 1] = Byte(p.Y / p.W);
                    made[o + 2] = Byte(p.Z / p.W);
                    made[o + 3] = Byte(p.W);
                }
            });
            return new RgbaImage { Width = w, Height = h, Pixels = made };
        }

        private static byte Byte(float v) => (byte)Math.Clamp((int)(v * 255 + 0.5f), 0, 255);
    }
}
