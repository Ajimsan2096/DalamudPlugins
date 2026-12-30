using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class GroupTests
{
    public static void Run()
    {
        RunGroups();
        RunFolders();
        RunCopy();
        RunPng();
        RunExport();
        RunOverlayAndGuides();
    }

    private static Layer[] Scar(string link, string name = "")
    {
        Layer L(string n, LayerKind k) => new() { Name = n, Kind = k, LinkId = link, LinkName = name, Painted = true };
        return new[] { L("Scar · shine", LayerKind.Mask), L("Scar · colour", LayerKind.Color), L("Scar · relief", LayerKind.Normal) };
    }

    private static void RunGroups()
    {
        var a = Scar("a");
        var b = Scar("b", "Old wound");
        var lone = new Layer { Name = "tattoo" };
        var single = new Layer { Name = "half", LinkId = "c" };
        var list = new[] { a[2], lone, a[0], a[1], b[0], single, b[1], b[2] };
        var rows = LayerGroups.Rows(list);
        Check(rows.Count == 4, "groups: each scar is one row, the others one row each");
        Check(rows[0].IsGroup && rows[0].Layers.Count == 3 && rows[0].Layers[0] == a[2], "groups: a group takes the place of its first layer, with all its layers");
        Check(!rows[1].IsGroup && rows[1].Layers[0] == lone, "groups: a layer alone keeps its place");
        Check(!rows[3].IsGroup && rows[3].Layers[0] == single, "groups: a link with one layer left is a plain row");
        Check(LayerGroups.NameOf(a) == "Scar", "groups: without a name, the name the layers share before ' · '");
        Check(LayerGroups.NameOf(b) == "Old wound", "groups: its own name");
        Check(LayerGroups.NextName(list, "Scar") == "Scar 1", "groups: a new scar is numbered");
        LayerGroups.Rename(a, "Scar 1");
        Check(a.All(l => l.LinkName == "Scar 1") && LayerGroups.NextName(list, "Scar") == "Scar 2", "groups: renaming names every layer; the next number is free");
        LayerGroups.Ungroup(b);
        Check(b.All(l => l.LinkId.Length == 0 && l.LinkName.Length == 0) && LayerGroups.Rows(list).Count(r => r.IsGroup) == 1,
              "groups: ungrouped layers are rows of their own");
    }

    private static void RunFolders()
    {
        var glow = new Layer { Name = "Glow" };
        var tattoo = new Layer { Name = "tattoo" };
        var scar = Scar("s", "Scar 1");
        var list = new[] { glow, tattoo }.Concat(scar).ToList();
        var key = LayerGroups.NewGroup(list, new[] { glow }, "Glow");
        Check(glow.GroupId == key && glow.LinkName == "Glow 1", "folders: a ready-made effect is a numbered group of its own");
        var rows = LayerGroups.Rows(list);
        Check(rows.Count == 3 && rows[0].IsGroup && rows[0].Layers.Single() == glow, "folders: a group with one layer is still a group");
        LayerGroups.Join(tattoo, LayerGroups.Members(list, key));
        Check(LayerGroups.KeyOf(tattoo) == key && tattoo.LinkName == "Glow 1" && tattoo.LinkId.Length == 0 && LayerGroups.Rows(list).Count == 2,
              "folders: a layer put in a group joins it (painted on its own)");
        Check(!LayerGroups.PaintedTogether(LayerGroups.Members(list, key)) && LayerGroups.PaintedTogether(scar), "folders: only a scar's layers are painted together");
        var picture = new Layer { Name = "photo" };
        list.Add(picture);
        LayerGroups.Join(picture, scar);
        Check(LayerGroups.Members(list, "s").Count == 4 && picture.LinkId.Length == 0 && LayerGroups.PaintedTogether(LayerGroups.Members(list, "s")),
              "folders: a picture put in a scar's group sits there, the scar's layers still paint together");
        LayerGroups.Leave(scar[0]);
        Check(LayerGroups.KeyOf(scar[0]).Length == 0 && LayerGroups.Members(list, "s").Count == 3, "folders: a layer taken out is on its own");
        var copies = LayerGroups.Copy(new[] { glow, tattoo });
        Check(copies.All(c => c.GroupId.Length > 0 && c.GroupId != key) && copies[0].GroupId == copies[1].GroupId && copies[0].LinkName == "Glow 1",
              "folders: a copied group is a new group with the same name");
        Check(LayerGroups.NextName(list, "Glow") == "Glow 2", "folders: the next effect gets the next number");
    }

    private static void RunCopy()
    {
        var a = Scar("a", "Scar 1");
        a[2].Image = Builders.Solid(4, 4, 128, 128, 128);
        var copies = LayerGroups.Copy(a);
        Check(copies.Count == 3 && copies.All(c => a.All(o => o.Id != c.Id)), "copy: new layers with new ids");
        Check(copies.Select(c => c.LinkId).Distinct().Count() == 1 && copies[0].LinkId != "a", "copy: a copied group is a new group, painted apart from the original");
        Check(copies.All(c => c.LinkName == "Scar 1") && copies[2].Image == a[2].Image && copies.All(c => c.Painted),
              "copy: the group's name and the painted pictures come along");
        var two = LayerGroups.Copy(a.Concat(Scar("b")));
        Check(two.Select(c => c.LinkId).Distinct().Count() == 2, "copy: two groups stay two groups");
        var plain = LayerGroups.Copy(new[] { new Layer { Name = "x" } });
        Check(plain[0].LinkId.Length == 0, "copy: a layer alone stays alone");
    }

    private static void RunPng()
    {
        var img = new RgbaImage { Width = 3, Height = 2, Pixels = Enumerable.Range(0, 24).Select(i => (byte)(i * 10)).ToArray() };
        var png = PngWriter.Encode(img);
        Check(png.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "png: signature");
        int at = 8;
        byte[]? idat = null;
        bool crcOk = true;
        int w = 0, h = 0;
        while (at < png.Length)
        {
            var len = (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3];
            var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.Skip(at + 8).Take(len).ToArray();
            var crc = (uint)((png[at + 8 + len] << 24) | (png[at + 9 + len] << 16) | (png[at + 10 + len] << 8) | png[at + 11 + len]);
            crcOk &= (PngWriter.Crc(PngWriter.Crc(0xFFFFFFFFu, System.Text.Encoding.ASCII.GetBytes(type)), data) ^ 0xFFFFFFFFu) == crc;
            if (type == "IHDR")
            {
                w = (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
                h = (data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7];
            }
            if (type == "IDAT")
                idat = data;
            at += 12 + len;
        }
        Check(crcOk && w == 3 && h == 2 && idat != null, "png: chunks with their CRC, the size");
        using var z = new ZLibStream(new MemoryStream(idat!), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var back = new byte[24];
        var prev = new byte[12];
        for (var y = 0; y < 2; y++)
            for (var i = 0; i < 12; i++)
            {
                var v = (byte)(bytes[y * 13 + 1 + i] + prev[i]);
                back[y * 12 + i] = v;
                prev[i] = v;
            }
        Check(bytes.Length == 26 && back.SequenceEqual(img.Pixels), "png: the pixels come back exactly");
        Check((PngWriter.Crc(0xFFFFFFFFu, System.Text.Encoding.ASCII.GetBytes("IEND")) ^ 0xFFFFFFFFu) == 0xAE426082u, "png: CRC-32 as PNG's");
    }

    private static void RunExport()
    {
        var height = Builders.Solid(64, 64, PaintCanvas.FlatHeight, PaintCanvas.FlatHeight, PaintCanvas.FlatHeight);
        for (var y = 10; y < 54; y++)
            for (var x = 30; x < 34; x++)
            {
                var o = (y * 64 + x) * 4;
                height.Pixels[o] = height.Pixels[o + 1] = height.Pixels[o + 2] = 200;
            }
        var relief = new Layer { Kind = LayerKind.Normal, Painted = true, FromHeight = true, Image = height };
        var png = LayerExport.Picture(relief)!;
        Check(png.Width == 64 && png.Height == 64, "export: the relief at its size");
        var far = Builders.Px(png, 5, 5);
        Check(far[3] == 0 && far[0] == 128 && far[1] == 128 && far[2] == 255, "export: the flat background is transparent (and flat blue)");
        var edge = Builders.Px(png, 29, 30);
        Check(edge[3] > 200 && edge[0] != 128, "export: the scar's edge is kept, as a normal map");

        var colour = new Layer { Kind = LayerKind.Color, Image = Builders.Solid(8, 8, 255, 255, 255), Tint = new System.Numerics.Vector4(1, 0, 0, 1), TintMode = TintMode.Replace };
        var mask = LayerMask.For(8, 8);
        for (var y = 0; y < mask.Height; y++)
            for (var x = 0; x < mask.Width / 2; x++)
                mask.Alpha[y * mask.Width + x] = 0;
        mask.Revision++;
        colour.Mask = mask;
        var c = LayerExport.Picture(colour)!;
        var left = Builders.Px(c, 0, 4);
        var right = Builders.Px(c, 7, 4);
        Check(left[3] == 0 && right[3] == 255 && right[0] == 255 && right[1] == 0, "export: tinted, and what the eraser hid is transparent");
        Check(LayerExport.Picture(new Layer { Kind = LayerKind.Material }) == null, "export: a material layer has no picture");
        RunExportAdjusted();
    }

    /// <summary>The saved picture against the same layer painted, texel by texel, on a skin of the picture's size.</summary>
    private static void RunExportAdjusted()
    {
        var img = Builders.Solid(64, 64, 200, 40, 40);
        for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
            {
                var o = (y * 64 + x) * 4;
                if (x < 16)
                    (img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2]) = (255, 255, 255);
                if (y > 40)
                    img.Pixels[o + 3] = 120;
            }
        void Same(string what, System.Action<Layer> set, LayerKind kind = LayerKind.Color)
        {
            var l = new Layer { Kind = kind, Image = img, GroupKey = "g|", Center = new(0.5f), Size = System.Numerics.Vector2.One };
            set(l);
            byte grey = 90;
            var tex = new SkinTexture { GamePath = "a.tex", Source = "a.tex", Role = TextureRole.Diffuse, Image = Builders.Solid(64, 64, grey, grey, grey) };
            var shine = new SkinTexture { GamePath = "m.tex", Source = "m.tex", Role = TextureRole.Mask, Image = tex.Image };
            var group = new SkinGroup { Key = "g|", Diffuse = tex, Mask = shine, Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "", ModelSource = "", Surfaces = new() { Builders.Quad() } } } };
            var painted = TextureJob.Plan(new[] { group }, new[] { l }).Single().Bake(new BakeOptions(), default);
            var png = LayerExport.Picture(l)!;
            var worst = 0;
            for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var (skin, px) = (Builders.Px(painted, x, y), Builders.Px(png, x, y));
                    for (var c = 0; c < (kind == LayerKind.Color ? 3 : 1); c++)
                        worst = System.Math.Max(worst, System.Math.Abs(skin[c] - (int)System.MathF.Round(grey + (px[c] - grey) * px[3] / 255f)));
                }
            Check(worst <= 3, $"export: {what}: the picture is what is painted (off by {worst} at most)");
        }
        Same("as it is", _ => { });
        Same("hue", l => l.Hue = 120f);
        Same("saturation, brightness and contrast", l => (l.Saturation, l.Brightness, l.Contrast) = (-0.5f, 0.2f, 0.3f));
        Same("a removed colour", l => (l.RemoveColor, l.KeyColor) = (true, System.Numerics.Vector3.One));
        Same("faded edges", l => l.EdgeFade = 0.3f);
        Same("a fade to one side", l => (l.FadeAmount, l.FadeAngle) = (0.8f, 30f));
        Same("an aged tattoo", l => l.Age = 0.7f);
        Same("solidity", l => l.Solidity = 4f);
        Same("all at once, tinted", l => (l.Hue, l.Age, l.EdgeFade, l.Solidity, l.Tint) = (60f, 0.4f, 0.2f, 2f, new(0.5f, 1f, 0.8f, 0.7f)));
        Same("inverted shine", l => (l.InvertMask, l.Channel) = (true, MaskChannel.Red), LayerKind.Mask);
        var untouched = new Layer { Image = img };
        Check(LayerExport.Picture(untouched)!.Pixels.SequenceEqual(img.Pixels), "export: without adjustments the picture is not touched");
        var clear = Builders.Px(LayerExport.Picture(new Layer { Image = img, RemoveColor = true, KeyColor = System.Numerics.Vector3.One })!, 4, 4);
        Check(clear[3] == 0, "export: the background colour that was removed is transparent");
    }

    private static void RunOverlayAndGuides()
    {
        var before = Builders.Solid(4, 4, 200, 160, 140);
        var after = Builders.Solid(8, 8, 200, 160, 140);
        var o = (3 * 8 + 3) * 4;
        after.Pixels[o] = 40;
        after.Pixels[o + 1] = 20;
        after.Pixels[o + 2] = 20;
        var over = ColourOverlay.Changes(before, after);
        Check(over.Width == 8 && Builders.Px(over, 0, 0)[3] == 0, "colour on top: unchanged skin is transparent (a smaller original is read at the same place)");
        var ink = Builders.Px(over, 3, 3);
        Check(ink[3] == 255 && ink[0] == 40, "colour on top: painted ink shows in its colour");

        var group = new SkinGroup
        {
            Key = "g|",
            Diffuse = new SkinTexture { GamePath = "a.tex", Source = "a.tex", Role = TextureRole.Diffuse, Image = Builders.Solid(8, 8, 0, 0, 0) },
            Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "", ModelSource = "", Surfaces = new() { Builders.Quad() } } },
        };
        var img = Builders.Solid(4, 4, 255, 0, 0);
        var guide = new Layer { Image = img, GroupKey = "g|", Guide = true, InkRelief = 1f };
        var normal = new Layer { Image = img, GroupKey = "g|" };
        Check(guide.IsGuide && TextureJob.Plan(new[] { group }, new[] { guide }).Count == 0, "guides: a guide (and its ink relief) is never painted");
        Check(TextureJob.Plan(new[] { group }, new[] { guide, normal }).Single().Layers.Single() == normal, "guides: other layers are painted as before");
        guide.Mode = PlacementMode.Projected;
        Check(!guide.IsGuide, "guides: only flat on the texture (a sticker on the body is painted)");
    }
}
