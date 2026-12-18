using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>
/// Wet skin: the mask values it paints, and patterns repeated over the body in 3D, checked on two made-up bodies, a
/// male and a female one, of different shapes and with different UV layouts (islands moved, turned and flipped,
/// seams elsewhere), the way TBSE and a female body differ.
/// </summary>
public static class WetTests
{
    private const int Tex = 1024;

    // ------------------------------------------------------------------ made-up bodies

    /// <summary>Where a part's skin goes on the texture: a rectangle, maybe turned a quarter and/or flipped.</summary>
    private readonly record struct Island(float U, float V, float W, float H, bool Turned, bool Flipped);

    /// <summary>
    /// A part of the body turned on a lathe: rings around a vertical axis from <paramref name="top"/> down to
    /// <paramref name="bottom"/>, radius from <paramref name="radius"/> (0 = top … 1 = bottom, and the angle, 0 = front
    /// (+z)), with a UV seam at <paramref name="seam"/> (radians).
    /// </summary>
    private static BakeSurface Lathe(Vector3 axis, float top, float bottom, Func<float, float, float> radius, float depth, float seam, Island isl,
                                     int rings = 40, int around = 48)
    {
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        for (var r = 0; r <= rings; r++)
        {
            var b = r / (float)rings;
            var y = top + (bottom - top) * b;
            for (var a = 0; a <= around; a++)
            {
                var k = a / (float)around;
                var th = seam + k * MathF.Tau;
                var rad = radius(b, th);
                pos.Add(new Vector3(axis.X + rad * MathF.Sin(th), y, axis.Z + rad * depth * MathF.Cos(th)));
                var (s, t) = (isl.Flipped ? 1 - k : k, b);
                uv.Add(isl.Turned ? new Vector2(isl.U + t * isl.W, isl.V + (1 - s) * isl.H) : new Vector2(isl.U + s * isl.W, isl.V + t * isl.H));
            }
        }
        var idx = new List<int>();
        for (var r = 0; r < rings; r++)
            for (var a = 0; a < around; a++)
            {
                int i0 = r * (around + 1) + a, i1 = i0 + 1, i2 = i0 + around + 1, i3 = i2 + 1;
                foreach (var (p, q, w) in new[] { (i0, i2, i1), (i1, i2, i3) })
                {
                    // Facing out of the part.
                    var n = Vector3.Cross(pos[q] - pos[p], pos[w] - pos[p]);
                    var c = (pos[p] + pos[q] + pos[w]) / 3;
                    var outward = new Vector3(c.X - axis.X, 0, c.Z - axis.Z);
                    if (Vector3.Dot(n, outward) < 0)
                        idx.AddRange(new[] { p, w, q });
                    else
                        idx.AddRange(new[] { p, q, w });
                }
            }
        // Smooth normals, shared across the seam (vertices at the same place).
        var acc = new Dictionary<(int, int, int), Vector3>();
        static (int, int, int) Key(Vector3 v) => ((int)MathF.Round(v.X * 1e4f), (int)MathF.Round(v.Y * 1e4f), (int)MathF.Round(v.Z * 1e4f));
        for (var i = 0; i < idx.Count; i += 3)
        {
            var n = Vector3.Cross(pos[idx[i + 1]] - pos[idx[i]], pos[idx[i + 2]] - pos[idx[i]]);
            for (var j = 0; j < 3; j++)
            {
                var key = Key(pos[idx[i + j]]);
                acc[key] = acc.GetValueOrDefault(key) + n;
            }
        }
        var nrm = pos.Select(p => acc.TryGetValue(Key(p), out var n) && n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitZ).ToArray();
        return new BakeSurface { Positions = pos.ToArray(), Normals = nrm, Uvs = uv.ToArray(), Indices = idx.ToArray() };
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    private static float Bump(float x, float c, float w) => MathF.Exp(-(x - c) * (x - c) / (w * w));

    /// <summary>
    /// A male body: broad shoulders and chest, straight waist; islands upright, seams at the back. With
    /// <paramref name="otherLayout"/> the same body (same vertices) with its islands moved, turned and flipped.
    /// </summary>
    public static List<BakeSurface> Male(bool otherLayout = false)
    {
        var lay = otherLayout ? FemaleLayout : MaleLayout;
        return new List<BakeSurface>
        {
            Lathe(new Vector3(0, 0, 0), 1.52f, 0.98f, (b, _) => Lerp(0.19f, 0.15f, b), 0.62f, MathF.PI, lay[0]),
            Lathe(new Vector3(-0.09f, 0, 0), 0.98f, 0.06f, (b, _) => Lerp(0.085f, 0.045f, b), 1f, MathF.PI, lay[1]),
            Lathe(new Vector3(0.09f, 0, 0), 0.98f, 0.06f, (b, _) => Lerp(0.085f, 0.045f, b), 1f, MathF.PI, lay[2]),
            Lathe(new Vector3(-0.26f, 0, 0), 1.45f, 0.86f, (b, _) => Lerp(0.05f, 0.032f, b), 1f, MathF.PI, lay[3]),
            Lathe(new Vector3(0.26f, 0, 0), 1.45f, 0.86f, (b, _) => Lerp(0.05f, 0.032f, b), 1f, MathF.PI, lay[4]),
        };
    }

    /// <summary>
    /// A female body: narrow waist, wide hips, a bust and fuller thighs; islands turned and flipped, seams on the sides.
    /// </summary>
    public static List<BakeSurface> Female()
    {
        var lay = FemaleLayout;
        // Torso: bust in front (around the angle 0) high up, narrow waist, wide hips.
        float Torso(float b, float th) => (Lerp(0.15f, 0.17f, b) - 0.04f * Bump(b, 0.55f, 0.18f) + 0.03f * Bump(b, 0.95f, 0.15f))
                                           * (1 + 0.35f * Bump(b, 0.22f, 0.12f) * MathF.Max(0, MathF.Cos(th)) * MathF.Abs(MathF.Sin(2 * th) + 0.6f) / 1.6f);
        float Thigh(float b, float _) => Lerp(0.098f, 0.04f, MathF.Pow(b, 0.8f));
        return new List<BakeSurface>
        {
            Lathe(new Vector3(0, 0, 0), 1.46f, 0.92f, Torso, 0.68f, MathF.PI / 2, lay[0]),
            Lathe(new Vector3(-0.1f, 0, 0), 0.92f, 0.05f, Thigh, 1f, -MathF.PI / 2, lay[1]),
            Lathe(new Vector3(0.1f, 0, 0), 0.92f, 0.05f, Thigh, 1f, MathF.PI / 2, lay[2]),
            Lathe(new Vector3(-0.23f, 0, 0), 1.38f, 0.84f, (b, _) => Lerp(0.04f, 0.028f, b), 1f, 0.3f, lay[3]),
            Lathe(new Vector3(0.23f, 0, 0), 1.38f, 0.84f, (b, _) => Lerp(0.04f, 0.028f, b), 1f, -0.3f, lay[4]),
        };
    }

    private static readonly Island[] MaleLayout =
    {
        new(0.02f, 0.02f, 0.62f, 0.30f, false, false),
        new(0.02f, 0.36f, 0.30f, 0.60f, false, false),
        new(0.34f, 0.36f, 0.30f, 0.60f, false, false),
        new(0.68f, 0.02f, 0.14f, 0.45f, false, false),
        new(0.84f, 0.02f, 0.14f, 0.45f, false, false),
    };

    private static readonly Island[] FemaleLayout =
    {
        new(0.40f, 0.62f, 0.58f, 0.36f, true, true),
        new(0.02f, 0.02f, 0.62f, 0.28f, true, false),
        new(0.02f, 0.32f, 0.62f, 0.28f, true, true),
        new(0.68f, 0.05f, 0.30f, 0.12f, true, false),
        new(0.68f, 0.20f, 0.30f, 0.12f, true, true),
    };

    // ------------------------------------------------------------------ pictures

    /// <summary>Grey picture whose lightness is <paramref name="f"/>(s, t), s and t in 0–1.</summary>
    private static RgbaImage Picture(int w, int h, Func<float, float, float> f)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var v = (byte)Math.Clamp((int)MathF.Round(f((x + 0.5f) / w, (y + 0.5f) / h) * 255), 0, 255);
                var o = (y * w + x) * 4;
                px[o] = px[o + 1] = px[o + 2] = v;
                px[o + 3] = 255;
            }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    /// <summary>The skin of a TBSE body's mask texture, as in the Drenched kit, with some alpha.</summary>
    private static RgbaImage BaseMask(int size = Tex) => Builders.Solid(size, size, 168, 111, 153, 77);

