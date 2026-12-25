using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>
/// The same made-up body (a trunk and two arms next to it) laid out on its texture in several ways. What is painted on one
/// and brought to another has to look the same at every point of the body, whatever the texture is like.
/// </summary>
public static class BodyMoveTests
{
    private const int N = 512;
    private const string OneKey = "one_d|one_n", TwoKey = "two_d|two_n", HalfKey = "half_d|half_n";

    /// <param name="Piece">0 the trunk, 1 the left arm, 2 the right one.</param>
    private readonly record struct Spot(int Piece, float A, float T);

    private delegate Vector2 Map(int piece, float a, float t, float middle);

    /// <summary>Everything in one sheet, upright, open at the front.</summary>
    private static Vector2 One(int piece, float a, float t, float middle) => piece switch
    {
        0 => new(0.04f + 0.56f * a, 0.04f + 0.9f * t),
        1 => new(0.64f + 0.15f * a, 0.04f + 0.9f * t),
        _ => new(0.82f + 0.15f * a, 0.04f + 0.9f * t),
    };

    /// <summary>The trunk in two sheets lying on their side, one of them the other way round, and the arms under them.</summary>
    private static Vector2 Two(int piece, float a, float t, float middle) => piece switch
    {
        0 when middle < 0.5f => new(0.03f + 0.81f * t, 0.03f + 0.504f * a),
        0 => new(0.97f - 0.81f * t, 0.32f + 0.504f * (a - 0.5f)),
        1 => new(0.03f + 0.9f * t, 0.62f + 0.14f * a),
        _ => new(0.03f + 0.9f * t, 0.81f + 0.14f * a),
    };

    /// <summary>As the first, squashed: what was turned on it can't be the same picture here.</summary>
    private static Vector2 Flat(int piece, float a, float t, float middle) => One(piece, a, t, middle) * new Vector2(1, 0.45f);

    /// <summary>As the first, at half the size.</summary>
    private static Vector2 Little(int piece, float a, float t, float middle) => One(piece, a, t, middle) * 0.5f;

    /// <summary>As the first, with the left arm right next to the trunk.</summary>
    private static Vector2 Tight(int piece, float a, float t, float middle) => One(piece, a, t, middle) - (piece == 1 ? new Vector2(0.035f, 0) : Vector2.Zero);

    /// <summary>Left and right share the texture.</summary>
    private static Vector2 Half(int piece, float a, float t, float middle)
    {
        var side = 1 - MathF.Abs(a * 2 - 1);
        return piece == 0 ? new(0.04f + 0.5f * side, 0.04f + 0.9f * t) : new(0.6f + 0.3f * (piece == 1 ? a : 1 - a), 0.04f + 0.9f * t);
    }

    private static (Vector3 Position, Vector3 Normal) At(Spot s, float fat = 1f)
    {
        var angle = s.A * MathF.Tau;
        float x = MathF.Sin(angle), z = MathF.Cos(angle), y = 0.8f + 0.7f * s.T;
        if (s.Piece == 0)
        {
            var r = (0.12f + 0.02f * MathF.Sin(s.T * 6)) * fat;
            return (new Vector3(x * r * 1.1f, y, z * r), Vector3.Normalize(new Vector3(x / 1.1f, 0, z)));
        }
        return (new Vector3((s.Piece == 1 ? 0.22f : -0.22f) + x * 0.035f, y, z * 0.035f), new Vector3(x, 0, z));
    }

