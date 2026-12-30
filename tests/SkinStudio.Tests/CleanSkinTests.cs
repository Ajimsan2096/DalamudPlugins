using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Erasing a tattoo that is part of the skin, by bringing out the skin without it.</summary>
public static class CleanSkinTests
{
    private const int N = 64;
    private const string Colour = "chara/body/skin_d.tex", Relief = "chara/body/skin_n.tex", Shine = "chara/body/skin_s.tex";

    public static void Run()
    {
        Painting();
        PictureTip();
        Tone();
        Light();
        Live();
        Finding();
        OfTheGame();
        Keeping();
    }

    /// <summary>A skin with something in every channel, and a tattoo in the middle if asked for.</summary>
    private static RgbaImage Skin(int seed, bool tattoo, int size = N)
    {
        var px = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var o = (y * size + x) * 4;
                var on = tattoo && x >= size / 4 && x < size * 3 / 4 && y >= size / 4 && y < size * 3 / 4;
                for (var c = 0; c < 4; c++)
                    px[o + c] = (byte)(on ? 90 + c * 11 : 120 + (x + y * 2 + c * 7 + seed) % 20);
            }
        return new RgbaImage { Width = size, Height = size, Pixels = px };
    }

    private static SkinTexture Texture(string path, string source, TextureRole role, RgbaImage image, bool overlay = false) =>
        new() { GamePath = path, Source = source, Role = role, Image = image, Overlay = overlay };

    private static SkinGroup Worn(string root, string mod = "Tattooed", string reliefMod = "Tattooed", string model = "/mods/Body/m.mdl", BodySlot slot = BodySlot.Body, bool overlay = false) => new()
    {
        Key = Colour + "|" + Relief,
        Diffuse = Texture(Colour, Path.Combine(root, mod, "d.tex"), TextureRole.Diffuse, Skin(0, true), overlay),
        Normal = Texture(Relief, Path.Combine(root, reliefMod, "n.tex"), TextureRole.Normal, Skin(1, true)),
        Mask = Texture(Shine, Path.Combine(root, mod, "s.tex"), TextureRole.Mask, Skin(2, true)),
        Parts = new() { new SkinPart { Slot = slot, ModelGamePath = "m.mdl", ModelSource = model, Surfaces = new() { Builders.Quad() } } },
    };

    private static Layer Restoring(LayerKind kind, RgbaImage clean, Func<int, int, byte>? shown = null)
    {
        var l = CleanSkinFinder.LayerOf(Worn("/mods"), kind, "clean", "clean.tex", clean.Width, clean.Height);
        l.Image = clean;
        if (shown != null)
            for (var y = 0; y < l.Mask!.Height; y++)
                for (var x = 0; x < l.Mask.Width; x++)
                    l.Mask.Alpha[y * l.Mask.Width + x] = shown(x, y);
        return l;
    }

    private static int Furthest(RgbaImage a, RgbaImage b, Func<int, bool> where) =>
        Enumerable.Range(0, a.Pixels.Length).Where(where).Select(i => Math.Abs(a.Pixels[i] - b.Pixels[i])).DefaultIfEmpty(0).Max();

    private static void Painting()
    {
        var quad = new List<BakeSurface> { Builders.Quad() };
        foreach (var kind in new[] { LayerKind.Color, LayerKind.Normal, LayerKind.Mask })
        {
            RgbaImage worn = Skin(3, true), clean = Skin(3, false);
            var hidden = Baker.Bake(worn, kind, quad, new[] { Restoring(kind, clean) });
            Check(hidden.Pixels.AsSpan().SequenceEqual(worn.Pixels), $"clean skin ({kind}): nothing changes until the brush is used");

            var left = Baker.Bake(worn, kind, quad, new[] { Restoring(kind, clean, (x, _) => (byte)(x < N / 2 ? 255 : 0)) });
            // The colour of a skin keeps its alpha; the other textures have something in it.
            bool Counts(int i) => kind != LayerKind.Color || i % 4 != 3;
            Check(Furthest(left, clean, i => i / 4 % N < N / 2 - 1 && Counts(i)) <= 1, $"clean skin ({kind}): where it is painted, the skin is the clean one, in every channel");
            Check(Furthest(left, worn, i => i / 4 % N > N / 2) == 0, $"clean skin ({kind}): and next to it nothing changes, tattoo included");

            var half = Baker.Bake(worn, kind, quad, new[] { Restoring(kind, clean, (_, _) => 128) });
            var middle = (N / 2 * N + N / 2) * 4;
            int low = Math.Min(worn.Pixels[middle], clean.Pixels[middle]), high = Math.Max(worn.Pixels[middle], clean.Pixels[middle]);
            Check(half.Pixels[middle] > low && half.Pixels[middle] < high, $"clean skin ({kind}): a soft brush mixes both");

            var empty = Skin(3, false);
            for (var o = 3; o < empty.Pixels.Length; o += 4)
                empty.Pixels[o] = 0;
            var full = Baker.Bake(worn, kind, quad, new[] { Restoring(kind, empty, (_, _) => 255) });
            Check(Furthest(full, empty, Counts) <= 1, $"clean skin ({kind}): one with an empty alpha comes out whole");

            var small = Baker.Bake(worn, kind, quad, new[] { Restoring(kind, WorkSize.Resize(clean, N / 2, N / 2), (_, _) => 255) });
            Check(Furthest(small, clean, i => i / 4 % N is > 8 and < N - 8 && i / 4 / N is > 8 and < N - 8 && Counts(i)) <= 20, $"clean skin ({kind}): of another size, it goes to the same place");
        }

        var ink = new Layer { Image = Builders.Solid(4, 4, 255, 0, 0), Center = new Vector2(0.5f), Size = Vector2.One, GroupKey = "g" };
        var over = Baker.Bake(Skin(3, true), LayerKind.Color, quad, new[] { Restoring(LayerKind.Color, Skin(3, false), (_, _) => 255), ink });
        Check(Builders.Px(over, 30, 30).Take(3).SequenceEqual(new byte[] { 255, 0, 0 }), "clean skin: a new tattoo stays on top of it");

    }

    /// <summary>With the picture tip of a brush library, on a mask smaller than the skin, as with real skins.</summary>
    private static void PictureTip()
    {
        const int size = 256;
        RgbaImage worn = Skin(3, true, size), clean = Skin(3, false, size);
        var l = Restoring(LayerKind.Color, clean);
        l.Mask = new LayerMask { Width = size / 2, Height = size / 2, Alpha = new byte[size * size / 4] };
        var tip = new BrushStamp { Width = 64, Height = 64, Alpha = Enumerable.Range(0, 64 * 64).Select(i => (byte)(MathF.Pow(i % 64 - 31.5f, 2) + MathF.Pow(i / 64 - 31.5f, 2) < 1000 ? 255 : 0)).ToArray() };
        var stroke = new MaskStroke(l.Mask, false, new BrushSettings(BrushTip.Image, 0.6f, 1f, 0.15f, 1, tip));
        stroke.To(new Vector2(0.4f, 0.5f), new Vector2(0.12f));
        stroke.To(new Vector2(0.6f, 0.5f), new Vector2(0.12f));
        var after = Baker.Bake(worn, LayerKind.Color, new List<BakeSurface> { Builders.Quad() }, new[] { l });
        bool On(int i) => i / 4 % size is > 110 and < 146 && i / 4 / size is > 118 and < 138 && i % 4 != 3;
        Check(Furthest(after, clean, On) <= 1 && Furthest(after, worn, On) > 10, "clean skin: a picture tip erases the tattoo in one stroke");
    }

    private static void Tone()
    {
        var quad = new List<BakeSurface> { Builders.Quad() };
        var l = Restoring(LayerKind.Color, Skin(3, false), (_, _) => 255);
        l.Brightness = 0.2f;
        Check(Builders.Px(Baker.Bake(Skin(3, true), LayerKind.Color, quad, new[] { l }), 30, 30)[0] > Skin(3, false).Pixels[(30 * N + 30) * 4] + 10, "clean skin: its tone can be matched to the skin");
    }

    private static void Light()
    {
        var quad = new List<BakeSurface> { Builders.Quad() };
        var l = Restoring(LayerKind.Normal, Skin(3, false), (_, _) => 255);
        var dark = Baker.Bake(Skin(3, true), LayerKind.Normal, quad, new[] { l }, null, new BakeOptions().With(false, null, true));
        Check(Enumerable.Range(0, N * N).All(i => dark.Pixels[i * 4 + 3] == 0), "clean skin: its alpha is not light on a skin where only what is painted gives it off");
    }

    private static void Live()
    {
        var quad = new List<BakeSurface> { Builders.Quad() };
        foreach (var kind in new[] { LayerKind.Color, LayerKind.Normal, LayerKind.Mask })
        {
            RgbaImage worn = Skin(3, true, 256), clean = Skin(3, false, 256);
            var l = Restoring(kind, clean);
            var live = new LiveBake(worn, kind, quad);
            live.Update(new[] { l.Snapshot() }, new BakeOptions());
            foreach (var erase in new[] { false, true })
            {
                var mask = l.Mask!.Clone();
                var stroke = new MaskStroke(mask, erase, 1f, 0.5f);
                stroke.To(new Vector2(0.4f), new Vector2(erase ? 0.05f : 0.2f));
                stroke.To(new Vector2(0.6f), new Vector2(erase ? 0.05f : 0.2f));
                l.Mask = mask;
                live.Update(new[] { l.Snapshot() }, new BakeOptions());
            }
            var whole = Baker.Bake(worn, kind, quad, new[] { l });
            Check(live.Output.Pixels.AsSpan().SequenceEqual(whole.Pixels) && !whole.Pixels.AsSpan().SequenceEqual(worn.Pixels), $"clean skin ({kind}): what the brush shows is what is saved");
        }
    }

    private static void Finding()
    {
        var root = Path.Combine(Path.GetTempPath(), "bodystudio-clean-" + Guid.NewGuid().ToString("N"));
        try
        {
            string Mod(string folder, string json, params (string Name, RgbaImage Image)[] files)
            {
                var dir = Path.Combine(root, folder);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "meta.json"), $"{{\"FileVersion\":3,\"Name\":\"{folder} mod\"}}");
                File.WriteAllText(Path.Combine(dir, "default_mod.json"), "{\"Files\":{}}");
                File.WriteAllText(Path.Combine(dir, "group_001_skin.json"), json);
                foreach (var (name, image) in files)
                    File.WriteAllBytes(Path.Combine(dir, name), TexWriter.ToBytes(image));
                return dir;
            }
            static string Option(string name, string d, string? n = null) => $"{{\"Name\":\"{name}\",\"Files\":{{\"{Colour}\":\"{d}\"{(n == null ? "" : $",\"{Relief}\":\"{n}\"")}}}}}";
            var tattooed = Mod("Tattooed", $"{{\"Name\":\"Skin\",\"Options\":[{Option("Tattoo", "d.tex", "n.tex")},{Option("None", "clean.tex", "cn.tex")},{Option("None, again", "clean.tex")}]}}",
                               ("d.tex", Skin(0, true)), ("n.tex", Skin(1, true)), ("clean.tex", Skin(0, false)), ("cn.tex", Skin(1, false)));
            var skin = Worn(root);
            using (var pack = ModPack.Open(new[] { tattooed }))
            {
                var found = CleanSkinFinder.In(pack, skin, root);
                Check(found.Count == 2, "finding: each skin of a mod once, however many options use it");
                Check(found[1].Relief?.Name == "cn.tex" && found[1].Shine == null, "finding: with the relief of its own option");
                CleanSkin? Compared(int i) => CleanSkinFinder.Compare(skin, found[i], TexReader.Read(found[i].Colour.Read()!), pack.Name);
                Check(Compared(0) == null, "finding: the skin that is worn is not offered");
                Check(Compared(1) is { Option: "Skin: None", Mod: "Tattooed mod" }, "finding: the option without the tattoo is, with its name");
                Check(CleanSkinFinder.In(pack, Worn(root, reliefMod: "Muscles"), root)[1].Relief == null, "finding: a relief of another mod has nothing to do with the tattoo, and is left alone");
                Check(CleanSkinFinder.In(pack, Worn("/elsewhere"), root)[1].Relief == null, "finding: nor one that nobody knows where it is from");
            }

            var json = File.ReadAllText(Path.Combine(tattooed, "group_001_skin.json"));
            Check(CleanSkinFinder.Mentions(json, Colour.ToUpperInvariant()) && CleanSkinFinder.Mentions(json.Replace("/", "\\/"), Colour) && !CleanSkinFinder.Mentions(json, Shine), "finding: only mods for this texture are opened");

            var loose = Path.Combine(root, "loose.tex");
            File.WriteAllBytes(loose, TexWriter.ToBytes(Skin(0, false)));
            using (var pack = ModPack.Open(new[] { loose }))
                Check(CleanSkinFinder.In(pack, skin, root).Count == 0 && CleanSkinFinder.In(pack, skin, root, true).Count == 1, "finding: a loose picture counts only when it is the user who opens it");

            float Same(RgbaImage picture) => CleanSkinFinder.Compare(Fine(root), Files(picture), picture, "m")!.Same;
            var alike = Same(Skin(0, false));
            Check(alike is > 0.65f and < 0.85f && Same(Builders.Solid(N, N, 10, 20, 30)) < 0.01f, $"finding: the skin under the tattoo is the most like the one that is worn ({alike:0.00})");
            Check(Same(Skin(0, false, N * 2)) >= 0f && CleanSkinFinder.Compare(skin, Files(skin.Diffuse!.Image), Builders.Solid(N, N / 2, 1, 2, 3), "m") == null,
                  "finding: another size is fine, another shape is not this texture");

            var marked = CleanSkinFinder.Compare(skin, Files(Skin(0, false)), Skin(0, false), "m")!.Changes;
            Check(Builders.Px(marked, N / 2, N / 2)[0] == 255 && Builders.Px(marked, 3, 3)[0] < 80, "finding: what a skin can erase is marked, and only that");

            // A mole painted with Body Studio over a tattooed skin: the most alike is the tattooed one.
            CleanSkin Alike(string mod, float same) => new() { Mod = mod, Option = "", Colour = Files(Skin(0, false)).Item1, Same = same, Thumb = marked, Changes = marked };
            var both = new[] { Alike("Body", 0.92f), Alike("Tattoo", 0.99f), Alike("Other", 0.4f) };
            var order = CleanSkinFinder.Order(both, true);
            Check(order[0] is { Skin.Mod: "Body", PaintedOn: false } && order[^1] is { Skin.Mod: "Tattoo", PaintedOn: true }, "finding: under a mod saved here, the skin it was painted on goes last and is told apart");
            Check(CleanSkinFinder.Order(both, false)[0] is { Skin.Mod: "Tattoo", PaintedOn: false } && CleanSkinFinder.Order(both.Take(1), true)[0] is { PaintedOn: false }, "finding: otherwise the most alike goes first");
            var again = Skin(0, true);
            for (var i = 0; i < again.Pixels.Length; i++)
                again.Pixels[i] = (byte)Math.Min(255, again.Pixels[i] + i % 5);
            Check(CleanSkinFinder.Compare(skin, Files(again), again, "m") == null, "finding: the same skin compressed again is not another skin");
            Check(CleanSkinFinder.Fits(skin) && !CleanSkinFinder.Fits(Worn(root, slot: BodySlot.Face)) && !CleanSkinFinder.Fits(Worn(root, overlay: true)), "finding: not for faces or face paints");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private static (PackFile, PackFile?, PackFile?) Files(RgbaImage picture) => (new PackFile("", Colour, "x.tex", () => TexWriter.ToBytes(picture)), null, null);

    /// <summary>The worn skin with a surface of many triangles, as bodies have.</summary>
    private static SkinGroup Fine(string root)
    {
        const int cells = 40;
        var uv = new List<Vector2>();
        var idx = new List<int>();
        for (var y = 0; y < cells; y++)
            for (var x = 0; x < cells; x++)
            {
                var at = uv.Count;
                uv.AddRange(new[] { new Vector2(x, y) / cells, new Vector2(x + 1, y) / cells, new Vector2(x, y + 1) / cells, new Vector2(x + 1, y + 1) / cells });
                idx.AddRange(new[] { at, at + 1, at + 2, at + 1, at + 3, at + 2 });
            }
        var skin = Worn(root);
        var s = new BakeSurface { Uvs = uv.ToArray(), Indices = idx.ToArray(), Positions = uv.Select(u => new Vector3(u, 0)).ToArray(), Normals = uv.Select(_ => Vector3.UnitZ).ToArray() };
        skin.Parts[0] = new SkinPart { Slot = BodySlot.Body, ModelGamePath = "m.mdl", ModelSource = "m.mdl", Surfaces = new() { s } };
        return skin;
    }

    private static void OfTheGame()
    {
        const string root = "/mods";
        byte[]? Read(string path) => path is Colour or Relief ? TexWriter.ToBytes(Skin(0, false)) : null;
        Check(CleanSkinFinder.OfGame(Worn(root, model: "chara/m.mdl"), root, Read) is { Relief: not null, Shine: null }, "finding: the game's own skin under a mod's, with what the game has of it");
        Check(CleanSkinFinder.OfGame(Worn(root), root, Read) == null, "finding: not when the body is of a mod, that may lay it out in another way");
        Check(CleanSkinFinder.OfGame(Worn(root, model: "chara/m.mdl"), root, _ => null) == null, "finding: nor when the game doesn't have that texture");
    }

    private static void Keeping()
    {
        var l = Restoring(LayerKind.Color, Skin(0, false), (_, _) => 255);
        var read = JsonConvert.DeserializeObject<Layer>(JsonConvert.SerializeObject(l))!;
        Check(read is { Restores: true, Fixed: true } && !LayerLook.Same(read, new Layer()), "clean skin: it is kept with the project, and can't be moved out of its place");
        Check(!Design.Holds(l), "clean skin: it never goes in the design on its own: it is its author's");
        Check(!BodyMove.CanMove(l) && SavedLook.UseOf(new[] { l }) == null, "clean skin: it isn't taken to another body, nor are its settings saved for others");
        var old = l.Mask!;
        CleanSkinFinder.Hide(l);
        Check(!ReferenceEquals(old, l.Mask) && old.Alpha[0] == 255 && l.Mask!.Alpha.All(a => a == 0) && !l.Mask.IsFull, "clean skin: starting again leaves the old mask for undo");
        var elsewhere = new SkinGroup
        {
            Key = "other|n", Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "chara/equipment/e0000/model/c0201e0000_top.mdl", ModelSource = "", Surfaces = new() } },
        };
        SkinRemap.Apply(null, new[] { elsewhere }, new[] { l });
        Check(l.GroupKey == Colour + "|" + Relief && SkinRemap.Lost(l, new[] { elsewhere }), "clean skin: on a body without its skin it is not painted on another");
    }
}