    private static Layer Wet(RgbaImage picture, bool tiled, float size = 0.33f) => new()
    {
        Image = picture, Kind = LayerKind.Mask, Paint = MaskPaint.Wet, GroupKey = "g", Center = new Vector2(0.5f), Size = Vector2.One,
        Tiled = tiled, TileSize = size,
    };

    /// <summary>The baked texture at a texture coordinate (bilinear), one channel, 0–1.</summary>
    private static float At(RgbaImage img, Vector2 uv, int channel)
    {
        float fx = uv.X * img.Width - 0.5f, fy = uv.Y * img.Height - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        float P(int x, int y) => img.Pixels[(Math.Clamp(y, 0, img.Height - 1) * img.Width + Math.Clamp(x, 0, img.Width - 1)) * 4 + channel] / 255f;
        return Lerp(Lerp(P(x0, y0), P(x0 + 1, y0), tx), Lerp(P(x0, y0 + 1), P(x0 + 1, y0 + 1), tx), ty);
    }

    /// <summary>Points well inside triangles of a body (away from island borders), with their UV under each layout.</summary>
    private static List<(Vector3 Pos, Vector2 UvA, Vector2 UvB, int Surface)> Points(List<BakeSurface> a, List<BakeSurface> b, int count, int seed)
    {
        var rng = new Random(seed);
        var list = new List<(Vector3, Vector2, Vector2, int)>();
        while (list.Count < count)
        {
            var s = rng.Next(a.Count);
            var tri = rng.Next(a[s].Indices.Length / 3) * 3;
            float w0 = 0.2f + 0.6f * (float)rng.NextDouble(), w1 = (1 - w0) * (0.2f + 0.6f * (float)rng.NextDouble()), w2 = 1 - w0 - w1;
            int i0 = a[s].Indices[tri], i1 = a[s].Indices[tri + 1], i2 = a[s].Indices[tri + 2];
            var p = a[s].Positions[i0] * w0 + a[s].Positions[i1] * w1 + a[s].Positions[i2] * w2;
            var ua = a[s].Uvs[i0] * w0 + a[s].Uvs[i1] * w1 + a[s].Uvs[i2] * w2;
            var ub = b[s].Uvs[i0] * w0 + b[s].Uvs[i1] * w1 + b[s].Uvs[i2] * w2;
            list.Add((p, ua, ub, s));
        }
        return list;
    }

