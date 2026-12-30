using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>
/// Light needs two files that agree: a material for skin with light, and a normal map whose alpha says where. With only
/// the first, the whole skin would light up.
/// </summary>
public static class GlowTests
{
    private const int N = 128;

    public static void Run()
    {
        Keys();
        Skins();
        Painting();
        Shapes();
        Together();
        OwnLight();
        Shared();
        Live();
        Saving();
        Preview();
        View();
        OneColour();
        DesignPictures();
        Kept();
        Compressed();
        Bright();
    }

    /// <summary>Light that is far over white: soft at its edges, in the smaller copies and once compressed.</summary>
    private static void Bright()
    {
        const int side = 64;
        const float bright = 19f;
        Check(Enumerable.Range(0, 256).All(v => LightFade.Fade(v / 255f, 0f) == v / 255f) && LightFade.Dazzle(new(1f, 0.5f, 0f)) == 0f && LightFade.Dazzle(new(20f, 3f, 1f)) == bright,
              "bright light: up to 1 it is left as it was painted");
        Check(LightFade.Fade(0f, bright) == 0f && LightFade.Fade(1f, bright) == 1f && Enumerable.Range(0, 256).All(v => MathF.Abs(LightFade.Seen(LightFade.Fade(v / 255f, bright), bright) - v / 255f) < 1e-4f)
              && MathF.Abs(LightFade.Fade(0.5f, bright) * 20f - 0.95f) < 0.01f, "bright light: half of the paint looks like half of the light");

        var half = Builders.Solid(side, side, 255, 255, 255, 128);
        byte At(float power, float glow, float opacity)
        {
            var layer = new Layer { Kind = LayerKind.Color, Mode = PlacementMode.Uv, GroupKey = "a", Center = new(0.5f, 0.5f), Size = Vector2.One, Image = half, Glow = glow, Opacity = opacity, GlowColour = Vector3.One, GlowPower = power };
            var job = TextureJob.Plan(new[] { Skin("a") }, new[] { layer }).Single(j => j.Kind == LayerKind.Normal);
            return Builders.Px(job.Bake(new BakeOptions { GameNormalGreenDown = true }, default), side, side)[3];
        }
        Check(At(1f, 1f, 1f) is 128 && At(20f, 1f, 1f) is 12 && At(20f, 0.05f, 1f) is 6 && At(20f, 0.5f, 1f) is 11 or 12 or 13 && At(20f, 1f, 0.5f) is 11 or 12 or 13, "bright light: its paint fades by how bright it is, with the amount of light it was given");

        Layer Half(float power) => new() { Id = new Guid(1, 2, 3, new byte[8]), Kind = LayerKind.Color, Mode = PlacementMode.Uv, GroupKey = "a", Center = new(0.5f, 0.5f), Size = Vector2.One, Image = half, Glow = 1f, GlowColour = Vector3.One, GlowPower = power };
        var options = new BakeOptions { GameNormalGreenDown = true };
        TileSet Update(LiveBake bake, LayerKind kind, float power)
        {
            var job = TextureJob.Plan(new[] { Skin("a") }, new[] { Half(power) }).Single(j => j.Kind == kind);
            return bake.Update(job.Layers, options.With(false, job.Body, job.Dark));
        }
        LiveBake Live(LayerKind kind)
        {
            var job = TextureJob.Plan(new[] { Skin("a") }, new[] { Half(1f) }).Single(j => j.Kind == kind);
            return new LiveBake(job.Texture.Image, kind, job.Surfaces);
        }
        LiveBake normal = Live(LayerKind.Normal), colour = Live(LayerKind.Color);
        Update(normal, LayerKind.Normal, 1f);
        Update(colour, LayerKind.Color, 1f);
        var was = Builders.Px(normal.Output, side, side)[3];
        Check(Update(normal, LayerKind.Normal, 20f).Any && was == 128 && Builders.Px(normal.Output, side, side)[3] == 12 && !Update(colour, LayerKind.Color, 20f).Any,
              "bright light: moving the brightness repaints the light, and only the light");
        var drawn = Design.Paint(new[] { Skin("a") }, new[] { Half(20f) }, TextureSize.Original).Single(p => p.Light);
        Check(Builders.Px(drawn.Image, side, side)[3] is 127 or 128, "bright light: a design keeps it as it was painted");

        var line = Builders.Solid(side, side, 0, 0, 0, 0);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                var o = (y * side + x) * 4;
                var part = Math.Clamp(3.5f - MathF.Abs(y - 20.3f - x * 0.21f), 0f, 1f);
                (line.Pixels[o], line.Pixels[o + 1], line.Pixels[o + 2]) = ((byte)(128 + 20 * MathF.Sin(x / 9f)), (byte)(128 + 20 * MathF.Cos(y / 7f)), 250);
                line.Pixels[o + 3] = (byte)MathF.Round(255f * LightFade.Fade(part, bright));
            }
        var hard = Builders.Solid(2, 2, 9, 9, 9, 0);
        hard.Pixels[3] = hard.Pixels[7] = 255;
        Check(TexWriter.Downsample(hard.Pixels, 2, 2, bright).Pixels[3] == 12 && TexWriter.Downsample(hard.Pixels, 2, 2).Pixels[3] == 128, "bright light: a smaller copy averages it as it is seen");
        Check(TexWriter.ToBytes(line, bright).AsSpan(0, 80 + side * side * 4).SequenceEqual(TexWriter.ToBytes(line).AsSpan(0, 80 + side * side * 4)) && !TexWriter.ToBytes(line, bright).SequenceEqual(TexWriter.ToBytes(line)),
              "bright light: only the smaller copies of the preview change");

