using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

internal static class MakeupTests
{
    private const string Face = "chara/human/c0801/obj/face/f0001/", Base = Face + "texture/c0801f0001_fac_base.tex", Mask = Face + "texture/c0801f0001_fac_mask.tex";

    /// <summary>A bare face with soft shading, and the same one with a dark patch, a half-clear blush and a white dot.</summary>
    private static RgbaImage Bare(int side = 64) => Draw(side, (x, y) => ((byte)(190 + x * 20 / side), (byte)(150 + y * 20 / side), 120, 255));

    private static RgbaImage Draw(int side, Func<int, int, (byte R, byte G, byte B, byte A)> at)
    {
        var img = Builders.Solid(side, side, 0, 0, 0);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                var (r, g, b, a) = at(x, y);
                var o = (y * side + x) * 4;
                (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]) = (r, g, b, a);
            }
        return img;
    }

    private static RgbaImage Made(RgbaImage bare)
    {
        var img = new RgbaImage { Width = bare.Width, Height = bare.Height, Pixels = (byte[])bare.Pixels.Clone() };
        void Paint(int x0, int y0, int x1, int y1, Vector3 c, float a)
        {
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                    for (var k = 0; k < 3; k++)
                    {
                        var o = (y * img.Width + x) * 4 + k;
                        img.Pixels[o] = (byte)MathF.Round(img.Pixels[o] + (c[k] - img.Pixels[o]) * a);
                    }
        }
        Paint(8, 8, 24, 16, new Vector3(20, 10, 30), 1f);
        Paint(30, 30, 50, 44, new Vector3(220, 60, 90), 0.5f);
        Paint(10, 50, 14, 54, new Vector3(255, 255, 255), 1f);
        return img;
    }

    private static int Worst(RgbaImage a, RgbaImage b)
    {
        var worst = 0;
        for (var i = 0; i < a.Pixels.Length; i++)
            if (i % 4 != 3)
                worst = Math.Max(worst, Math.Abs(a.Pixels[i] - b.Pixels[i]));
        return worst;
    }

    private static RgbaImage Fade(RgbaImage img, float by)
    {
        var px = (byte[])img.Pixels.Clone();
        for (var i = 3; i < px.Length; i += 4)
            px[i] = (byte)MathF.Round(px[i] * by);
        return new RgbaImage { Width = img.Width, Height = img.Height, Pixels = px };
    }

    public static void RunExtract()
    {
        RgbaImage bare = Bare(), made = Made(bare);
        var colour = MakeupExtract.Colour(made, bare, 0);
        Check(Worst(MakeupExtract.Over(colour, bare), made) <= 1, "make-up: taken out and put back, it is the same face");
        Check(Builders.Px(colour, 60, 5)[3] == 0 && Builders.Px(colour, 12, 12)[3] > 200 && Builders.Px(colour, 40, 36)[3] is > 40 and < 200, "make-up: clear on bare skin, solid on the liner, soft on the blush");
        var half = MakeupExtract.Over(Fade(colour, 0.5f), bare);
        int now = Builders.Px(half, 12, 12)[0], from = Builders.Px(bare, 12, 12)[0], to = Builders.Px(made, 12, 12)[0];
        Check(Math.Abs(now - (from + to) / 2) <= 2, "make-up: half its opacity is halfway to the bare skin");
        Check(Worst(MakeupExtract.Over(MakeupExtract.Colour(made, bare, 3), bare), made) <= 6, "make-up: the limit of the settings keeps what can be seen");

        var speckled = Draw(64, (x, y) => ((byte)(Builders.Px(bare, x, y)[0] + (x + y) % 2 * 3), Builders.Px(bare, x, y)[1], 120, 255));
        Check(!MakeupExtract.Covers(MakeupExtract.Colour(speckled, bare, 3)), "make-up: the speckles of a compressed texture are not make-up");

        var pale = Draw(64, (x, y) => ((byte)(Builders.Px(bare, x, y)[0] * 0.8f), (byte)(Builders.Px(bare, x, y)[1] * 0.85f), (byte)(120 * 0.9f), 255));
        var palest = Made(pale);
        var toned = MakeupExtract.Colour(palest, MakeupExtract.MatchTone(bare, palest), 4);
        Check(Builders.Px(toned, 60, 5)[3] < 6 && Builders.Px(toned, 12, 12)[3] > 200, "make-up: another skin tone is not taken for make-up");

        var pieces = MakeupExtract.Split(colour, new Func<float, float, float>[] { (_, v) => Math.Clamp(1.4f - v * 3, 0, 1), (_, v) => 0, (_, v) => 1 - Math.Clamp(1.4f - v * 3, 0, 1) });
        var again = pieces.Aggregate(bare, (under, p) => MakeupExtract.Over(p, under));
        Check(Worst(again, made) <= 3, "make-up: its parts, one over another, give the whole back also where they meet");

        var cut = Draw(64, (x, y) => (made.Pixels[(y * 64 + x) * 4], made.Pixels[(y * 64 + x) * 4 + 1], made.Pixels[(y * 64 + x) * 4 + 2], (byte)(x > 52 ? 0 : 255)));
        Check(!MakeupExtract.IsOverlay(cut, bare) && !MakeupExtract.IsOverlay(cut) && !MakeupExtract.IsOverlay(made, bare), "make-up: a whole face cut out along the skin is still a whole face");
        Check(MakeupExtract.IsOverlay(colour, bare) && MakeupExtract.IsOverlay(colour), "make-up: make-up on a clear background is used as it is");

        var flat = Builders.Solid(32, 32, 128, 128, 255);
        var bump = Builders.Solid(32, 32, 128, 128, 255);
        for (var i = 0; i < 32 * 32; i++)
            if (i % 32 is > 8 and < 20)
                bump.Pixels[i * 4] = 180;
        Check(MakeupExtract.Relief(flat, flat, 3) == null, "make-up: the same relief adds nothing");
        var relief = MakeupExtract.Relief(bump, flat, 3)!;
        Check(Builders.Px(relief, 14, 5)[3] == 255 && Math.Abs(Builders.Px(relief, 14, 5)[0] - 180) <= 2 && Builders.Px(relief, 28, 5)[3] == 0, "make-up: only the relief that changes");
        Check(MakeupExtract.Channel(bump, flat, MaskChannel.Red, 4) is { } red && Builders.Px(red, 14, 5) is [180, 180, 180, 255] && MakeupExtract.Channel(bump, flat, MaskChannel.Green, 4) == null,
              "make-up: a shine layer only for the channels that change");
    }

    private static SkinGroup Group(RgbaImage worn, string key = "face") => new()
    {
        Key = key,
        Diffuse = new SkinTexture { GamePath = Base, Source = Base, Role = TextureRole.Diffuse, Image = worn },
        Parts = new() { new SkinPart { Slot = BodySlot.Face, ModelGamePath = Face + "model/c0801f0001_fac.mdl", ModelSource = "x", Surfaces = new() { Builders.Quad() } } },
    };

    /// <summary>A face whose model has two eyes, around the liner of <see cref="Made"/> and far from it.</summary>
    private static MakeupWork Eyed(RgbaImage worn, RgbaImage colour)
    {
        var face = Group(worn);
        var quad = face.Surfaces.First();
        Vector3 At(float u, float v) => quad.Positions[0] + (quad.Positions[1] - quad.Positions[0]) * u + (quad.Positions[3] - quad.Positions[0]) * v;
        LookPart Eye(EyeSide side, Vector3 at) => new()
        {
            Source = LookSource.Face, ModelGamePath = "m", MaterialGamePath = "i", Side = side, Material = new LookMaterial { Shader = "iris.shpk" },
            Surfaces = new() { new BakeSurface { Positions = new[] { at, at, at }, Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ }, Uvs = new Vector2[3], Indices = new[] { 0, 1, 2 } } },
        };
        var map = FaceMap.Build(face, new[] { Eye(EyeSide.Left, At(0.2f, 0.2f)), Eye(EyeSide.Right, At(-0.3f, 0.2f)) });
        return new MakeupWork(face, map, null, new("c0801f0001", Base, new(() => worn), new(() => null), new(() => null)), new MakeupPictures { Colour = colour, Texture = true });
    }

    public static void RunWork()
    {
        RgbaImage bare = Bare(), made = Made(bare);
        GameFace Game() => new("c0801f0001", Base, new(() => bare), new(() => null), new(() => null));
        MakeupWork Work(RgbaImage worn, RgbaImage colour, bool texture = true, string key = "face")
        {
            var face = Group(worn, key);
            return new MakeupWork(face, FaceMap.Build(face, Array.Empty<LookPart>()), null, Game(), new MakeupPictures { Colour = colour, Texture = texture });
        }

        var fresh = Work(bare, made);
        var layers = fresh.Layers(new MakeupChoices { Threshold = 0 });
        Check(!fresh.Wearing && fresh.ComparedWith(new()) == MakeupCompare.Game && layers.Count == 1 && layers[0].Part == MakeupPart.Rest, "make-up: on a clean face, one layer of make-up");
        Check(Worst(MakeupExtract.Over(layers[0].Image, bare), made) <= 1, "make-up: the layer gives the mod's look");

        var worn = Work(made, made);
        layers = worn.Layers(new MakeupChoices { Threshold = 0, Bare = worn.Wearing });
        Check(worn.Wearing && layers.Count == 2 && layers[0].Part == MakeupPart.Bare, "make-up: when it is worn already, the bare face goes under it");
        Check(Worst(MakeupExtract.Over(layers[1].Image, MakeupExtract.Over(layers[0].Image, made)), made) <= 1 &&
              Worst(MakeupExtract.Over(Fade(layers[1].Image, 0), MakeupExtract.Over(layers[0].Image, made)), bare) == 0, "make-up: at 0 % the worn make-up is gone");

        var clear = Draw(64, (x, y) => (made.Pixels[(y * 64 + x) * 4], made.Pixels[(y * 64 + x) * 4 + 1], made.Pixels[(y * 64 + x) * 4 + 2], 0));
        Check(!Work(bare, clear).Overlay && Worst(MakeupExtract.Over(Work(bare, clear).Layers(new MakeupChoices { Threshold = 0 })[0].Image, bare), made) <= 1,
              "make-up: the alpha of a game texture does not hide anything");

        var overlay = MakeupExtract.Colour(made, bare, 0);
        var loose = Work(bare, overlay, false);
        var first = loose.Layers(new MakeupChoices { ByParts = false })[0].Image;
        Check(loose.Overlay && !ReferenceEquals(first.Pixels, loose.Layers(new MakeupChoices { ByParts = false })[0].Image.Pixels) && first.Pixels.SequenceEqual(overlay.Pixels),
              "make-up: added twice, each one has its own picture");

        var sides = Work(Builders.Solid(128, 64, 200, 160, 120), made, true, FaceSplit.TextureRoot + "c0801f0001/skin");
        if (Group(bare, FaceSplit.TextureRoot + "c0801f0001/skin").SidesSplit)
        {
            var wide = sides.Layers(new MakeupChoices { Threshold = 0 })[0].Image;
            Check(wide.Width == 128 && wide.Height == 64 && Builders.Px(wide, 12, 12).SequenceEqual(Builders.Px(wide, 76, 12)), "make-up: on a face with each side apart, it goes on both");
        }
        else
            Check(false, "make-up: the split face of the test is not one");

        Check(fresh.Apart(new()) <= 1 && Work(bare, Draw(64, (x, y) => ((byte)(x * 4), (byte)(y * 4), (byte)((x ^ y) * 4), 255))).Apart(new()) > MakeupWork.MaxApart,
              "make-up: a texture with another layout is noticed");
        fresh.Preview(new MakeupChoices(), true);
        var same = Work(bare, bare);
        same.Preview(new MakeupChoices(), false);
        Check(!fresh.Empty && same.Empty && same.Layers(new MakeupChoices()).Count == 0, "make-up: no make-up, no layers");

        var whole = Work(bare, clear).Layers(new MakeupChoices { Whole = true, Bare = true });
        Check(whole.Count == 1 && whole[0].Part == MakeupPart.Face && Worst(whole[0].Image, made) == 0 && whole[0].Image.Pixels[3] == 255, "make-up: the whole face comes as it is, in one solid layer");
        Check(!loose.KeepsWhole(new MakeupChoices { Whole = true }), "make-up: make-up alone has no whole face to bring");

        var parts = Eyed(bare, made);
        var soft = new MakeupChoices { Threshold = 0, EyesStrength = 0.25f, LipsStrength = 0.5f, RestStrength = 1f };
        layers = parts.Layers(soft);
        Check(layers.Select(l => l.Part).SequenceEqual(new[] { MakeupPart.Eyes, MakeupPart.Rest }), "make-up: the eyes in a layer of their own");
        var put = layers.Aggregate(bare, (under, l) => MakeupExtract.Over(Fade(l.Image, soft.Strength(l.Part)), under));
        Check(Worst(parts.Preview(soft, false), put) <= 1, "make-up: the preview is what the layers give, each with its strength");
        var none = parts.Preview(soft with { EyesStrength = 0 }, false);
        Check(Math.Abs(Builders.Px(none, 12, 12)[0] - Builders.Px(bare, 12, 12)[0]) <= 1 && Math.Abs(Builders.Px(none, 40, 36)[0] - Builders.Px(made, 40, 36)[0]) <= 1,
              "make-up: softening the eyes leaves the rest as it was");

        var list = new List<Layer> { new() { Name = "tattoo" } };
        var ed = new ProjectEditor(list, new Host());
        ed.AddBelow(new[] { new Layer { Name = "bare" }, new Layer { Name = "eyes" } });
        Check(string.Join(",", list.Select(l => l.Name)) == "bare,eyes,tattoo" && ed.Selected!.Name == "eyes", "make-up: a bare face goes under everything else");
        ed.Undo();
        Check(list.Count == 1 && list[0].Name == "tattoo", "make-up: undone in one step");
    }

    private sealed class Host : IProjectHost
    {
        public void Repaint() { }
        public void Save() { }
        public void Reloaded() { }
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data);
            }
        return ms.ToArray();
    }

    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    private static byte[] Png(int w, int h)
    {
        var d = new byte[40];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }.CopyTo(d, 0);
        (d[18], d[19], d[22], d[23]) = ((byte)(w >> 8), (byte)w, (byte)(h >> 8), (byte)h);
        return d;
    }

    /// <summary>A file as the game's own archives keep it, in one stored block.</summary>
    private static byte[] Packed(byte[] data)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        foreach (var v in new[] { 128, 2, data.Length, 0, 0, 1, 0 })
            w.Write(v);
        w.Write((ushort)(16 + data.Length));
        w.Write((ushort)data.Length);
        w.Write(new byte[128 - ms.Position]);
        foreach (var v in new[] { 16, 0, 32000, data.Length })
            w.Write(v);
        w.Write(data);
        w.Write(new byte[256]);
        return ms.ToArray();
    }

    public static void RunMods()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bodystudio-makeup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string Save(string name, byte[] data)
            {
                var file = Path.Combine(dir, name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, data);
                return file;
            }
            byte[] a = TexWriter.ToBytes(Builders.Solid(8, 8, 1, 2, 3)), b = TexWriter.ToBytes(Builders.Solid(8, 8, 9, 2, 3));

            var old = Zip(("meta.json", Text("{\"FileVersion\":3,\"Name\":\"Old mod\"}")),
                          ("default_mod.json", Text("{\"Files\":{}}")),
                          ("group_001_look.json", Text($"{{\"Name\":\"Look\",\"Type\":\"Single\",\"Options\":[{{\"Name\":\"Off\",\"Files\":{{}}}},{{\"Name\":\"Dark\",\"Files\":{{\"{Base}\":\"dark\\\\a.tex\",\"{Base.Replace("0801", "1801")}\":\"dark\\\\b.tex\"}}}},{{\"Name\":\"Light\",\"Files\":{{\"{Base}\":\"b.tex\",\"{Mask}\":\"m.tex\"}}}}]}}")),
                          ("group_002_finish.json", Text($"{{\"Name\":\"Finish\",\"Options\":[{{\"Name\":\"Glossy\",\"Files\":{{\"{Mask}\":\"gloss.tex\"}}}}]}}")),
                          ("dark/a.tex", a), ("dark/b.tex", b), ("b.tex", b), ("m.tex", a), ("gloss.tex", b));
            using (var pack = ModPack.Open(new[] { Save("old.pmp", old) }))
            {
                var looks = MakeupFinder.Find(pack, "c1801f0001");
                Check(pack.Name == "Old mod" && looks.Count == 2 && looks[0].Name == "Look: Dark" && looks[0].Colours.Count == 2 && looks[0].Colour.For("c1801f0001") && looks[0].Colour.File.Read()!.SequenceEqual(b),
                      "mods: a Penumbra pack's options, with the texture of the chosen face first");
                var light = looks[1];
                Check(light.Own(light.Colour, TextureRole.Mask)?.File.Name == "m.tex" && looks[0].Own(looks[0].Colours[1], TextureRole.Mask) == null &&
                      looks[0].With(looks[0].Colours[1], TextureRole.Mask).Count == 2, "mods: the shine of the option goes with it, the ones of other options can be chosen");
            }

            byte[] New(string name, byte[] tex) => Zip(("meta.json", Text($"{{\"FileVersion\":4,\"Name\":\"{name}\",\"DefaultData\":{{\"Files\":{{\"{Base}\":\"chara\\\\Same.tex\"}}}}}}")), ("chara/Same.tex", tex));
            using (var pack = ModPack.Open(new[] { Save("both.zip", Zip(("Sub/one.pmp", New("One", a)), ("Sub/two.pmp", New("Two", b)), ("Sub/photo.png", Png(1920, 1080)), ("Loose/c0801f0002_fac_base.png", Png(1024, 2048)), ("Loose/broken.pmp", Text("no")))) }))
            {
                var looks = MakeupFinder.Find(pack, "c0801f0001");
                Check(looks.Count == 4 && looks[0].Name == "One" && looks[1].Name == "Two" && looks[0].Colour.File.Read()!.SequenceEqual(a) && looks[1].Colour.File.Read()!.SequenceEqual(b),
                      "mods: newer Penumbra packs (all in meta.json) inside a zip, each with its own file of the same name");
                Check(looks[2].Colour.Faces is ["c0801f0002"] && !looks[2].Photo && looks[3].Photo && looks[3].Name == "photo", "mods: loose textures by name, and the photo last");
                Check(pack.Problems.Count == 1 && pack.Problems[0].StartsWith("broken.pmp", StringComparison.Ordinal), "mods: a broken pack does not stop the others");
            }

            var data = Packed(a);
            var list = $"{{\"Name\":\"Tex\",\"SimpleModsList\":[{{\"FullPath\":\"{Base}\",\"ModOffset\":0,\"ModSize\":{data.Length}}}]}}";
            using (var pack = ModPack.Open(new[] { Save("t.ttmp2", Zip(("TTMPL.mpl", Text(list)), ("TTMPD.mpd", data))) }))
                Check(pack.Name == "Tex" && pack.Files is [{ GamePath: Base } f] && f.Read()!.SequenceEqual(a), "mods: a TexTools pack");

            const string own = "chara/bunny/face.tex";
            Save("mod/secret.tex", a);
            var folder = Path.Combine(dir, "mod", "in");
            Save("mod/in/meta.json", Text("{\"FileVersion\":3,\"Name\":\"Folder\"}"));
            Save("mod/in/default_mod.json", Text($"{{\"Files\":{{\"{Face}material/mt_c0801f0001_fac_a.mtrl\":\"m.mtrl\",\"{own}\":\"t.tex\",\"chara/common/texture/decal_face/_decal_7.tex\":\"p.tex\",\"{Mask}\":\"..\\\\secret.tex\",\"chara/weapon/x.tex\":\"t.tex\"}}}}"));
            Save("mod/in/m.mtrl", Builders.Mtrl("skin.shpk", (own, 0x115306BE, false)));
            Save("mod/in/t.tex", b);
            Save("mod/in/p.tex", a);
            using (var pack = ModPack.Open(new[] { folder }))
            {
                var looks = MakeupFinder.Find(pack, "c0801f0001");
                Check(looks.Count == 2 && looks[0].Colour.File.GamePath == own && looks[0].Colour.For("c0801f0001") && looks[1].Colour.FacePaint, "mods: a texture the face's material names, and a face paint");
                Check(pack.Files.First(x => x.GamePath == Mask).Read() == null, "mods: nothing is read outside the mod's folder");
            }
            Check(MakeupFinder.Mentioned("{\"Files\":{\"chara\\/human\\/c0801\\/obj\\/face\\/f0001\\/texture\\/c0801f0001_fac_base.tex\":1}}") && !MakeupFinder.Mentioned("{\"chara/human/c0801/obj/body/b0001/texture/x.tex\":1}"),
                  "mods: the ones with faces are told from the rest");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