    // ------------------------------------------------------------------ tests

    public static void Run()
    {
        Check(new Layer().WetGloss == WetSkin.DefaultGloss && (int)MathF.Round(WetSkin.TargetFor(WetSkin.DefaultGloss).Roughness * 255) == 38,
              "wet gloss: wet layers use [SB] Wet Skin's roughness (38)");
        Check(WetSkin.TargetFor(1f).Roughness == 0 && WetSkin.TargetFor(0f).Roughness == WetSkin.MaxRoughness, "wet gloss: 1 is a mirror, 0 the roughest");
        var target = new[] { (byte)255, (byte)38, (byte)153 };
        var quad = new List<BakeSurface> { Builders.Quad() };

        // ---- the values of wet skin
        var full = Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { Wet(Builders.Solid(4, 4, 255, 255, 255), false) });
        var px = Builders.Px(full, 30, 30);
        Check(px.Take(3).SequenceEqual(target) && px[3] == 77, $"wet: fully wet is shine up, roughness down, blue and alpha kept (no black skin) ({string.Join(",", px)})");
        var darkLayer = Wet(Builders.Solid(4, 4, 255, 255, 255), false);
        darkLayer.WetGloss = WetSkin.DrenchedGloss;
        darkLayer.WetDarken = 1f;
        px = Builders.Px(Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { darkLayer }), 30, 30);
        Check(px.SequenceEqual(new byte[] { 255, 0, 246, 77 }), $"wet: darkened at Drenched's gloss is Drenched's colour (255, 0, 246), alpha kept ({string.Join(",", px)})");
        darkLayer.WetDarken = 0.5f;
        px = Builders.Px(Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { darkLayer }), 30, 30);
        Check(Math.Abs(px[2] - (153 + 246) / 2f) <= 1, $"wet: half darkening is half way to Drenched's blue ({px[2]})");
        Check(WetSkin.DarkenFor(WetSkin.Find("v4")!) == 1f && WetSkin.DarkenFor(WetSkin.Find("uniform")!) == 0f && new Layer().WetDarken == 0f,
              "wet: Drenched's patterns darken as the mod does, even wetting and older layers do not");
        Check(SoftRenderer.Darkening(153) == 1f && SoftRenderer.Darkening(246) < 0.75f, "wet: the 3D view darkens skin painted towards Drenched's blue");
        var half = Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { Wet(Builders.Solid(4, 4, 128, 128, 128), false) });
        px = Builders.Px(half, 30, 30);
        var k = 128 / 255f;
        var want = new[] { 168 + (255 - 168) * k, 111 + (38 - 111) * k, 153 }.Select(v => (int)MathF.Round(v)).ToArray();
        Check(Math.Abs(px[0] - want[0]) <= 1 && Math.Abs(px[1] - want[1]) <= 1 && Math.Abs(px[2] - want[2]) <= 1,
              $"wet: half covered is half way, like Drenched's layer over the base ({px[0]},{px[1]},{px[2]} vs {string.Join(",", want)})");
        var dry = Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { Wet(Builders.Solid(4, 4, 0, 0, 0), false) });
        Check(Builders.Px(dry, 30, 30).SequenceEqual(new byte[] { 168, 111, 153, 77 }), "wet: black leaves the skin as it was");
        var weak = Wet(Builders.Solid(4, 4, 255, 255, 255), false);
        weak.Opacity = 0.5f;
        px = Builders.Px(Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { weak }), 30, 30);
        Check(Math.Abs(px[0] - 212) <= 1 && Math.Abs(px[1] - 75) <= 1, $"wet: opacity sets how wet ({px[0]},{px[1]})");

        // A pattern painted as made (flat, whole texture): each texel goes as far as its lightness, as the mod lays it.
        var gradient = Picture(64, 64, (s, _) => s);
        var flat = Baker.Bake(BaseMask(64), LayerKind.Mask, quad, new[] { Wet(gradient, false) });
        var worst = 0;
        for (var x = 1; x < 63; x++)
        {
            var c = gradient.Pixels[(10 * 64 + x) * 4] / 255f;
            var p = Builders.Px(flat, x, 10);
            worst = Math.Max(worst, Math.Abs(p[1] - (int)MathF.Round(111 + (38 - 111) * c)));
        }
        Check(worst <= 1, $"wet: a flat pattern paints each texel by its own coverage (worst {worst})");

        // ---- TBSE is told apart from other bodies
        Check(WetSkin.IsTbse("chara/human/c0101/obj/body/b0001/texture/c0101b0001_b_s.tex") && WetSkin.IsTbse("chara/human/c1301/obj/body/b0101/texture/c1301b0101_b_n.tex"),
              "wet: TBSE textures are recognised (Hyur, Au Ra Xaela)");
        Check(!WetSkin.IsTbse("chara/human/c0201/obj/body/b0001/texture/c0201b0001_base.tex") && !WetSkin.IsTbse("chara/human/c1801/obj/body/b0001/texture/c1801b0001_b_s.tex") &&
              !WetSkin.IsTbse(null), "wet: female and other bodies are not taken for TBSE");

        // ---- Bibo+ too, whatever folder a mod puts its textures in
        Check(WetSkin.LayoutOf("chara/bibo_mid_mask.tex") == WetSkin.BodyLayout.Bibo && WetSkin.LayoutOf("chara/bibo_xaela_norm.tex") == WetSkin.BodyLayout.Bibo &&
              WetSkin.LayoutOf(@"chara\nyaughty\bibo_viera_base.tex") == WetSkin.BodyLayout.Bibo,
              "wet: Bibo+ textures are recognised (Midlander, Au Ra Xaela, another folder)");
        Check(WetSkin.LayoutOf("chara/human/c0101/obj/body/b0001/texture/c0101b0001_b_s.tex") == WetSkin.BodyLayout.Tbse &&
              WetSkin.LayoutOf("chara/human/c0201/obj/body/b0001/texture/c0201b0001_base.tex") == WetSkin.BodyLayout.Other &&
              WetSkin.LayoutOf("chara/tre_trans_mid_mask.tex") == WetSkin.BodyLayout.Other && WetSkin.LayoutOf(null) == WetSkin.BodyLayout.Other,
              "wet: TBSE stays TBSE, and other bodies are neither");
        // Rue+ and YAB+ give Hrothgar one mask per fur pattern; Bibo+'s old NPC skins have their own names.
        Check(WetSkin.LayoutOf("chara/bibo_hroth_mask_v01.tex") == WetSkin.BodyLayout.Bibo && WetSkin.LayoutOf("chara/bibo_hroth_mask_v05.tex") == WetSkin.BodyLayout.Bibo &&
              WetSkin.LayoutOf("chara/bibo_old_raen_multi.tex") == WetSkin.BodyLayout.Bibo && WetSkin.LayoutOf("chara/bibo/undies_n.tex") == WetSkin.BodyLayout.Other &&
              WetSkin.LayoutOf("chara/bibopube_mask.tex") == WetSkin.BodyLayout.Other,
              "wet: Bibo+ textures with a fur pattern or an old NPC name are Bibo+, its underwear and pubic hair are not");
        Check(WetSkin.LayoutOfAny("chara/human/c1601/obj/body/b0001/texture/v01_c1601b0001_mask.tex", "chara/bibo_hroth_norm.tex") == WetSkin.BodyLayout.Bibo &&
              WetSkin.LayoutOfAny(null, "chara/human/c0101/obj/body/b0001/texture/c0101b0001_b_n.tex") == WetSkin.BodyLayout.Tbse &&
              WetSkin.LayoutOfAny(null, null) == WetSkin.BodyLayout.Other,
              "wet: a skin's layout comes from any of its textures that names one");

        // ---- which file each pattern is added as, for each body
        var v1 = WetSkin.Find("v1")!;
        var drips = WetSkin.Find("drips")!;
        var drops1 = WetSkin.Find("drops1")!;
        Check(WetSkin.Choose(v1, WetSkin.BodyLayout.Tbse, false) == ("mask_v1.png", false) && WetSkin.Choose(v1, WetSkin.BodyLayout.Bibo, false) == ("mask_bibo_v1.png", false) &&
              WetSkin.Choose(drops1, WetSkin.BodyLayout.Bibo, false) == ("normal_bibo_v1.png", false),
              "wet: as made, a TBSE body gets the TBSE texture and a Bibo+ body its own (shine and drops)");
        Check(WetSkin.Choose(v1, WetSkin.BodyLayout.Bibo, true) == ("tile_mask_v1.png", true) && WetSkin.Choose(v1, WetSkin.BodyLayout.Other, false) == ("tile_mask_v1.png", true),
              "wet: repeated (or on a body it was not painted for) a pattern is its piece in 3D");
        Check(WetSkin.Choose(drips, WetSkin.BodyLayout.Bibo, false) == null && WetSkin.Choose(drips, WetSkin.BodyLayout.Tbse, true) == null &&
              WetSkin.Choose(drips, WetSkin.BodyLayout.Tbse, false) == ("mask_drips.png", false),
              "wet: the TBSE-only drips are offered on TBSE only");

        // ---- patterns repeated in 3D, on a male and a female body
        RunTiled(target);
        RunTiledRelief();
        RunAssets();
    }

    private static void RunTiled(byte[] target)
    {
        var male = Male();
        var maleOther = Male(otherLayout: true);
        var female = Female();

        // Vertical stripes: the same all the way down the picture, changing across it (like streaks of water).
        var stripes = Picture(128, 256, (s, _) => 0.5f + 0.5f * MathF.Sin(s * MathF.Tau * 2));
        var white = Builders.Solid(8, 16, 255, 255, 255);

        foreach (var (name, body) in new[] { ("male", male), ("female", female) })
        {
            // Every texel of the skin is reached, none left out (no holes, no seams).
            var bodyTexels = Baker.Bake(Builders.Solid(Tex, Tex, 0, 0, 0), LayerKind.Color, body,
                                        new[] { new Layer { Image = white, Kind = LayerKind.Color, GroupKey = "g", Center = new Vector2(0.5f), Size = Vector2.One } });
            var wet = Baker.Bake(BaseMask(), LayerKind.Mask, body, new[] { Wet(white, true) });
            int skin = 0, wetTexels = 0, wrong = 0;
            for (var i = 0; i < Tex * Tex; i++)
            {
                var onSkin = bodyTexels.Pixels[i * 4] == 255;
                var isWet = wet.Pixels[i * 4] == 255 && wet.Pixels[i * 4 + 1] == 38 && wet.Pixels[i * 4 + 2] == 153;
                skin += onSkin ? 1 : 0;
                wetTexels += isWet ? 1 : 0;
                if (onSkin != isWet)
                    wrong++;
            }
            Check(skin > 50000 && wrong == 0, $"repeated ({name}): an even pattern wets every texel of the skin and nothing else ({wetTexels} of {skin}, {wrong} differ)");

            // Streaks run down the body: on the front and the side of a leg, the same all the way down, changing around it.
            // Fine stripes (two per 15 cm), so going a little way around the leg always crosses one.
            var striped = Baker.Bake(BaseMask(), LayerKind.Mask, body, new[] { Wet(stripes, true, 0.15f) });
            var leg = body[1];
            foreach (var (side, angle) in new[] { ("front", 0f), ("side", -MathF.PI / 2), ("back", MathF.PI) })
            {
                var down = new List<float>();
                var around = new List<float>();
                for (var j = 0; j < 12; j++)
                {
                    down.Add(At(striped, LegUv(leg, angle, 0.2f + j * 0.05f), 1));
                    around.Add(At(striped, LegUv(leg, angle + (j - 6) * 0.06f, 0.4f), 1));
                }
                float Spread(List<float> v) => v.Max() - v.Min();
                Check(Spread(down) < 0.06f && Spread(around) > 0.15f,
                      $"repeated ({name}, {side} of the leg): streaks run down (spread down {Spread(down):0.000}, around {Spread(around):0.000})");
            }

            // Across the UV seam of each part the pattern goes on unbroken: two points on either side of the seam differ
            // no more than two points as far apart anywhere else (between the first two columns of vertices).
            var coarse = Baker.Bake(BaseMask(), LayerKind.Mask, body, new[] { Wet(stripes, true, 0.6f) });
            var seamWorst = 0f;
            var plainWorst = 0f;
            foreach (var part in body)
            {
                var around = 49; // vertices per ring (48 + the seam's copy)
                for (var r = 4; r < 36; r += 4)
                {
                    var first = part.Uvs[r * around];
                    var last = part.Uvs[r * around + around - 1];
                    var nextFirst = part.Uvs[(r + 1) * around];
                    var nextLast = part.Uvs[(r + 1) * around + around - 1];
                    // A little inside each side of the seam, half way between two rings.
                    var a = (first + nextFirst) / 2 + ((part.Uvs[r * around + 1] - first) * 0.25f);
                    var b = (last + nextLast) / 2 + ((part.Uvs[r * around + around - 2] - last) * 0.25f);
                    seamWorst = MathF.Max(seamWorst, MathF.Abs(At(coarse, a, 1) - At(coarse, b, 1)));
                    // The same distance, away from the seam: from a quarter before vertex 2 to a quarter after it.
                    var c = (part.Uvs[r * around + 2] + part.Uvs[(r + 1) * around + 2]) / 2;
                    var step = part.Uvs[r * around + 3] - part.Uvs[r * around + 2];
                    plainWorst = MathF.Max(plainWorst, MathF.Abs(At(coarse, c - step * 0.25f, 1) - At(coarse, c + step * 0.25f, 1)));
                }
            }
            Check(seamWorst < 0.06f && seamWorst <= plainWorst * 2f + 0.01f,
                  $"repeated ({name}): no seam where a part's UV is cut (worst step {seamWorst:0.000}, {plainWorst:0.000} between neighbours elsewhere)");
        }

        // Same body, two different UV layouts: every point of the skin gets the same wetness either way.
        var a1 = Baker.Bake(BaseMask(), LayerKind.Mask, male, new[] { Wet(stripes, true, 0.6f) });
        var b1 = Baker.Bake(BaseMask(), LayerKind.Mask, maleOther, new[] { Wet(stripes, true, 0.6f) });
        var points = Points(male, maleOther, 600, 7);
        var diffs = points.Select(p => MathF.Abs(At(a1, p.UvA, 1) - At(b1, p.UvB, 1))).OrderBy(d => d).ToList();
        Check(diffs.Average() < 0.01f && diffs[(int)(diffs.Count * 0.98)] < 0.05f,
              $"repeated: the same point of the body is as wet whatever the UV layout (mean {diffs.Average():0.0000}, 98% under {diffs[(int)(diffs.Count * 0.98)]:0.000})");

        // The pattern is not washed out where the three sides meet (shoulders, the sides of the hips).
        var noise = Picture(256, 512, (s, t) => (MathF.Sin(s * 97f) * MathF.Sin(t * 131f) > 0) ? 1f : 0f);
        foreach (var (name, body) in new[] { ("male", male), ("female", female) })
        {
            var baked = Baker.Bake(BaseMask(), LayerKind.Mask, body, new[] { Wet(noise, true, 0.2f) });
            var pts = Points(body, body, 3000, 11);
            var corner = pts.Where(p => Triplanar.Weights(Normal(body, p.Pos, p.Surface)) is var w && MathF.Max(w.X, MathF.Max(w.Y, w.Z)) < 0.6f)
                            .Select(p => At(baked, p.UvA, 1)).ToList();
            var faces = pts.Where(p => Triplanar.Weights(Normal(body, p.Pos, p.Surface)) is var w && MathF.Max(w.X, MathF.Max(w.Y, w.Z)) > 0.95f)
                           .Select(p => At(baked, p.UvA, 1)).ToList();
            float Std(List<float> v) => MathF.Sqrt(v.Select(x => (x - v.Average()) * (x - v.Average())).Average());
            Check(corner.Count > 50 && Std(corner) > 0.6f * Std(faces),
                  $"repeated ({name}): keeps its contrast where the sides blend ({corner.Count} points, spread {Std(corner):0.00} vs {Std(faces):0.00} on plain faces)");
        }
    }

    /// <summary>The normal of a body at a point (the nearest vertex's), for picking where the sides blend.</summary>
    private static Vector3 Normal(List<BakeSurface> body, Vector3 p, int surface)
    {
        var s = body[surface];
        var best = 0;
        for (var i = 1; i < s.Positions.Length; i++)
            if (Vector3.DistanceSquared(s.Positions[i], p) < Vector3.DistanceSquared(s.Positions[best], p))
                best = i;
        return s.Normals[best];
    }

    /// <summary>Texture coordinates of a leg's skin at an angle (0 = front) and a height (0 = top … 1 = ankle).</summary>
    private static Vector2 LegUv(BakeSurface leg, float angle, float along)
    {
        // The lathe's rings: find the vertex nearest to that place and interpolate around it.
        var top = leg.Positions[0].Y;
        var bottom = leg.Positions[^1].Y;
        var y = top + (bottom - top) * along;
        var axis = (leg.Positions.Select(p => p.X).Min() + leg.Positions.Select(p => p.X).Max()) / 2;
        var target = new Vector2(MathF.Sin(angle), MathF.Cos(angle));
        var best = -1;
        var bestScore = float.MaxValue;
        for (var i = 0; i < leg.Positions.Length; i++)
        {
            var p = leg.Positions[i];
            var dir = Vector2.Normalize(new Vector2(p.X - axis, p.Z));
            var score = MathF.Abs(p.Y - y) * 40 + Vector2.Distance(dir, target);
            // Not on the seam's copy, so the coordinate is inside one side of the island.
            if (score < bestScore && i % 49 != 0 && i % 49 != 48)
            {
                bestScore = score;
                best = i;
            }
        }
        // Half way to the next vertex down and around: inside a triangle, not on an edge.
        var n = Math.Min(best + 50, leg.Uvs.Length - 1);
        return (leg.Uvs[best] + leg.Uvs[n]) / 2;
    }

    private static void RunTiledRelief()
    {
        // A flat relief picture leaves a curved body flat: each side's slope is laid along the skin, so nothing tilts.
        var flatPic = Builders.Solid(16, 32, 128, 128, 255);
        var skinFlat = Builders.Solid(Tex, Tex, 128, 128, 255);
        foreach (var (name, body) in new[] { ("male", Male()), ("female", Female()) })
        {
            var layer = new Layer { Image = flatPic, Kind = LayerKind.Normal, GroupKey = "g", Center = new Vector2(0.5f), Size = Vector2.One, Tiled = true };
            var baked = Baker.Bake(skinFlat, LayerKind.Normal, body, new[] { layer });
            var worst = 0;
            for (var i = 0; i < Tex * Tex; i++)
                worst = Math.Max(worst, Math.Max(Math.Abs(baked.Pixels[i * 4] - 128), Math.Abs(baked.Pixels[i * 4 + 1] - 128)));
            Check(worst <= 1, $"repeated relief ({name}): a flat picture leaves the skin flat on a curved body (worst {worst})");
        }

        // Drops leaning to the picture's right lean the same way on the body whatever the UV layout: on a square facing
        // the viewer, the picture's right is the body's +x (its left as seen from the front).
        var lean = Builders.Solid(16, 32, 200, 128, 255);
        foreach (var (name, turned) in new[] { ("upright UV", false), ("turned and flipped UV", true) })
        {
            var q = Builders.Quad();
            var surf = turned
                ? new BakeSurface { Positions = q.Positions, Normals = q.Normals, Indices = q.Indices, Uvs = q.Uvs.Select(u => new Vector2(u.Y, u.X)).ToArray() }
                : q;
            var layer = new Layer { Image = lean, Kind = LayerKind.Normal, GroupKey = "g", Center = new Vector2(0.5f), Size = Vector2.One, Tiled = true };
            var baked = Baker.Bake(Builders.Solid(64, 64, 128, 128, 255), LayerKind.Normal, new List<BakeSurface> { surf }, new[] { layer });
            var p = Builders.Px(baked, 32, 32);
            var n = NormalMath.Decode(p[0], p[1], false); // x along +u, y along +v
            var (t, b) = Baker.TangentFrame(surf.Positions[0], surf.Positions[1], surf.Positions[2], surf.Uvs[0], surf.Uvs[1], surf.Uvs[2]);
            var world = Vector3.Normalize(t) * n.X + Vector3.Normalize(b) * n.Y + Vector3.UnitZ * n.Z;
            Check(world.X > 0.3f && MathF.Abs(world.Y) < 0.05f, $"repeated relief ({name}): drops lean the same way on the body ({world.X:0.00}, {world.Y:0.00})");
        }

        // The drips stay where the picture covers: transparent parts change nothing.
        var clear = Builders.Solid(16, 32, 255, 0, 255, 0);
        var none = Baker.Bake(skinFlat, LayerKind.Normal, Female(),
                              new[] { new Layer { Image = clear, Kind = LayerKind.Normal, GroupKey = "g", Center = new Vector2(0.5f), Size = Vector2.One, Tiled = true } });
        Check(none.Pixels.SequenceEqual(skinFlat.Pixels), "repeated relief: transparent drops change nothing");
    }

    private static void RunAssets()
    {
        // The pattern files in the repository are the ones the plugin downloads and checks.
        var dir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "SkinStudio", "wet");
        if (!Directory.Exists(dir))
        {
            Check(false, "wet: the pattern files are in assets/SkinStudio/wet");
            return;
        }
        var bad = WetSkin.Hashes.Where(h => !File.Exists(Path.Combine(dir, h.Key)) ||
                                            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(dir, h.Key)))).ToLowerInvariant() != h.Value)
                         .Select(h => h.Key).ToList();
        Check(bad.Count == 0, $"wet: every pattern file matches its hash ({(bad.Count == 0 ? "all" : string.Join(", ", bad))})");
        var listed = WetSkin.Patterns.SelectMany(p => p.Files).Distinct().ToList();
        Check(listed.All(f => WetSkin.Hashes.ContainsKey(f)) && Directory.GetFiles(dir, "*.png").All(f => WetSkin.Hashes.ContainsKey(Path.GetFileName(f))),
              "wet: every pattern has its file and hash, and every file is a pattern");
        Check(WetSkin.Patterns.Where(p => p.Kind == WetSkin.PatternKind.Shine && p.Id.StartsWith('v')).Count() == 6, "wet: the six variants of the mod are offered");
        // Painted as made, at the mod's full size (never shrunk), on both bodies.
        static (int W, int H) PngSize(string path)
        {
            var b = File.ReadAllBytes(path);
            return ((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
        }
        var made = WetSkin.Patterns.Where(p => p.Id != "uniform").SelectMany(p => new[] { p.TbseFile, p.BiboFile }).OfType<string>().Distinct().ToList();
        var small = made.Where(f => PngSize(Path.Combine(dir, f)) != (4096, 4096)).ToList();
        Check(small.Count == 0, $"wet: every pattern painted as made is full size, 4096 (not: {string.Join(", ", small)})");
        Check(WetSkin.Patterns.Where(p => p.Id.StartsWith('v') || p.Kind == WetSkin.PatternKind.Drops).All(p => p.TbseFile != null && p.BiboFile != null && p.TileFile != null),
              "wet: V1–V6 and both drops are offered as made for TBSE and Bibo+, and repeated in 3D");
    }
}