        var tex = Bc7(side, 6, new Random(9));
        Bc7Light.Repair(tex, line, bright);
        var copies = Copies(tex, side);
        var want = line;
        var light = 0f;
        var relief = new List<float>();
        var ghosts = 0;
        for (var c = 0; c < 4; c++)
        {
            var w = want.Width;
            float off = 0f;
            var lit = 0;
            for (var b = 0; b < w * w / 16; b++)
            {
                var texels = Enumerable.Range(0, 16).Select(k => ((b / (w / 4) * 4 + k / 4) * w + b % (w / 4) * 4 + k % 4) * 4).ToArray();
                if (texels.All(t => want.Pixels[t + 3] == 0))
                {
                    ghosts += texels.Count(t => copies[c].Pixels[t + 3] != 0);
                    continue;
                }
                foreach (var t in texels)
                {
                    light = MathF.Max(light, MathF.Abs(LightFade.Seen(copies[c].Pixels[t + 3] / 255f, bright) - LightFade.Seen(want.Pixels[t + 3] / 255f, bright)));
                    if (LightFade.Seen(want.Pixels[t + 3] / 255f, bright) > 0.5f)
                        continue;
                    off += (float)Enumerable.Range(0, 3).Average(k => Math.Abs(copies[c].Pixels[t + k] - want.Pixels[t + k]));
                    lit++;
                }
            }
            relief.Add(off / lit);
            var (px, nw, nh) = TexWriter.Downsample(want.Pixels, w, w, bright);
            want = new RgbaImage { Width = nw, Height = nh, Pixels = px };
        }
        Check(light < 0.25f && ghosts == 0, $"bright light: compressed again, it looks as painted in every copy (at most {light:0.00} off)");
        Check(relief[0] < 1f && relief[1] < 2f && relief[2] < 4f, $"bright light: and the relief stays where the light doesn't hide it ({string.Join(", ", relief.Select(r => r.ToString("0.0")))} of 255 off in each copy)");
        // Relief one way and light the other, in many steps or in few: they can't share theirs.
        int Kinds(int mode, int many)
        {
            var crossed = Builders.Solid(side, side, 0, 0, 250, 0);
            for (var i = 0; i < side * side; i++)
            {
                var (x, y) = (i % 4, i / side % 4);
                crossed.Pixels[i * 4] = (byte)(x < 2 ? 103 : 161);
                crossed.Pixels[i * 4 + 1] = (byte)(x < 2 ? 161 : 103);
                crossed.Pixels[i * 4 + 3] = many == 8 ? (byte)MathF.Round(255f * LightFade.Fade((y * 2 + x % 2) / 14f, bright)) : (byte)(y * 21);
            }
            var made = Bc7(side, 6, new Random(9));
            Bc7Light.Repair(made, crossed, bright);
            var off = TexReader.Read(made).Pixels.Zip(crossed.Pixels, (g, w) => Math.Abs(g - w)).Max();
            return off > 8 ? -off : Enumerable.Range(0, side * side / 16).Count(k => BitOperations.TrailingZeroCount(made[80 + k * 16]) == mode);
        }
        int fours = Kinds(4, 8), fives = Kinds(5, 4);
        Check(fours > 200 && fives > 200, $"bright light: with relief across it, it gets steps of its own ({fours} and {fives} of 256 blocks)");
        var good = Bc7(side, 6, new Random(9));
        var before = (byte[])good.Clone();
        Check(Bc7Light.Repair(good, Copies(good, side)[0], 0f) >= 0 && good.AsSpan(80, side * side).SequenceEqual(before.AsSpan(80, side * side)), "bright light: a block that is already right is not touched");
    }

    /// <summary>A .tex of random BC7 blocks of one mode, with its smaller copies.</summary>
    private static byte[] Bc7(int side, int mode, Random random)
    {
        var levels = (int)MathF.Log2(side) + 1;
        var blocks = Enumerable.Range(0, levels).Sum(l => Math.Max(1, (side >> l) / 4) * Math.Max(1, (side >> l) / 4));
        var tex = new byte[80 + blocks * 16];
        random.NextBytes(tex.AsSpan(80));
        for (var b = 80; b < tex.Length; b += 16)
            tex[b] = (byte)(tex[b] & ~((1 << mode + 1) - 1) | 1 << mode);
        BitConverter.GetBytes(0x6432u).CopyTo(tex, 4);
        BitConverter.GetBytes((ushort)side).CopyTo(tex, 8);
        BitConverter.GetBytes((ushort)side).CopyTo(tex, 10);
        tex[14] = (byte)levels;
        BitConverter.GetBytes(80u).CopyTo(tex, 28);
        return tex;
    }

    private static List<RgbaImage> Copies(byte[] tex, int side)
    {
        var all = new List<RgbaImage>();
        var at = 80;
        for (var s = side; s > 0; s /= 2)
        {
            var one = tex[..80].Concat(tex[at..]).ToArray();
            BitConverter.GetBytes((ushort)s).CopyTo(one, 8);
            BitConverter.GetBytes((ushort)s).CopyTo(one, 10);
            all.Add(TexReader.Read(one));
            at += Math.Max(1, s / 4) * Math.Max(1, s / 4) * 16;
        }
        return all;
    }

    private static void Compressed()
    {
        const int side = 64;
        var random = new Random(4);
        var none = Builders.Solid(side, side, 0, 0, 0, 0);
        // How far the colours may go: nothing where the alpha is on its own, one step where it shares its last bit with them.
        foreach (var (mode, step) in new[] { (4, 0), (5, 0), (6, 1), (7, 4) })
        {
            var tex = Bc7(side, mode, random);
            var before = Copies(tex, side);
            var specks = Bc7Light.Repair(tex, none, null);
            var after = Copies(tex, side);
            var moved = before.Zip(after, (a, b) => a.Pixels.Zip(b.Pixels, (x, y) => Math.Abs(x - y)).Where((_, i) => i % 4 != 3).Max()).Max();
            Check(specks > 300 && before.All(i => i.Pixels.Where((_, k) => k % 4 == 3).Any(a => a > 0)) && after.All(i => i.Pixels.Where((_, k) => k % 4 == 3).All(a => a == 0)),
                  $"compressed light, mode {mode}: dark again where it was, also in the {after.Count - 1} smaller copies");
            Check(moved <= step, $"compressed light, mode {mode}: the relief stays (at most {moved} of 255)");
            Check(Bc7Light.Repair(tex, none, null) == 0, $"compressed light, mode {mode}: nothing left to do the second time");
        }

        var spot = Builders.Solid(side, side, 0, 0, 0, 0);
        spot.Pixels[(21 * side + 32) * 4 + 3] = 255;
        var lit = Bc7(side, 6, random);
        var was = Copies(lit, side);
        Bc7Light.Repair(lit, spot, null);
        var now = Copies(lit, side);
        bool Same(int copy, int x, int y) => Enumerable.Range(0, 64).All(k => (y * 4 + k / 16) * (side >> copy) + x * 4 + k / 4 % 4 is var t && was[copy].Pixels[t * 4 + k % 4] == now[copy].Pixels[t * 4 + k % 4]);
        bool Dark(int copy, int x, int y) => Enumerable.Range(0, 16).All(k => now[copy].Pixels[((y * 4 + k / 4) * (side >> copy) + x * 4 + k % 4) * 4 + 3] == 0);
        Check(Same(0, 8, 5) && Same(1, 4, 2) && Same(2, 2, 1) && Same(3, 1, 0) && Same(4, 0, 0), "compressed light: what has some light is not touched, in any copy");
        Check(Dark(0, 7, 5) && Dark(0, 9, 5) && Dark(0, 8, 6) && Dark(1, 3, 2) && Dark(2, 0, 3), "compressed light: what is around it is dark");

        var plain = TexWriter.ToBytes(Builders.Solid(side, side, 255, 255, 64, 255));
        var copy2 = (byte[])plain.Clone();
        Check(Bc7Light.Repair(plain, none, null) == 0 && plain.SequenceEqual(copy2) && Bc7Light.Repair(new byte[10], none, null) == 0, "compressed light: another kind of file is left alone");
        var opaque = Bc7(side, 1, random);
        Check(Bc7Light.Repair(opaque, none, null) == 0 && Bc7Light.Repair(Bc7(side, 6, random)[..200], none, null) == 0, "compressed light: a block without alpha, or a file cut short, breaks nothing");
    }

    private static uint? TypeOf(byte[] mtrl) => MtrlEditor.Keys(mtrl).Where(k => k.Key == MtrlEditor.SkinTypeKey).Select(k => (uint?)k.Value).SingleOrDefault();

    private static float[]? Emits(byte[] mtrl) => MtrlEditor.Constants(mtrl).Where(c => c.Id == SkinGlow.ColourId).Select(c => c.Values).SingleOrDefault();

    private static byte[] Glowing(params float[] colour) =>
        MtrlEditor.WithKey(MtrlEditor.WithConstants(MaterialTests.Mtrl(false), new Dictionary<uint, float[]?> { [SkinGlow.ColourId] = colour }), MtrlEditor.SkinTypeKey, MtrlEditor.EmissiveSkin);

    private static SkinGroup Skin(string key, byte[]? material = null, RgbaImage? normal = null, string? normalPath = null, BodySlot slot = BodySlot.Body, float x = 0, bool noNormal = false, string? path = null)
    {
        var quad = Builders.Quad();
        return new SkinGroup
        {
            Key = key,
            Diffuse = new SkinTexture { GamePath = key + "_d.tex", Source = "", Role = TextureRole.Diffuse, Image = Builders.Solid(N, N, 100, 100, 100) },
            Normal = noNormal ? null : new SkinTexture { GamePath = normalPath ?? key + "_n.tex", Source = "", Role = TextureRole.Normal, Image = normal ?? Builders.Solid(N, N, 140, 120, 200) },
            Parts = new()
            {
                new SkinPart
                {
                    Slot = slot, ModelGamePath = "", ModelSource = "",
                    Surfaces = new() { new BakeSurface { Positions = quad.Positions.Select(p => p + new Vector3(x, 0, 0)).ToArray(), Normals = quad.Normals, Uvs = quad.Uvs, Indices = quad.Indices } },
                },
            },
            Materials = { new SkinMaterial(path ?? key + ".mtrl", "", material ?? MaterialTests.Mtrl(false)) },
        };
    }

    private static Layer Tattoo(string key, float glow = 1f, RgbaImage? image = null, float at = 0.5f, float size = 0.25f) => new()
    {
        Kind = LayerKind.Color, GroupKey = key, Mode = PlacementMode.Uv, Center = new(at), Size = new(size), Image = image ?? Builders.Solid(16, 16, 10, 10, 10), Glow = glow, GlowColour = new(0f, 0.5f, 1f),
    };

    private static Dictionary<string, (TextureJob Job, RgbaImage Image)> Paint(IReadOnlyList<SkinGroup> skins, params Layer[] layers) =>
        TextureJob.Plan(skins, layers).ToDictionary(j => j.Texture.GamePath, j => (j, j.Bake(new BakeOptions(), CancellationToken.None)));

    private static void Keys()
    {
        var body = MaterialTests.Mtrl(true, new byte[32]);
        var changed = MtrlEditor.WithKey(body, MtrlEditor.SkinTypeKey, MtrlEditor.EmissiveSkin);
        Check(TypeOf(changed) == MtrlEditor.EmissiveSkin && changed.Length == body.Length && MtrlEditor.WithKey(changed, MtrlEditor.SkinTypeKey, MtrlEditor.BodySkin).SequenceEqual(body),
              "material key: changed in its place, and back");
        var face = MaterialTests.Mtrl(true, new byte[32], null);
        var added = MtrlEditor.WithKey(face, MtrlEditor.SkinTypeKey, MtrlEditor.BodySkin);
        Check(TypeOf(face) == null && added.SequenceEqual(body), "material key: a face has none, and adding it gives the same file as one that came with it");
        Check(BitConverter.ToUInt16(added, 4) == added.Length && MtrlReader.Read(added) is { IsSkin: true, Textures.Count: 3 }, "material key: the file's size and textures stay right");
    }

    private static void Skins()
    {
        Check(SkinGlow.Block(Skin("a")) == GlowBlock.None && SkinGlow.Block(Skin("a", MaterialTests.Mtrl(false, null, null))) == GlowBlock.None, "light: a body can have it, and a face, whose material has no kind");
        GlowBlock Of(string race, uint type) => SkinGlow.Block(Skin("a", MaterialTests.Mtrl(false, null, type), path: $"chara/human/{race}/obj/body/b0001/material/v0001/mt_{race}b0001_b.mtrl"));
        Check(Of("c1501", MtrlEditor.HrothgarSkin) == GlowBlock.Fur && Of("c1601", MtrlEditor.HrothgarSkin) == GlowBlock.Fur, "light: not where the game keeps the fur of a Hrothgar");
        Check(Of("c0101", MtrlEditor.HrothgarSkin) == GlowBlock.None && Of("c1501", MtrlEditor.BodySkin) == GlowBlock.None, "light: but on other races with that kind of skin (TBSE), and on a Hrothgar with a body without fur");
        Check(SkinGlow.Block(Skin("a", noNormal: true)) == GlowBlock.NoRelief && SkinGlow.Block(Skin("a", new byte[12])) == GlowBlock.NoMaterial, "light: not without a normal map, nor with a damaged material");
        Check(SkinGlow.Own(Skin("a")) == null && SkinGlow.Own(Skin("a", Glowing(0, 0, 0))) == null && SkinGlow.Own(Skin("a", Glowing(float.NaN, 1, 1))) == null, "light: a skin has none of its own by default, nor in black");
        var own = SkinGlow.Own(Skin("a", Glowing(4f, 1f, 0f)));
        Check(own is { Power: 4f } o && Vector3.Distance(o.Colour, new(1f, 0.5f, 0f)) < 1e-4f && Vector3.Distance(o.Value, new(4f, 1f, 0f)) < 1e-4f, "light: read as a colour and how bright it is");
        Check(Layer.LightOf(new(2f, -1f, 0.5f), 1000f) == new Vector3(Layer.GlowPowerMax, 0f, 0.25f * Layer.GlowPowerMax), "light: colour and brightness stay in range");
    }

    private static void Painting()
    {
        var skins = new[] { Skin("a") };
        var made = Paint(skins, Tattoo("a"));
        var (job, normal) = made["a_n.tex"];
        Check(Builders.Px(normal, 64, 64) is [140, 120, 200, 255] && Builders.Px(normal, 10, 10) is [140, 120, 200, 0], "light: only where the layer is; the relief and the skin colour stay as they were");
        Check(job.Lit && Vector3.Distance(job.Light, new(0f, 0.25f, 1f)) < 1e-5f, "light: and it says which");
        Check(Builders.Px(made["a_d.tex"].Image, 64, 64) is [10, 10, 10, 255], "light: the layer is painted as well");
        Check(!Paint(skins, Tattoo("a", 0)).ContainsKey("a_n.tex"), "light: a layer without it leaves the normal map alone");

        var only = Tattoo("a");
        only.GlowOnly = true;
        Check(Paint(skins, only).Keys.SequenceEqual(new[] { "a_n.tex" }), "only light: its colour is not painted");
        only.Glow = 0;
        Check(Paint(skins, only).Keys.SequenceEqual(new[] { "a_d.tex" }), "only light: without light, the colour is painted again");

        var plan = MaterialJob.Plan(skins, new[] { Tattoo("a") }, null, new Dictionary<string, Vector3> { ["A_N.tex"] = new(1, 2, 3) }.ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase));
        Check(TypeOf(plan["a.mtrl"]) == MtrlEditor.EmissiveSkin && Emits(plan["a.mtrl"])!.SequenceEqual(new[] { 1f, 2f, 3f }), "light: the material is for skin with light, in its colour");
        Check(MaterialJob.Plan(skins, new[] { Tattoo("a") }).Count == 0, "light: no material without a normal map that says where");
    }

    private static void Shapes()
    {
        var skins = new[] { Skin("a") };
        byte Light(Layer l) => Builders.Px(Paint(skins, l)["a_n.tex"].Image, 64, 64)[3];
        var half = Tattoo("a", 0.5f);
        Check(Light(half) is 127 or 128, "light: its amount is how strong it is");
        half.Opacity = 0.5f;
        Check(Light(half) is 63 or 64, "light: and fades with the layer");
        var parts = Tattoo("a", image: Builders.Solid(16, 16, 128, 128, 128));
        Check(Light(parts) == 255, "light: all of the picture, whatever its colour");
        parts.GlowFrom = GlowSource.LightParts;
        Check(Light(parts) is > 120 and < 136, "light: or by how light it is");
        parts.Tint = new(1, 1, 1, 1);
        parts.TintMode = TintMode.Replace;
        Check(Light(parts) == 255, "light: as light as it is painted, not as it was");
        var two = Paint(skins, Tattoo("a", 0.4f), Tattoo("a", 0.7f), Tattoo("a", 0.5f));
        Check(Builders.Px(two["a_n.tex"].Image, 64, 64)[3] is 178 or 179, "light: where two layers meet, the strongest");
        var ring = Builders.Solid(64, 64, 10, 10, 10, 0);
        for (var i = 0; i < 64 * 64; i++)
            if (Vector2.Distance(new(i % 64, i / 64), new(32)) < 20)
                ring.Pixels[i * 4 + 3] = 255;
        var raised = Tattoo("a", image: ring);
        raised.InkRelief = 2f;
        var both = Paint(skins, raised)["a_n.tex"];
        Check(both.Job.Lit && Enumerable.Range(0, N * N).Any(i => both.Image.Pixels[i * 4] != 140) && Builders.Px(both.Image, 64, 64)[3] == 255, "light: with raised ink, both go in the normal map");
        var clear = Tattoo("a", image: Builders.Solid(16, 16, 255, 255, 255, 0));
        var empty = Paint(skins, clear)["a_n.tex"];
        Check(!empty.Job.Lit && empty.Image.Pixels.SequenceEqual(skins[0].Normal!.Image.Pixels), "light: a layer with nothing painted yet leaves the normal map as it was, alpha too");
    }

    private static void Together()
    {
        var skins = new[] { Skin("a") };
        var wet = new Layer { Kind = LayerKind.Material, Finish = FinishKind.Wet, Opacity = 0.3f, GroupKey = "a" };
        var lights = new Dictionary<string, Vector3> { ["a_n.tex"] = new(1, 0, 0) };
        var both = MaterialJob.Plan(skins, new[] { wet }, null, lights)["a.mtrl"];
        var values = MtrlEditor.Constants(both).ToDictionary(c => c.Id, c => c.Values);
        Check(TypeOf(both) == MtrlEditor.EmissiveSkin && values[SkinFinish.TileAlpha][0] == 0.3f && values[SkinFinish.TileIndex][0] == SkinFinish.DropsTile && Emits(both)![0] == 1f, "light: and wet skin at once");
        Check(TypeOf(MaterialJob.Plan(skins, new[] { wet })["a.mtrl"]) == MtrlEditor.BodySkin, "wet skin alone keeps the kind of skin");
    }

    private static void OwnLight()
    {
        var mask = Builders.Solid(N, N, 140, 120, 200, 0);
        for (var i = 0; i < N; i++)
            mask.Pixels[i * 4 + 3] = 90;
        var skins = new[] { Skin("a", Glowing(1, 1, 1), mask) };
        var made = Paint(skins, Tattoo("a"))["a_n.tex"];
        Check(made.Job is { Lit: true, Dark: false } && Builders.Px(made.Image, 64, 64)[3] == 255 && Builders.Px(made.Image, 64, 0)[3] == 90 && Builders.Px(made.Image, 5, 60)[3] == 0, "a skin with light of its own keeps it, and more is added");
        var full = new[] { Skin("a", Glowing(1, 1, 1)) };
        var again = Paint(full, Tattoo("a"))["a_n.tex"];
        Check(again.Job.Lit && again.Image.Pixels.SequenceEqual(full[0].Normal!.Image.Pixels), "a skin that is all light can still change its colour");
        Check(!Paint(new[] { Skin("a", Glowing(0, 0, 0)) }, Tattoo("a"))["a_n.tex"].Image.Pixels.Where((_, i) => i % 4 == 3).Take(N).Any(v => v != 0), "a skin made for light but in black starts from none");
    }

    /// <summary>Two skins with the same normal map: its alpha means light for both, or for neither.</summary>
    private static void Shared()
    {
        SkinGroup a = Skin("a", normalPath: "n.tex"), b = Skin("b", MaterialTests.Mtrl(false, null, null), normalPath: "n.tex");
        var lit = Paint(new[] { a, b }, Tattoo("a"));
        Check(lit["n.tex"].Job.Lit, "shared normal map: lit");
        var plan = MaterialJob.Plan(new[] { a, b }, Array.Empty<Layer>(), null, new Dictionary<string, Vector3> { ["n.tex"] = Vector3.One });
        Check(plan.Count == 2 && plan.Values.All(m => TypeOf(m) == MtrlEditor.EmissiveSkin), "shared normal map: the materials of both skins change");
        var fur = Skin("f", MaterialTests.Mtrl(false, null, MtrlEditor.HrothgarSkin), normalPath: "n.tex", path: "chara/human/c1501/obj/body/b0001/material/v0001/f.mtrl");
        Check(Paint(new[] { a, fur }, Tattoo("a")).Keys.SequenceEqual(new[] { "a_d.tex" }), "shared normal map: no light when one of them can't have it, and the colour is painted");
        var sticker = new Layer { Kind = LayerKind.Color, Mode = PlacementMode.Projected, Image = Builders.Solid(16, 16, 255, 0, 0), Origin = new(0.5f, -0.5f, 0), WorldSize = new(0.2f), Depth = 0.1f, Glow = 1f };
        var two = Paint(new[] { Skin("torso"), Skin("feet", slot: BodySlot.Feet, x: 50) }, sticker);
        Check(two["torso_n.tex"].Job.Lit && !two["feet_n.tex"].Job.Lit, "a sticker in 3D: only the skin it is on has light");
    }

    private static void Live()
    {
        const int N = 512;
        var skin = Skin("a", normal: Builders.Solid(N, N, 140, 120, 200));
        var surfaces = skin.Surfaces.ToList();
        var from = skin.Normal!.Image;
        var canvas = PaintCanvas.Blank(LayerKind.Color, N, N);
        var glow = new Layer { Kind = LayerKind.Color, GroupKey = "a", Painted = true, Center = new(0.5f), Size = Vector2.One, Image = canvas, Glow = 1f };
        var bump = new Layer { Kind = LayerKind.Normal, GroupKey = "a", Center = new(0.3f), Size = new(0.2f), Image = Builders.Solid(8, 8, 180, 128, 255) };
        var layers = new List<Layer> { glow, bump };
        var live = new LiveBake(from, LayerKind.Normal, surfaces);
        var shown = (byte[])from.Pixels.Clone();
        void Compare(string what, bool lit, int most = 64)
        {
            var job = TextureJob.Plan(new[] { skin }, layers.Select(l => l.Snapshot()).ToList()).SingleOrDefault(j => j.Kind == LayerKind.Normal);
            var tiles = live.Update(job?.Layers ?? new(), new BakeOptions { Dark = job?.Dark == true });
            foreach (var (x0, y0, x1, y1) in tiles.Rects())
                for (var y = y0; y <= y1; y++)
                    live.Output.Pixels.AsSpan((y * N + x0) * 4, (x1 - x0 + 1) * 4).CopyTo(shown.AsSpan((y * N + x0) * 4));
            var whole = job?.Bake(new BakeOptions(), CancellationToken.None) ?? from;
            Check(live.Output.Pixels.SequenceEqual(whole.Pixels) && shown.SequenceEqual(whole.Pixels) && live.Lit == lit && (job?.Lit ?? false) == lit && tiles.Count <= most,
                  $"live light, {what}: the same as painting it all, and says what changed ({tiles.Count} squares)");
        }
        void Stroke(float x, bool erase = false)
        {
            glow.Image = PaintCanvas.Copy(glow.Image!);
            new PaintStroke(glow.Image, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, erase).To(new(x, 0.6f), new(0.05f));
        }
        Compare("nothing painted yet", false);
        Stroke(0.2f);
        Compare("first stroke", true);
        Stroke(0.8f);
        Compare("second stroke", true, 16);
        bump.Strength = 0.5f;
        Compare("relief changed under it", true);
        glow.Glow = 0.5f;
        Compare("less light", true);
        glow.GlowColour = new(1, 0, 0);
        Compare("another colour", true, 0);
        glow.Visible = false;
        Compare("hidden", false);
        glow.Visible = true;
        Compare("shown again", true);
        glow.Image = PaintCanvas.Blank(LayerKind.Color, N, N);
        Compare("all erased", false);
        Stroke(0.5f);
        glow.Glow = 0;
        Compare("light turned off", false);
        layers.Clear();
        Compare("no layers", false);
        Check(live.Output.Pixels.SequenceEqual(from.Pixels) && !live.Changed, "live light: without layers, the normal map as it was");

        var cancelled = new LiveBake(from, LayerKind.Normal, surfaces);
        glow.Glow = 1;
        var job = TextureJob.Plan(new[] { skin }, new[] { glow }).Single(j => j.Kind == LayerKind.Normal);
        try { cancelled.Update(job.Layers, new BakeOptions { Dark = true }, new CancellationToken(true)); } catch (OperationCanceledException) { }
        cancelled.Update(job.Layers, new BakeOptions { Dark = true });
        Check(cancelled.Output.Pixels.SequenceEqual(job.Bake(new BakeOptions(), CancellationToken.None).Pixels), "live light: a cancelled paint is finished by the next one");
    }

    private static BodyScan Scan(params SkinGroup[] skins) => new() { Groups = skins.ToList(), Notes = new(), Collection = Guid.NewGuid(), CollectionName = "" };

    /// <summary>In what goes to the game, a material for light always comes with a normal map that is dark where nothing was painted.</summary>
    private static bool Agree(BodyScan scan, IReadOnlyDictionary<string, byte[]> textures, IReadOnlyDictionary<string, byte[]> materials) =>
        scan.Groups.All(g =>
        {
            var glows = materials.TryGetValue(g.Materials[0].GamePath, out var m) && TypeOf(m) == MtrlEditor.EmissiveSkin;
            var dark = textures.TryGetValue(g.Normal!.GamePath, out var n) && n[3] == 0;
            return glows == dark;
        });

    private static void Saving()
    {
        var scan = Scan(Skin("torso"), Skin("feet", slot: BodySlot.Feet, x: 50));
        var painter = new Painter(new Configuration { TextureSize = TextureSize.Balanced }, new LivePreview(), () => false);
        PaintedSkin Save(params Layer[] layers) => painter.PaintForSave(scan, layers).GetAwaiter().GetResult();
        bool Right(PaintedSkin s) => Agree(scan, s.Textures.ToDictionary(t => t.Job.Texture.GamePath, t => t.Image.Pixels), s.Materials);
        var made = Save(Tattoo("torso"));
        Check(made.Textures.Select(t => t.Job.Texture.GamePath).SequenceEqual(new[] { "torso_d.tex", "torso_n.tex" }) && made.Materials.Keys.SequenceEqual(new[] { "torso.mtrl" }) && Right(made),
              "saving: the material goes with its normal map");
        Check(made.Textures[1].Image.Width == N * 2, "saving: at the size chosen");
        var sticker = new Layer { Kind = LayerKind.Color, Mode = PlacementMode.Projected, Image = Builders.Solid(16, 16, 255, 0, 0), Origin = new(0.5f, -0.5f, 0), WorldSize = new(0.2f), Depth = 0.1f, Glow = 1f };
        made = Save(sticker);
        Check(made.Textures.Count == 2 && made.Materials.Count == 1 && Right(made), "saving: a sticker changes nothing of the skins it is not on");
        var clear = Save(Tattoo("torso", image: Builders.Solid(16, 16, 255, 255, 255, 0)));
        Check(clear.Textures.Count == 0 && clear.Materials.Count == 0, "saving: nothing when nothing was painted");
        var broken = Scan(Skin("x", new byte[12]));
        Check(painter.PaintForSave(broken, new[] { Tattoo("x") }).GetAwaiter().GetResult() is { Textures.Count: 1, Materials.Count: 0 }, "saving: with a damaged material, only the colour");
    }

    private static void Preview()
    {
        var scan = Scan(Skin("torso"), Skin("feet", slot: BodySlot.Feet, x: 50));
        var preview = new LivePreview();
        var painter = new Painter(new Configuration { TextureSize = TextureSize.Original }, preview, () => false);
        void Settle(params Layer[] layers)
        {
            painter.MarkDirty();
            var seen = preview.Shown;
            for (var i = 0; i < 600 && preview.Shown == seen; i++)
            {
                painter.Tick(scan, layers);
                Thread.Sleep(5);
            }
        }
        var tattoo = Tattoo("torso");
        Settle(tattoo);
        Check(preview.Materials.Count == 1 && preview.Textures.Count == 2 && Agree(scan, preview.Textures, preview.Materials), "preview: the material and its normal map go together");
        Check(painter.Light(scan.Groups[0]) is { } light && Vector3.Distance(light, new(0f, 0.25f, 1f)) < 1e-5f && painter.Light(scan.Groups[1]) == null && painter.Light(scan.Groups[0], true) == null,
              "preview: the window knows the light of each skin, and that before there was none");
        var weights = painter.Weigh(new[] { tattoo });
        Check(weights?[0].Textures.Count == 2 && weights[0].Bytes > weights[0].Textures.Sum(t => t.Bytes), "weight: the normal map and the material of the light count");
        tattoo.GlowColour = new(1, 0, 0);
        Settle(tattoo);
        Check(Emits(preview.Materials["torso.mtrl"])!.SequenceEqual(new[] { 1f, 0f, 0f }) && painter.Light(scan.Groups[0]) == new Vector3(1, 0, 0), "preview: another colour changes the material");
        tattoo.Glow = 0;
        Settle(tattoo);
        Check(preview.Materials.Count == 0 && preview.Textures.Keys.SequenceEqual(new[] { "torso_d.tex" }) && painter.Light(scan.Groups[0]) == null
              && painter.Display(scan.Groups[0].Normal!)!.Pixels.SequenceEqual(scan.Groups[0].Normal!.Image.Pixels), "preview: without light, all as it was");
    }

    private static void View()
    {
        Check(SoftRenderer.Lit(new(100, 50, 0), Vector3.Zero) == new Vector3(100, 50, 0), "3D: no light, no change");
        var lit = SoftRenderer.Lit(new(0, 0, 0), new(0.25f, 1f, 9f));
        Check(MathF.Abs(lit.X - 127.5f) < 0.01f && lit.Y == 255f && lit.Z == 255f, "3D: over black it shows the colour that was chosen");

        var scene = RenderScene.Of(new[] { (new[] { Builders.Quad() }.AsEnumerable(), 0) });
        var cam = OrbitCamera.Fit(scene.Min, scene.Max);
        var mask = Builders.Solid(64, 64, 128, 128, 255, 0);
        for (var y = 0; y < 64; y++)
            for (var x = 0; x < 32; x++)
                mask.Pixels[(y * 64 + x) * 4 + 3] = 255;
        RenderMaps Maps(Vector3? light) => new(new RgbaImage?[] { Builders.Solid(64, 64, 20, 20, 20) }, new RgbaImage?[] { mask }, Array.Empty<RgbaImage?>(), true, null) { Lights = new[] { light } };
        RenderFrame Drawn(RenderMaps maps)
        {
            var f = new RenderFrame(scene, 200, 200);
            SoftRenderer.Look(f, maps, cam, 200, 200);
            SoftRenderer.Paint(f, maps);
            return f;
        }
        byte[] Draw(RenderMaps maps) => Drawn(maps).Rgba;
        var dark = Draw(Maps(null));
        var blue = Drawn(Maps(new(0, 0, 1)));
        int litRight = 0, darkRight = 0, wrong = 0;
        for (var i = 0; i < 200 * 200; i++)
        {
            // The quad goes from 0 to 1 as its texture does; the edges of the lit half are blended.
            if (!blue.Pick(i % 200, i / 200, out var at, out _) || at.X is < 0.03f or > 0.97f or > 0.47f and < 0.53f)
                continue;
            var more = blue.Rgba[i * 4 + 2] - dark[i * 4 + 2];
            if (Math.Abs(blue.Rgba[i * 4] - dark[i * 4]) > 1 || at.X < 0.5f != more > 100 || at.X > 0.5f && more != 0)
                wrong++;
            else if (at.X < 0.5f)
                litRight++;
            else
                darkRight++;
        }
        Check(wrong == 0 && litRight > 1000 && darkRight > 1000, $"3D: lit only where the alpha says, in its colour ({wrong} wrong)");

        var view = new LiveView();
        var frame = new RenderFrame(scene, 200, 200);
        var still = Maps(new(0, 0, 1));
        view.Draw(frame, false, still, cam, 200, 200);
        Check(!view.Draw(frame, true, still, cam, 200, 200) && view.Draw(frame, true, still with { Lights = new Vector3?[] { new(1, 0, 0) } }, cam, 200, 200)
              && frame.Rgba.SequenceEqual(Draw(Maps(new(1, 0, 0)))), "3D: another colour is drawn again though no texture changed");
    }

    private static void OneColour()
    {
        var skins = new[] { Skin("a"), Skin("b", x: 50) };
        Layer low = Tattoo("a"), top = Tattoo("a"), other = Tattoo("b"), plain = Tattoo("a", 0);
        top.GlowColour = new(1, 0, 0);
        top.GlowPower = 2;
        Check(Paint(skins, low, top, plain)["a_n.tex"].Job.Light == new Vector3(2, 0, 0), "one light for each skin: that of the topmost layer that has it");
        top.Visible = false;
        Check(Paint(skins, low, top)["a_n.tex"].Job.Light.Z == 1f, "one light for each skin: hidden layers don't count");
        top.Visible = true;
        var all = new[] { low, top, other, plain };
        Check(TextureJob.SameLight(skins, all, low).SetEquals(new[] { low.Id, top.Id }) && TextureJob.SameLight(skins, all, other).SetEquals(new[] { other.Id }) && TextureJob.SameLight(skins, all, plain).SetEquals(new[] { plain.Id }),
              "one light for each skin: known which layers share it");
        low.Visible = top.Visible = false;
        Check(TextureJob.SameLight(skins, all, low).SetEquals(new[] { low.Id, top.Id }) && !low.Visible, "one light for each skin: hidden layers share it too, and stay hidden");
        low.Visible = top.Visible = true;
        var sticker = new Layer { Kind = LayerKind.Color, Mode = PlacementMode.Projected, Image = Builders.Solid(16, 16, 255, 0, 0), Origin = new(0.5f, -0.5f, 0), WorldSize = new(0.2f), Depth = 0.1f, Glow = 1f };
        Check(TextureJob.SameLight(skins, new[] { low, top, sticker }, low).Contains(sticker.Id), "one light for each skin: stickers placed in 3D too");
    }

    private static void DesignPictures()
    {
        var skin = Skin("a");
        var glow = Tattoo("a", 0.6f);
        glow.GlowOnly = true;
        var made = Design.Paint(new[] { skin }, new[] { glow }, TextureSize.Original).ToList();
        Check(made is [{ Light: true, Kind: LayerKind.Color }] && Builders.Px(made[0].Image, 64, 64) is [0, 128, 255, 153] && Builders.Px(made[0].Image, 5, 5) is [0, 0, 0, 0], "design: the light is one more picture, in its colour");
        var again = new Layer { Kind = LayerKind.Color, GroupKey = "a", Center = new(0.5f), Size = Vector2.One, Image = made[0].Image, Glow = 1f, GlowOnly = true };
        Check(Paint(new[] { skin }, again)["a_n.tex"].Image.Pixels.Zip(Paint(new[] { skin }, glow)["a_n.tex"].Image.Pixels).Max(p => Math.Abs(p.First - p.Second)) <= 1, "design: put back on a layer that gives off light, it is the same");
        glow.GlowOnly = false;
        Check(Design.Paint(new[] { skin }, new[] { glow }, TextureSize.Original).Select(p => p.Light).SequenceEqual(new[] { false, true }), "design: next to its colour, and no empty relief");
    }

    private static void Kept()
    {
        var layer = new Layer { Glow = 0.4f, GlowFrom = GlowSource.LightParts, GlowOnly = true, GlowColour = new(0.1f, 0.2f, 0.3f), GlowPower = 7f, Lights = true };
        var json = JsonConvert.SerializeObject(layer);
        var back = JsonConvert.DeserializeObject<Layer>(json)!;
        Check(LayerLook.Stored(layer, back) && back.GlowPower == 7f && !back.Lights && !json.Contains("\"Lights\""), "light is saved with the layer");
        Check(JsonConvert.DeserializeObject<Layer>("{}") is { Glow: 0f, GlowOnly: false, GlowPower: 1f }, "projects from before have no light");
        layer.GlowPower = float.PositiveInfinity;
        layer.Glow = float.NaN;
        layer.GlowFrom = (GlowSource)9;
        LayerCheck.Repair(layer);
        Check(layer is { GlowPower: 1f, Glow: 0f, GlowFrom: GlowSource.Shape }, "light from a damaged project is repaired");
    }
}