    private static BakeSurface Mesh(int piece, Map map, float fat, int around, int tall, VertexSkin? skin = null, float top = 1f)
    {
        List<Vector3> pos = new(), nrm = new();
        List<Vector2> uv = new();
        var idx = new List<int>();
        for (var i = 0; i < around; i++)
            for (var j = 0; j < tall; j++)
            {
                var first = pos.Count;
                foreach (var (di, dj) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
                {
                    float a = (i + di) / (float)around, t = (j + dj) / (float)tall * top;
                    var (p, n) = At(new Spot(piece, a, t), fat);
                    pos.Add(p);
                    nrm.Add(n);
                    uv.Add(map(piece, a, t, (i + 0.5f) / around));
                }
                idx.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }
        return new BakeSurface { Positions = pos.ToArray(), Normals = nrm.ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray(), Skin = skin };
    }

    private static SkinGroup Skin(string key, Map map, float fat = 1f, string model = "c0201", bool arms = true, int around = 48, int tall = 40, float top = 1f)
    {
        SkinTexture Tex(string name, TextureRole role, RgbaImage image) => new() { GamePath = name + ".tex", Source = "", Role = role, Image = image };
        return new SkinGroup
        {
            Key = key,
            Diffuse = Tex(key + "d", TextureRole.Diffuse, Builders.Solid(N, N, 0, 0, 0)),
            Normal = Tex(key + "n", TextureRole.Normal, Builders.Solid(N, N, 128, 128, 255)),
            Mask = Tex(key + "m", TextureRole.Mask, Builders.Solid(N, N, 0, 0, 0)),
            Parts = new()
            {
                new SkinPart
                {
                    Slot = BodySlot.Body, ModelGamePath = $"chara/equipment/e0000/model/{model}e0000_top.mdl", ModelSource = "",
                    Surfaces = Enumerable.Range(0, arms ? 3 : 1).Select(p => Mesh(p, map, fat, p == 0 ? around : around / 2, tall, top: top)).ToList(),
                },
            },
        };
    }

    private static BodyShape Shape(params SkinGroup[] skins) => BodyShape.Of(skins, "Test", null, new Dictionary<string, string>());

    private static (int, int)? Size(string key, LayerKind kind) => (N, N);

    private static MovedLayer Move(Layer l, SkinGroup from, SkinGroup to) => BodyMove.Run(Shape(from), Shape(to), Size, new[] { (l, from.Key) }).Single();

    private static List<Spot> Spots(int count, int seed = 5)
    {
        var random = new Random(seed);
        // Away from the ends and the seams, where the texture has an edge.
        var spots = new List<Spot>();
        while (spots.Count < count)
        {
            var s = new Spot(random.NextDouble() < 0.7 ? 0 : random.Next(1, 3), random.NextSingle(), 0.02f + 0.96f * random.NextSingle());
            if (MathF.Abs(s.A % 0.5f - 0.25f) < 0.235f)
                spots.Add(s);
        }
        return spots;
    }

    private static float Bands(Spot s) => 0.5f + 0.5f * MathF.Sin(s.A * MathF.Tau * 3 + s.T * 9 + s.Piece);

    private static Vector4 Colour(Spot s) => new(Bands(s), 1 - s.T, s.Piece * 0.4f, 0.25f + 0.75f * Bands(s with { T = 1 - s.T }));

    /// <summary>A painting that covers the whole skin, from what each point of the body has.</summary>
    private static RgbaImage Painting(Map map, Func<Spot, Vector4> ink, int side = N)
    {
        var img = Builders.Solid(side, side, 0, 0, 0, 0);
        for (var piece = 0; piece < 3; piece++)
        {
            var p = piece;
            // A little more than the skin, as brushes leave it.
            for (var i = -6; i < 1206; i++)
                for (var j = -6; j < 1206; j++)
                {
                    float a = i / 1200f, t = j / 1200f;
                    var uv = map(p, a, t, Math.Clamp(a, 0f, 1f));
                    int x = (int)(uv.X * side), y = (int)(uv.Y * side);
                    if (x < 0 || y < 0 || x >= side || y >= side)
                        continue;
                    var c = ink(new Spot(p, a, t));
                    var o = (y * side + x) * 4;
                    for (var k = 0; k < 4; k++)
                        img.Pixels[o + k] = (byte)Math.Clamp((int)MathF.Round((k switch { 0 => c.X, 1 => c.Y, 2 => c.Z, _ => c.W }) * 255), 0, 255);
                }
        }
        return img;
    }

    private static RgbaImage Bake(SkinGroup skin, LayerKind kind, params Layer[] layers) =>
        Baker.Bake(skin.TextureFor(kind)!.Image, kind, skin.Surfaces.ToList(), TextureJob.WithInkRelief(layers).Where(l => l.Kind == kind).ToList(), new BakeOptions());

    private static Vector2 UvOf(Map map, Spot s) => map(s.Piece, s.A, s.T, s.A);

    /// <summary>How different a point of the body looks on both, on average and at most of the points (0 to 1).</summary>
    private static (float Mean, float Most) Compare(SkinGroup a, Map mapA, IEnumerable<Layer> layersA, SkinGroup b, Map mapB, IEnumerable<Layer> layersB, LayerKind kind, Func<Spot, bool>? only = null)
    {
        RgbaImage ba = Bake(a, kind, layersA.ToArray()), bb = Bake(b, kind, layersB.ToArray());
        SurfaceIndex ia = Index(a), ib = Index(b);
        var off = new List<float>();
        foreach (var s in Spots(6000).Where(s => only?.Invoke(s) ?? true))
        {
            var (ca, cb) = (Sampler.Bilinear(ba, UvOf(mapA, s)), Sampler.Bilinear(bb, UvOf(mapB, s)));
            off.Add(kind == LayerKind.Normal
                        ? Vector3.Distance(Lean(ia, UvOf(mapA, s), s, ca), Lean(ib, UvOf(mapB, s), s, cb))
                        : Vector3.Distance(new Vector3(ca.X, ca.Y, ca.Z), new Vector3(cb.X, cb.Y, cb.Z)));
        }
        off.Sort();
        return (off.Average(), off[(int)(off.Count * 0.98f)]);
    }

    /// <summary>How much the relief of both looks the same way (1: all of it; 0: none; -1: raised against sunken), and how strong the second is next to the first.</summary>
    private static (float Alike, float Strong) Relief(SkinGroup a, Map mapA, Layer from, SkinGroup b, Map mapB, IEnumerable<Layer> into, Func<Spot, bool>? only = null)
    {
        RgbaImage ba = Bake(a, LayerKind.Normal, from), bb = Bake(b, LayerKind.Normal, into.ToArray());
        SurfaceIndex ia = Index(a), ib = Index(b);
        double both = 0, first = 0, second = 0;
        foreach (var s in Spots(12000).Where(s => only?.Invoke(s) ?? true))
        {
            Vector3 la = Lean(ia, UvOf(mapA, s), s, Sampler.Bilinear(ba, UvOf(mapA, s))), lb = Lean(ib, UvOf(mapB, s), s, Sampler.Bilinear(bb, UvOf(mapB, s)));
            both += Vector3.Dot(la, lb);
            first += la.LengthSquared();
            second += lb.LengthSquared();
        }
        return ((float)(both / Math.Sqrt(first * second + 1e-12)), (float)Math.Sqrt(second / (first + 1e-12)));
    }

    private static SurfaceIndex Index(SkinGroup g) => new(new[] { (0, g.Surfaces) });

    /// <summary>Where the relief of a point looks, in the space of the body and without the skin's own.</summary>
    private static Vector3 Lean(SurfaceIndex index, Vector2 uv, Spot s, Vector4 texel)
    {
        var hits = new List<SurfaceIndex.Hit>();
        index.AtUv(0, uv, hits);
        var hit = hits.MinBy(h => Vector3.Distance(index.Position(h), At(s).Position));
        var (t, b) = index.Frame(hit.Triangle);
        var (to, bo, _) = NormalMath.Orthonormal(t, b, At(s).Normal);
        return to * (texel.X * 2 - 1) + bo * (texel.Y * 2 - 1);
    }

    private static Layer Painted(RgbaImage image, LayerKind kind = LayerKind.Color, string key = OneKey) =>
        new() { Name = "Mine", Kind = kind, GroupKey = key, Painted = true, FromHeight = kind == LayerKind.Normal, Center = new(0.5f), Size = Vector2.One, Image = image, GroupId = "g", LinkId = "k" };

    public static void Run()
    {
        Layouts();
        Nearest();
        PaintedColour();
        PaintedRelief();
        Pictures();
        AcrossSeam();
        Sides();
        Parts();
        OtherRace();
        Deformers();
        Remap();
        Files();
        Exchange();
        Speed();
    }

    private static void Layouts()
    {
        UvLayout one = Skin(OneKey, One).Layout, fat = Skin("other", One, 1.12f).Layout, two = Skin(TwoKey, Two).Layout, half = Skin(HalfKey, Half).Layout, less = Skin("less", One, arms: false).Layout;
        Check(one.Same(fat) && fat.Same(one) && one.Same(less), "layout: the same on another shape, or with a part left out");
        Check(!one.Same(two) && !two.Same(one) && !one.Same(half) && one.Differs(two) && !one.Differs(less), "layout: not on a body laid out in another way");
        var back = UvLayout.Unpack(one.Pack());
        Check(back != null && back.Id == one.Id && back.Same(one) && one.Pack().Length < 1500, $"layout: kept in {one.Pack().Length} letters");
        Check(new[] { null, "", "nonsense!", "AAAA", new string('A', 9000), Convert.ToBase64String(new byte[200]) }.All(t => UvLayout.Unpack(t) == null), "layout: anything else is no layout");
    }

    private static void Nearest()
    {
        var index = Index(Skin(OneKey, One));
        var random = new Random(3);
        var search = new SurfaceIndex.Search();
        int wrong = 0, far = 0;
        for (var i = 0; i < 400; i++)
        {
            var s = new Spot(random.Next(3), random.NextSingle(), random.NextSingle());
            var (p, n) = At(s);
            p += n * (random.NextSingle() * 0.05f - 0.005f);
            var best = float.MaxValue;
            for (var t = 0; t < index.Triangles; t++)
            {
                var (a, b, c) = index.Corners(t);
                var w = MirrorMap.Closest(p, a, b, c);
                var h = new SurfaceIndex.Hit(t, w, 0);
                var facing = Vector3.Dot(n, index.Normal(h));
                if (facing < -0.2f)
                    continue;
                best = MathF.Min(best, Vector3.DistanceSquared(p, index.Position(h)) + MathF.Pow(0.04f * (1 - facing), 2));
            }
            if (!index.Nearest(p, n, 0.08f, search, out var hit))
                far++;
            else if (Vector3.DistanceSquared(p, index.Position(hit)) + MathF.Pow(0.04f * (1 - Vector3.Dot(n, index.Normal(hit))), 2) > best + 1e-7f)
                wrong++;
        }
        Check(wrong == 0 && far == 0, $"nearest point: as good as trying every triangle ({wrong} worse, {far} not found)");
        var sheet = Builders.Quad();
        var plain = new SurfaceIndex(new[] { (0, (IEnumerable<BakeSurface>)new[] { sheet }) });
        Vector3 middle = (sheet.Positions[0] + sheet.Positions[1] + sheet.Positions[2]) / 3, facing2 = Vector3.Normalize(sheet.Normals[0]);
        Check(plain.Nearest(middle, facing2, 0.08f, new SurfaceIndex.Search(), out _) && !plain.Nearest(middle, -facing2, 0.08f, new SurfaceIndex.Search(), out _), "nearest point: never on the back of a skin, even if it is the only one");
        Check(!index.Nearest(new Vector3(0, 1, 2), Vector3.UnitZ, 0.08f, search, out _), "nearest point: none when all are far");
        var between = new Vector3(0.18f, 1.1f, 0);
        Check(index.Nearest(between, Vector3.UnitX, 0.08f, search, out var body) && index.Position(body).X < 0.15f &&
              index.Nearest(between, -Vector3.UnitX, 0.08f, search, out var arm) && index.Position(arm).X > 0.18f, "nearest point: between the trunk and an arm, the one that looks the same way");
    }

    private static void PaintedColour()
    {
        SkinGroup one = Skin(OneKey, One), two = Skin(TwoKey, Two, 1.04f);
        var layer = Painted(Painting(One, Colour));
        (layer.From, layer.CheckPlace) = ("x", true);
        var before = (byte[])layer.Image!.Pixels.Clone();
        var moved = Move(layer, one, two);
        Check(moved.Covered > 0.99f && moved.Into.Count == 1 && moved.Into[0] is { Painted: true, GroupKey: TwoKey, From: "", CheckPlace: false, GroupId: "g", LinkId: "k", Name: "Mine" } l && l.Id == layer.Id && l.Image!.Width == N,
              "painted colour: one layer, still painted, and still the same one");
        var (mean, most) = Compare(one, One, new[] { layer }, two, Two, moved.Into, LayerKind.Color);
        Check(mean < 0.012f && most < 0.05f, $"painted colour: every point of the body looks as before (off {mean:0.0000}, at most {most:0.0000})");
        var untouched = Compare(one, One, new[] { layer }, two, Two, new[] { layer.On(TwoKey) }, LayerKind.Color).Mean;
        Check(untouched > 0.1f, $"painted colour: without bringing it, it doesn't ({untouched:0.00})");
        Check(layer.Image.Pixels.SequenceEqual(before) && layer.GroupKey == OneKey, "painted colour: the layer it comes from is not touched");
        var full = Move(Painted(Painting(One, _ => Vector4.One)), one, two).Into[0].Image!;
        Check(Enumerable.Range(5, 90).All(i => Sampler.Bilinear(full, Two(0, 0, i / 100f, 0) - new Vector2(0, 1.5f / N)).W > 0.9f), "painted colour: a little past the edge of the skin, so its seams don't show");
        var shine = Painted(Painting(One, Colour), LayerKind.Mask);
        var shined = Move(shine, one, two);
        Check(Compare(one, One, new[] { shine }, two, Two, shined.Into, LayerKind.Mask).Most < 0.05f, "painted shine: the same");
        var again = Move(moved.Into[0], two, one);
        var back = Compare(one, One, new[] { layer }, one, One, again.Into, LayerKind.Color);
        Check(back.Mean < 0.02f, $"painted colour: there and back, almost the same ({back.Mean:0.0000})");
        var no = BodyMove.Run(Shape(one), Shape(two), (_, k) => k == LayerKind.Mask ? null : (N, N), new[] { (shine, OneKey) }).Single();
        Check(no.Into.Count == 0, "painted shine: nothing for a skin with no such texture");
    }

    private static void PaintedRelief()
    {
        SkinGroup one = Skin(OneKey, One), two = Skin(TwoKey, Two);
        float Hills(Spot s) => 0.5f + 0.06f * MathF.Sin(s.A * MathF.Tau * 5 + s.Piece) * MathF.Sin(s.T * 16);
        var heights = Painting(One, s => new Vector4(Hills(s), Hills(s), Hills(s), 1));
        for (var i = 0; i < heights.Pixels.Length; i += 4)
            if (heights.Pixels[i + 3] == 0)
                (heights.Pixels[i], heights.Pixels[i + 1], heights.Pixels[i + 2], heights.Pixels[i + 3]) = (128, 128, 128, 255);
        var layer = Painted(heights, LayerKind.Normal);
        var moved = Move(layer, one, two);
        var l = moved.Into.Single();
        Check(l is { Painted: true, FromHeight: true, Kind: LayerKind.Normal } && l.Image!.Pixels.Where((_, i) => i % 4 == 3).All(a => a == 255), "painted relief: still heights to paint on");
        var strong = Bake(one, LayerKind.Normal, layer).Pixels.Where((_, i) => i % 4 == 0).Max(r => Math.Abs(r - 128)) / 128f;
        var (alike, much) = Relief(one, One, layer, two, Two, moved.Into);
        var wrong = Relief(one, One, layer, two, Two, new[] { layer.On(TwoKey) }).Alike;
        Check(strong > 0.1f && alike > 0.95f && wrong < 0.3f, $"painted relief: raised to the same side ({alike:0.000} alike; {wrong:0.000} without bringing it)");
        Check(much is > 0.8f and < 1.25f, $"painted relief: about as strong ({much:0.00})");
        var little = Skin("little_d|n", Little);
        (alike, much) = Relief(one, One, layer, little, Little, Move(layer, one, little).Into);
        Check(alike > 0.9f && much is > 0.75f and < 1.25f, $"painted relief: also where the skin takes half the texture ({alike:0.000} alike, {much:0.00} as strong)");
    }

    /// <summary>A picture with a top and a left: it shows if it is turned or flipped.</summary>
    private static RgbaImage Arrow(int side = 96)
    {
        var img = Builders.Solid(side, side, 0, 0, 0, 0);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                float u = (x + 0.5f) / side, v = (y + 0.5f) / side;
                if (v < 0.5f && MathF.Abs(u - 0.5f) > v * 0.9f || v >= 0.5f && MathF.Abs(u - 0.4f) > 0.15f)
                    continue;
                var o = (y * side + x) * 4;
                (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]) = ((byte)(40 + 200 * u), (byte)(255 * v), 90, 255);
            }
        return img;
    }

    private static void Pictures()
    {
        SkinGroup one = Skin(OneKey, One), two = Skin(TwoKey, Two), half = Skin(HalfKey, Half);
        foreach (var (name, a) in new[] { ("front sheet", 0.25f), ("sheet the other way round", 0.75f) })
            foreach (var bend in new[] { 0f, 60f })
            {
                var layer = new Layer { Kind = LayerKind.Color, GroupKey = OneKey, Image = Arrow(), Center = UvOf(One, new Spot(0, a, 0.5f)), Size = new(0.13f, 0.17f), Rotation = 0.4f, Bend = bend, InkRelief = 1, Glow = 0.5f, EdgeFade = 0.1f };
                var moved = Move(layer, one, two);
                var into = moved.Into.SingleOrDefault();
                Check(into != null && ReferenceEquals(into.Image, layer.Image) && into is { Painted: false, GroupKey: TwoKey, InkRelief: 1, Glow: 0.5f } && into.Id == layer.Id && into.Size != layer.Size,
                      $"picture, {name}, bent {bend}: stays a picture, moved, turned and resized");
                if (into == null)
                    continue;
                var (mean, most) = Compare(one, One, new[] { layer }, two, Two, moved.Into, LayerKind.Color, s => s.Piece == 0 && MathF.Abs(s.A - a) < 0.2f && MathF.Abs(s.T - 0.5f) < 0.2f);
                Check(mean < 0.02f, $"picture, {name}, bent {bend}: looks the same on the body (off {mean:0.000}, at most {most:0.000})");
                var (alike, much) = Relief(one, One, layer, two, Two, moved.Into, s => s.Piece == 0 && MathF.Abs(s.A - a) < 0.2f && MathF.Abs(s.T - 0.5f) < 0.2f);
                Check(alike > 0.85f && much is > 0.8f and < 1.25f, $"picture, {name}, bent {bend}: its relief too ({alike:0.000} alike, {much:0.00} as strong)");
            }

        var skewed = new Layer { GroupKey = OneKey, Image = Arrow(), Center = UvOf(One, new Spot(0, 0.25f, 0.5f)), Size = new(0.13f, 0.17f), Rotation = 0.6f };
        SkinGroup flat = Skin("flat_d|n", Flat);
        var drawn = Move(skewed, one, flat).Into.Single();
        Check(drawn.Painted && Compare(one, One, new[] { skewed }, flat, Flat, new[] { drawn }, LayerKind.Color).Mean < 0.01f, "picture that would end up slanted: painted again");
        skewed.Rotation = 0;
        Check(Move(skewed, one, flat).Into.Single() is { Painted: false } squashed && MathF.Abs(squashed.Size.Y - 0.17f * 0.45f) < 0.002f && MathF.Abs(squashed.Size.X - 0.13f) < 0.002f, "picture that is only squashed: stays a picture");

        var hanging = new Layer { GroupKey = OneKey, Image = Builders.Solid(64, 64, 255, 255, 255), Center = UvOf(One, new Spot(0, 0.97f, 0.5f)), Size = new(0.07f, 0.07f) };
        var tight = Skin("tight_d|n", Tight);
        var cut = Bake(tight, LayerKind.Color, Move(hanging, one, tight).Into.Single());
        Check(Sampler.Bilinear(cut, UvOf(Tight, new Spot(0, 0.97f, 0.5f))).X > 0.9f && Enumerable.Range(2, 60).All(i => Sampler.Bilinear(cut, Tight(1, i / 100f, 0.5f, 0)).X < 0.1f), "picture hanging over the edge of the skin: what was on nothing doesn't end up on the arm");

        var small = new Layer { GroupKey = OneKey, Image = Builders.Solid(1024, 1024, 0, 0, 0, 0), Center = new(0.5f), Size = Vector2.One };
        var place = UvOf(One, new Spot(0, 0.25f, 0.4f));
        for (var y = -20; y < 20; y++)
            for (var x = -20; x < 20; x++)
                small.Image!.Pixels[(((int)(place.Y * 1024) + y) * 1024 + (int)(place.X * 1024) + x) * 4 + 3] = 255;
        var overlay = Move(small, one, two).Into.Single();
        Check(!overlay.Painted && ReferenceEquals(overlay.Image, small.Image) && Compare(one, One, new[] { small }, two, Two, new[] { overlay }, LayerKind.Color).Mean < 0.01f,
              "overlay with one small drawing: the picture itself is moved");

        var share = new Layer { GroupKey = HalfKey, Image = Arrow(), Center = UvOf(Half, new Spot(0, 0.25f, 0.5f)), Size = new(0.12f, 0.12f) };
        Check(Move(share, half, Skin("wide_d|n", Half, 1.05f)).Into.Single() is { Painted: false } still && ReferenceEquals(still.Image, share.Image), "picture: on two bodies whose sides share the texture, it stays one picture");
    }

    private static void AcrossSeam()
    {
        SkinGroup one = Skin(OneKey, One), two = Skin(TwoKey, Two);
        var layer = new Layer
        {
            Name = "Snake", Kind = LayerKind.Color, GroupKey = OneKey, Image = Arrow(256), Center = UvOf(One, new Spot(0, 0.5f, 0.5f)), Size = new(0.3f, 0.4f), Rotation = 0.3f, InkRelief = 1.5f, Opacity = 0.8f,
            Mask = LayerMask.For(256, 256), EdgeFade = 0.1f, Hue = 40, Saturation = 0.2f, Solidity = 1.5f, Tint = new(1, 0.8f, 1, 1), GroupId = "g",
        };
        new MaskStroke(layer.Mask, true, 1f, 0.5f).To(new(0.45f, 0.6f), new(0.2f));
        layer.Mask.Revision++;
        var moved = Move(layer, one, two);
        Check(moved.Into.Count == 2 && moved.Into[0] is { Painted: true, Kind: LayerKind.Color, InkRelief: 0, Mask: null, Hue: 0, EdgeFade: 0, Opacity: 0.8f } && moved.Into[0].Id == layer.Id &&
              moved.Into[1] is { Painted: false, Kind: LayerKind.Normal, FromHeight: false, Strength: 1.5f, GroupId: "g" } && moved.Into[1].Id != layer.Id && moved.Into[1].Image != null,
              "picture across a seam: painted again, with its relief as one more layer");
        bool Around(Spot s) => s.Piece == 0 && MathF.Abs(s.A - 0.5f) < 0.33f;
        var (mean, most) = Compare(one, One, new[] { layer }, two, Two, moved.Into, LayerKind.Color, Around);
        Check(mean < 0.003f, $"picture across a seam: looks the same, with what was erased, faded and recoloured (off {mean:0.000}, at most {most:0.000})");
        var (alike, much) = Relief(one, One, layer, two, Two, moved.Into, Around);
        Check(alike > 0.85f && much is > 0.75f and < 1.25f, $"picture across a seam: its relief looks to the same side ({alike:0.000} alike, {much:0.00} as strong)");

        var keyed = new Layer { GroupKey = OneKey, Image = Arrow(256), Center = layer.Center, Size = new(0.3f, 0.4f), RemoveColor = true, KeyColor = new(0.5f, 0.2f, 0.35f), KeyTolerance = 0.12f, Age = 0.5f, Mirror = true, Blend = BlendMode.Screen };
        var clean = Move(keyed, one, two).Into.Single();
        Check(clean is { RemoveColor: false, Age: 0, Blend: BlendMode.Screen } && Compare(one, One, new[] { keyed }, two, Two, new[] { clean }, LayerKind.Color, Around).Mean < 0.015f, "picture across a seam: the colour taken out and its age are painted in");

        var bumps = Builders.Solid(256, 256, 128, 128, 255);
        for (var y = 0; y < 256; y++)
            for (var x = 0; x < 256; x++)
                (bumps.Pixels[(y * 256 + x) * 4], bumps.Pixels[(y * 256 + x) * 4 + 1]) = ((byte)(128 + 70 * MathF.Sin(x * 0.1f)), (byte)(128 + 50 * MathF.Cos(y * 0.07f)));
        foreach (var gl in new[] { false, true })
        {
            var map = new Layer { Kind = LayerKind.Normal, GroupKey = OneKey, Image = bumps, Center = layer.Center, Size = new(0.3f, 0.4f), Rotation = 0.5f, OpenGlNormal = gl, Strength = 0.9f };
            var there = Move(map, one, two).Into.Single();
            (alike, much) = Relief(one, One, map, two, Two, new[] { there }, Around);
            Check(there is { OpenGlNormal: false, Painted: false } && alike > 0.95f && much is > 0.85f and < 1.15f, $"normal map {(gl ? "OpenGL" : "DirectX")} across a seam: each bump looks where it did ({alike:0.000} alike, {much:0.00} as strong)");
        }
        var height = new Layer { Kind = LayerKind.Normal, FromHeight = true, GroupKey = OneKey, Image = Arrow(256), Center = layer.Center, Size = new(0.3f, 0.4f) };
        var relief = Move(height, one, two).Into.Single();
        (alike, much) = Relief(one, One, height, two, Two, new[] { relief }, Around);
        Check(!relief.FromHeight && alike > 0.8f && much is > 0.7f and < 1.25f, $"height map across a seam: becomes a normal map, as strong as it was ({alike:0.000} alike, {much:0.00} as strong)");
    }

    private static void Sides()
    {
        SkinGroup two = Skin(TwoKey, Two), half = Skin(HalfKey, Half);
        var shared = new Layer { GroupKey = HalfKey, Image = Arrow(), Center = UvOf(Half, new Spot(0, 0.2f, 0.5f)), Size = new(0.15f, 0.15f) };
        var both = Move(shared, half, two).Into.Single();
        Check(both.Painted && Compare(half, Half, new[] { shared }, two, Two, new[] { both }, LayerKind.Color).Mean < 0.01f, "sides that shared the texture: painted on both when they no longer do");

        var left = new Layer { GroupKey = TwoKey, Image = Arrow(), Center = UvOf(Two, new Spot(0, 0.2f, 0.5f)), Size = new(0.15f, 0.15f) };
        var one = Move(left, two, half).Into.Single();
        var baked = Bake(half, LayerKind.Color, one);
        var seen = Bake(two, LayerKind.Color, left);
        var same = Spots(3000).Where(s => s.Piece == 0 && s.A < 0.5f).Average(s => Vector4.Distance(Sampler.Bilinear(baked, UvOf(Half, s)), Sampler.Bilinear(seen, UvOf(Two, s))));
        Check(same < 0.03f, $"sides that share the texture now: what only one had stays on it ({same:0.000})");
        var paint = Painted(Painting(Two, s => s.Piece == 0 && s.A < 0.5f ? new Vector4(1, 1, 1, 1) : new Vector4(0, 0, 0, 0)), key: TwoKey);
        var white = Bake(half, LayerKind.Color, Move(paint, two, half).Into.Single());
        Check(Spots(3000).Where(s => s.Piece == 0).All(s => Sampler.Bilinear(white, UvOf(Half, s)).X > 0.9f), "sides that share the texture now: the empty side doesn't erase it");
        foreach (var strong in new[] { true, false })
        {
            var uneven = Painted(Painting(Two, s => new Vector4(1, 1, 1, s.A < 0.5f == strong ? 1f : 0.3f)), key: TwoKey);
            var kept = Bake(half, LayerKind.Color, Move(uneven, two, half).Into.Single());
            var bumpy = Painted(Painting(Two, s => s.A < 0.5f == strong ? new Vector4(0.7f, 0.7f, 0.7f, 1) : new Vector4(0.52f, 0.52f, 0.52f, 1)), LayerKind.Normal, TwoKey);
            var raised = Move(bumpy, two, half).Into.Single().Image!;
            Check(Spots(3000).Where(s => s.Piece == 0).All(s => Sampler.Bilinear(kept, UvOf(Half, s)).X > 0.9f && Sampler.Bilinear(raised, UvOf(Half, s)).X > 0.67f), $"sides that share the texture now: the one with more paint, or more raised, stays ({(strong ? "left" : "right")})");
        }
    }

    private static void Parts()
    {
        SkinGroup one = Skin(OneKey, One), trunk = Skin(TwoKey, Two, arms: false);
        var layer = Painted(Painting(One, s => s.Piece == 0 ? new Vector4(0, 0, 0, 0) : new Vector4(1, 1, 1, 1)));
        var gone = Move(layer, one, trunk);
        Check(gone.Into.Count == 0 && gone.Covered < 0.05f, "a part the other body doesn't have: nothing of it ends up on the trunk");
        var all = Move(Painted(Painting(One, _ => new Vector4(1, 1, 1, 1))), one, trunk);
        Check(all.Into.Count == 1 && all.Covered is > 0.5f and < 0.8f, $"a part the other body doesn't have: said, and the rest is brought ({all.Covered:0.00})");
        var arm = Painted(Painting(One, s => s.Piece == 1 ? new Vector4(1, 0, 0, 1) : new Vector4(0, 0, 0, 0)));
        var two = Skin(TwoKey, Two);
        var red = Bake(two, LayerKind.Color, Move(arm, one, two).Into.Single());
        Check(Spots(4000).All(s => Sampler.Bilinear(red, UvOf(Two, s)).X is var r && (s.Piece == 1 ? r > 0.95f : r < 0.05f)), "an arm next to the trunk: its paint stays on that arm");

        SkinGroup shorter = Skin(OneKey, One, top: 0.6f);
        var up = Bake(two, LayerKind.Color, Move(Painted(Painting(One, _ => Vector4.One)), shorter, two).Into.Single());
        Check(Spots(4000).All(s => Sampler.Bilinear(up, UvOf(Two, s)).X is var r && (s.T is > 0.58f and < 0.64f || (s.T < 0.6f ? r > 0.95f : r < 0.05f))), "a longer body: what was painted at the end of the shorter one is not smeared over the rest");

        // The other body has its arms on a texture of their own.
        SkinGroup body = Skin("t_d|n", Two, arms: false), limbs = new() { Key = "a_d|n", Diffuse = two.Diffuse, Normal = two.Normal, Mask = two.Mask, Parts = new() { new SkinPart { Slot = BodySlot.Hands, ModelGamePath = "x", ModelSource = "", Surfaces = two.Surfaces.Skip(1).ToList() } } };
        var split = BodyMove.Run(Shape(one), Shape(body, limbs), Size, new[] { (Painted(Painting(One, Colour)), OneKey) }).Single();
        Check(split.Into.Count == 2 && split.Into.Select(l => l.GroupKey).SequenceEqual(new[] { "t_d|n", "a_d|n" }) && split.Into.All(l => l is { GroupId: "g", LinkId: "k" }) && split.Into[0].Id != split.Into[1].Id,
              "two textures where there was one: a layer on each, still together");
        foreach (var l in new[] { new Layer { GroupKey = OneKey, Tiled = true, Image = Arrow() }, new Layer { GroupKey = OneKey, Kind = LayerKind.Material }, new Layer { GroupKey = OneKey, PatternId = "p", Image = Arrow() }, new Layer { GroupKey = OneKey } })
            Check(Move(l, one, two).Into.Count == 0, "a pattern, a material or a layer without its picture: nothing to bring");
    }

    // ---------------------------------------------------------------- races

    private static byte[] Pbd(params (ushort Race, int Parent, (string Bone, Matrix4x4 Move)[] Bones)[] races)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(races.Length);
        var bodies = new List<byte[]>();
        var at = 4 + races.Length * 20;
        foreach (var (_, _, bones) in races)
        {
            var b = new MemoryStream();
            var bw = new BinaryWriter(b);
            bw.Write(bones.Length);
            var names = 4 + (bones.Length * 2 + 3) / 4 * 4 + bones.Length * 48;
            foreach (var (bone, _) in bones)
            {
                bw.Write((ushort)names);
                names += bone.Length + 1;
            }
            if (bones.Length % 2 != 0)
                bw.Write((ushort)0);
            foreach (var (_, m) in bones)
                foreach (var f in new[] { m.M11, m.M21, m.M31, m.M41, m.M12, m.M22, m.M32, m.M42, m.M13, m.M23, m.M33, m.M43 })
                    bw.Write(f);
            foreach (var (bone, _) in bones)
                bw.Write(Encoding.UTF8.GetBytes(bone + "\0"));
            bodies.Add(b.ToArray());
        }
        // The links in another order than the races: they only meet through their numbers.
        var last = races.Length - 1;
        for (var i = 0; i < races.Length; i++)
        {
            w.Write(races[i].Race);
            w.Write((ushort)(last - i));
            w.Write(races[i].Bones.Length == 0 ? 0 : at);
            w.Write(1f);
            at += races[i].Bones.Length == 0 ? 0 : bodies[i].Length;
        }
        for (var l = 0; l < races.Length; l++)
        {
            var race = last - l;
            w.Write((ushort)(races[race].Parent < 0 ? ushort.MaxValue : last - races[race].Parent));
            w.Write(ushort.MaxValue);
            w.Write(ushort.MaxValue);
            w.Write((ushort)race);
        }
        for (var i = 0; i < races.Length; i++)
            if (races[i].Bones.Length > 0)
                w.Write(bodies[i]);
        return ms.ToArray();
    }

    private static readonly Dictionary<string, string> Hangs = new() { ["j_child"] = "j_arm", ["j_arm"] = "j_body" };

    /// <summary>The body of a race: the first one's, moved by its bones as the game does.</summary>
    private static SkinGroup OfRace(string key, Map map, string model, IReadOnlyList<IReadOnlyDictionary<string, Matrix4x4>> steps)
    {
        var made = Skin(key, map, model: model);
        // The trunk's bone, and an arm's that only its parent moves; each point of the trunk has some of a second bone.
        var surfaces = made.Surfaces.Select((s, piece) =>
        {
            var skin = new VertexSkin
            {
                Bones = new[] { "j_body", "j_top", "j_child" }, Influences = 2,
                Indices = s.Positions.SelectMany(_ => piece == 0 ? new byte[] { 0, 1 } : new byte[] { 2, 0 }).ToArray(),
                Weights = s.Positions.SelectMany(p => piece == 0 ? new[] { 1 - (p.Y - 0.8f) / 0.7f, (p.Y - 0.8f) / 0.7f } : new[] { 1f, 0f }).ToArray(),
            };
            var pos = (Vector3[])s.Positions.Clone();
            foreach (var step in steps)
                for (var v = 0; v < pos.Length; v++)
                    pos[v] = Enumerable.Range(0, 2).Select(k => Vector3.Transform(pos[v], step.GetValueOrDefault(skin.Bones[skin.Indices[v * 2 + k]] == "j_child" ? "j_arm" : skin.Bones[skin.Indices[v * 2 + k]], Matrix4x4.Identity)) * skin.Weights[v * 2 + k]).Aggregate(Vector3.Add);
            return new BakeSurface { Positions = pos, Normals = s.Normals, Uvs = s.Uvs, Indices = s.Indices, Skin = skin };
        }).ToList();
        return new SkinGroup { Key = key, Diffuse = made.Diffuse, Normal = made.Normal, Mask = made.Mask, Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = made.Parts[0].ModelGamePath, ModelSource = "", Surfaces = surfaces } } };
    }

    private static readonly byte[] Races = Pbd(
        (201, 1, new[] { ("j_body", Matrix4x4.CreateScale(0.85f, 0.95f, 0.85f)), ("j_top", Matrix4x4.CreateScale(0.8f, 0.95f, 0.9f)), ("j_arm", Matrix4x4.CreateScale(0.8f, 0.95f, 0.8f) * Matrix4x4.CreateTranslation(0, 0.02f, 0.01f)) }),
        (101, -1, Array.Empty<(string, Matrix4x4)>()),
        (1201, 0, new[] { ("j_body", Matrix4x4.CreateScale(0.6f)), ("j_top", Matrix4x4.CreateScale(0.6f)), ("j_arm", Matrix4x4.CreateScale(0.6f)) }));

    private static void OtherRace()
    {
        var deforms = PbdData.Read(Races);
        SkinGroup man = OfRace(OneKey, One, "c0101", deforms.To(101)!), small = OfRace(TwoKey, Two, "c1201", deforms.To(1201)!);
        BodyShape from = BodyShape.Of(new[] { man }, "Him", deforms, Hangs), to = BodyShape.Of(new[] { small }, "Her", deforms, Hangs);
        var off = to.Skins[0].First!.Zip(from.Skins[0].First!, (a, b) => a.Positions.Zip(b.Positions, Vector3.Distance).Max()).Max();
        Check(from.Meets(to) && !from.SameModel(to) && off < 1e-4f, $"another race: both seen as the first one, they overlap ({off * 1000:0.000} mm)");
        var layer = Painted(Painting(One, Colour));
        var moved = BodyMove.Run(from, to, Size, new[] { (layer, OneKey) }).Single();
        var (mean, _) = Compare(man, One, new[] { layer }, small, Two, moved.Into, LayerKind.Color);
        Check(mean < 0.012f, $"another race: what is painted goes to the same part ({mean:0.0000})");

        var spot = new Spot(1, 0.2f, 0.5f);
        int Vertex(SkinGroup g) => Enumerable.Range(0, g.Surfaces.ElementAt(1).Positions.Length).MinBy(v => Vector3.Distance(Skin(OneKey, One).Surfaces.ElementAt(1).Positions[v], At(spot).Position));
        Vector3 here = man.Surfaces.ElementAt(1).Positions[Vertex(man)], there = small.Surfaces.ElementAt(1).Positions[Vertex(small)];
        var sticker = new Layer { Mode = PlacementMode.Projected, Image = Arrow(), Origin = here, Direction = -At(spot).Normal, WorldSize = new(0.05f, 0.04f), Depth = 0.03f, Symmetric = true };
        var stuck = BodyMove.Run(from, to, Size, new[] { (sticker, "") }).Single().Into.Single();
        Check(Vector3.Distance(stuck.Origin, there) < 0.004f && stuck.WorldSize.X is > 0.022f and < 0.035f && Vector3.Dot(stuck.Direction, sticker.Direction) > 0.98f && Vector3.Dot(stuck.Up, Vector3.UnitY) > 0.98f && stuck.Symmetric,
              $"another race: a sticker goes with its arm, and is as small as it ({Vector3.Distance(stuck.Origin, there) * 1000:0.0} mm off, {stuck.WorldSize.X * 100:0.0} cm)");
        sticker.From = "f";
        Check(BodyMove.Run(from, from, Size, new[] { (sticker, "") }).Single().Into.Single() is { From: "" } still && still.Origin == here, "a sticker on a body of the same race: it was in its place");
        var unknown = BodyShape.Of(new[] { small }, "Her", null, Hangs);
        var refused = false;
        try { BodyMove.Run(from, unknown, Size, new[] { (layer, OneKey) }); } catch (InvalidOperationException) { refused = true; }
        Check(!from.Meets(unknown) && refused && unknown.Meets(to), "another race: not without the game's own way to compare them");
        var bare = Skin(TwoKey, Two, model: "c1201");
        Check(BodyShape.Of(new[] { bare }, "", deforms, Hangs).Skins[0].First == null, "another race: nor with a model that has no bones");
    }

    private static void Deformers()
    {
        var d = PbdData.Read(Races);
        Check(d.To(101) is { Count: 0 } && d.To(201) is { Count: 1 } && d.To(1201) is { Count: 2 } two && two[0].Count == 3 && Vector3.Transform(Vector3.One, two[1]["j_body"]) == new Vector3(0.6f) && d.To(999) == null, "bone deformers: the steps to each race, from the first one");
        var moved = Vector3.Transform(new Vector3(1, 1, 1), d.To(201)![0]["J_ARM"]);
        Check(Vector3.Distance(moved, new Vector3(0.8f, 0.97f, 0.81f)) < 1e-5f, "bone deformers: a bone's shift and size");
        var random = new Random(9);
        var strange = 0;
        for (var i = 0; i < 3000; i++)
        {
            var bad = i % 3 == 0 ? Races[..random.Next(Races.Length)] : (byte[])Races.Clone();
            if (i % 3 != 0)
                for (var k = 0; k < 4; k++)
                    bad[random.Next(i % 2 == 0 ? 80 : bad.Length)] = (byte)random.Next(256);
            try
            {
                var read = PbdData.Read(bad);
                foreach (ushort race in new ushort[] { 101, 201, 1201 })
                    read.To(race);
            }
            catch (InvalidDataException)
            {
            }
            catch (Exception)
            {
                strange++;
            }
        }
        Check(strange == 0, "bone deformers: a damaged file is only refused");
    }

    // ---------------------------------------------------------------- the layers of a project

    private static void Remap()
    {
        List<SkinGroup> bibo = new() { Skin(OneKey, One) }, other = new() { Skin(TwoKey, Two) }, race = new() { Skin("raen_d|raen_n", One, 1.1f) }, samePath = new() { Skin(OneKey, Two) };
        Layer Flat(string key = OneKey) => new() { GroupKey = key };
        SavedBody Kept(SavedBody b) => JsonConvert.DeserializeObject<SavedBody>(JsonConvert.SerializeObject(b))!;

        var l = Flat();
        var made = Kept(SavedBody.Of(bibo, new[] { l }));
        Check(!SkinRemap.Apply(made, bibo, new[] { l }) && l is { From: "", CheckPlace: false }, "same body: nothing to do");
        Check(SkinRemap.Apply(made, race, new[] { l }) && l is { GroupKey: "raen_d|raen_n", From: "", CheckPlace: false }, "same layout under another name: the layer goes along, and is in its place");
        l = Flat();
        Check(SkinRemap.Apply(made, other, new[] { l }) && l is { GroupKey: TwoKey, CheckPlace: true } && l.From == bibo[0].Layout.Id, "another layout: marked, and known where it comes from");
        var after = Kept(SavedBody.Of(other, new[] { l }, made));
        Check(after.From(l.From) is { Key: OneKey } && after.Skins[0].Key == TwoKey, "another layout: remembered as long as a layer waits");
        var mine = Flat(TwoKey);
        SkinRemap.Apply(after, other, new[] { l, mine });
        Check(l.CheckPlace && l.From.Length > 0 && mine is { From: "", CheckPlace: false }, "another layout: reading again changes nothing, and a new layer is at home");
        Check(SkinRemap.Apply(after, bibo, new[] { l, mine }) && l is { GroupKey: OneKey, From: "", CheckPlace: false } && mine is { GroupKey: OneKey, CheckPlace: true } && mine.From == other[0].Layout.Id, "back on the first body: its layers are in their place again, and the others wait");
        Check(SavedBody.Of(other, new[] { Flat(TwoKey) }, after).Skins.Count == 1, "another layout: forgotten when nobody waits");
        l = Flat();
        Check(!SkinRemap.Apply(made, samePath, new[] { l }) && l is { GroupKey: OneKey, CheckPlace: true } && l.From.Length > 0, "another layout under the same name: it is noticed");
        l = Flat();
        SkinRemap.Apply(made, new[] { Skin(OneKey, One, arms: false) }, new[] { l });
        Check(!l.CheckPlace, "same body under clothes: not taken for another");

        var tiled = Flat();
        tiled.Tiled = true;
        var oil = new Layer { Kind = LayerKind.Material, GroupKey = OneKey };
        SkinRemap.Apply(made, other, new[] { tiled, oil });
        Check(new[] { tiled, oil }.All(x => x is { GroupKey: TwoKey, From: "", CheckPlace: false }), "another layout: a pattern and a material have no place to look at");

        var sticker = new Layer { Mode = PlacementMode.Projected };
        SkinRemap.Apply(made, new[] { Skin("man_d|n", Two, model: "c0101") }, new[] { sticker });
        Check(sticker.CheckPlace && made.From(sticker.From) is { Key: OneKey } && made.ModelFor(made.From(sticker.From)!) == "c0201", "another race: a sticker is marked, and known where it comes from");
        SkinRemap.Apply(made, other, new[] { sticker });
        Check(sticker is { CheckPlace: false, From: "" }, "another race: back on one like the first, it is in its place");

        var old = new SavedBody { Model = "c0201", Skins = new() { new SavedSkin { Key = OneKey, Slots = new() { BodySlot.Body } } } };
        l = Flat();
        SkinRemap.Apply(old, other, new[] { l });
        Check(l is { GroupKey: TwoKey, CheckPlace: true, From: "" }, "project of an earlier version: as before, marked to look at");
        var evil = Kept(new SavedBody { Skins = new() { new SavedSkin { Key = OneKey, Layout = "%%%" }, new SavedSkin { Key = "x", Layout = new string('A', 100000) } } });
        l = Flat();
        SkinRemap.Apply(evil, other, new[] { l });
        Check(l.From.Length == 0, "somebody else's project with a strange layout: as if it said nothing");
        l.From = "f";
        l.CheckPlace = true;
        Placement.ToProjected(l, other[0].Surfaces, Vector3.UnitY);
        Check(l is { From: "", CheckPlace: false }, "put by hand in 3D: it is no longer from another body");
    }

    private static void Files()
    {
        var deforms = PbdData.Read(Races);
        var shape = BodyShape.Of(new[] { OfRace(OneKey, One, "c0201", deforms.To(201)!) }, "Bibo+", deforms, Hangs);
        var bytes = shape.ToBytes();
        var back = BodyShape.FromBytes(bytes);
        Check(back is { Name: "Bibo+", Model: "c0201" } && back.Triangles == shape.Triangles && back.Skins[0].Layout.Id == shape.Skins[0].Layout.Id && back.Skins[0].First![1].Positions.SequenceEqual(shape.Skins[0].First![1].Positions) &&
              back.Skins[0].Surfaces[2].Indices.SequenceEqual(shape.Skins[0].Surfaces[2].Indices) && back.Skins[0].Surfaces[0].Uvs.SequenceEqual(shape.Skins[0].Surfaces[0].Uvs), $"kept body: read back as it was ({bytes.Length / 1024} KB)");
        var random = new Random(2);
        var strange = 0;
        for (var i = 0; i < 150; i++)
        {
            var bad = i % 2 == 0 ? bytes[..random.Next(bytes.Length)] : (byte[])bytes.Clone();
            if (i % 2 != 0)
                for (var k = 0; k < 3; k++)
                    bad[random.Next(bad.Length)] ^= (byte)random.Next(1, 256);
            try { BodyShape.FromBytes(bad); }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or DecoderFallbackException or FormatException or IOException) { }
            catch (Exception) { strange++; }
        }
        Check(strange == 0, "kept body: a damaged one is only refused");

        var dir = Path.Combine(Path.GetTempPath(), "bodies-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BodyStore(dir);
            store.Done.Wait();
            Check(store.Bodies.Count == 0 && store.Named(OneKey) == null, "known bodies: none at first");
            store.Keep(shape);
            store.Keep(Shape(Skin(TwoKey, Two))).Wait();
            var layout = Skin("x", One, 1.1f).Layout;
            Check(store.Bodies.Count == 2 && store.Find(layout, "c0201")?.Name == "Bibo+" && store.Find(Skin("x", Half).Layout, "c0201") == null && store.Named(TwoKey)?.Name == "Test", "known bodies: found by how they are laid out, or by name");
            Check(store.Exactly(shape.Skins[0].Layout.Id) is { Skin: OneKey, Body.Name: "Bibo+" } && store.Exactly("0") == null, "known bodies: found by the mark a layer carries");
            Check(store.Find(layout, "c0101") != null && store.Find(layout, "c0101", true) == null, "known bodies: of another race only when it doesn't matter");
            var naked = BodyShape.Of(new[] { Skin(OneKey, One, arms: false) }, "Bibo+", null, Hangs);
            store.Keep(naked).Wait();
            Check(store.Bodies.Count == 2 && store.Bodies[0] is { Name: "Bibo+" } first && first.Triangles == shape.Triangles && store.Load(first)!.Triangles == shape.Triangles, "known bodies: a reading with less of the body doesn't replace the better one");
            store.Keep(BodyShape.Of(new[] { Skin(OneKey, One, 1.2f) }, "Bibo+", null, Hangs)).Wait();
            Check(store.Bodies.Count == 2 && Math.Abs(store.Load(store.Bodies[0])!.Skins[0].Surfaces[0].Positions.Max(p => p.X) - shape.Skins[0].Surfaces[0].Positions.Max(p => p.X)) > 0.01f, "known bodies: a new shape of the same one does");
            var again = new BodyStore(dir);
            again.Done.Wait();
            Check(again.Bodies.Select(b => b.Name).SequenceEqual(store.Bodies.Select(b => b.Name)), "known bodies: there the next time, in the same order");
            for (var i = 0; i < BodyStore.Most + 3; i++)
                again.Keep(BodyShape.Of(new[] { Skin("b" + i, One, around: 8, tall: 6) }, "Body " + i, null, Hangs));
            again.Done.Wait();
            Check(again.Bodies.Count == BodyStore.Most && Directory.GetFiles(dir).Length == BodyStore.Most && again.Bodies.All(b => b.Name.StartsWith("Body")), "known bodies: only the last ones are kept");
            File.WriteAllBytes(Path.Combine(dir, "x.body"), new byte[] { 1, 2, 3 });
            var third = new BodyStore(dir);
            third.Done.Wait();
            Check(third.Bodies.Count == BodyStore.Most, "known bodies: a damaged one is left out");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class Host : IProjectHost
    {
        public void Repaint() { }
        public void Save() { }
        public void Reloaded() { }
    }

    private static void Exchange()
    {
        Layer a = new() { Name = "a" }, b = new() { Name = "b", From = "f" }, c = new() { Name = "c" };
        var editor = new ProjectEditor(new List<Layer> { a, b, c }, new Host()) { SelectedId = b.Id };
        var b1 = b.Snapshot();
        b1.From = string.Empty;
        editor.Exchange(new[] { (b.Id, (IReadOnlyList<Layer>)new[] { b1, new Layer { Name = "b relief" } }), (Guid.NewGuid(), new[] { new Layer() }) });
        Check(editor.Layers.Select(l => l.Name).SequenceEqual(new[] { "a", "b", "b relief", "c" }) && editor.Selected == b1, "project: each layer's place is taken by what it became");
        Check(editor.Undo() && editor.Layers.Select(l => l.Name).SequenceEqual(new[] { "a", "b", "c" }) && editor.Layers[1].From == "f", "project: one undo brings them back");
    }

    private static void Speed()
    {
        const int big = 2048;
        SkinGroup one = Skin(OneKey, One, around: 100, tall: 100), two = Skin(TwoKey, Two, around: 100, tall: 100);
        var layers = Enumerable.Range(0, 3).Select(_ => (Painted(Painting(One, Colour, 1024)), OneKey)).ToList();
        BodyShape from = Shape(one), to = Shape(two);
        var time = Stopwatch.StartNew();
        var moved = BodyMove.Run(from, to, (_, _) => (big, big), layers);
        time.Stop();
        Check(moved.All(m => m.Into.Count == 1) && time.Elapsed.TotalSeconds < 30, $"speed: three layers over the whole body, {from.Triangles} triangles, {moved[0].Into[0].Image!.Width} px, in {time.ElapsedMilliseconds} ms");
    }

    private static Layer On(this Layer l, string key)
    {
        var c = l.Snapshot();
        c.GroupKey = key;
        return c;
    }
}
