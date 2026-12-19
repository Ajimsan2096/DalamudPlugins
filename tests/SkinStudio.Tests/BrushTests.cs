using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Picture tips: stamping them along a stroke, and importing them from painting programs' brush files.</summary>
internal static class BrushTests
{
    // A Procreate brush's settings (NSKeyedArchiver, made with Python's plistlib): name "Chain link", spacing 0.4,
    // jitter 0.5, rotation jitter 1, follows the stroke, size jitter 0.3, 3 stamps, flip jitter.
    private const string ProcreateArchive =
        "YnBsaXN0MDDUAQIDBAUGIyZZJGFyY2hpdmVyWCRvYmplY3RzVCR0b3BYJHZlcnNpb25fEA9OU0tleWVkQXJjaGl2ZXKkBwgcHVUkbnVsbNoJCgsMDQ4PEBESExQVFhcYGRobG1YkY2xhc3NfEBJkeW5hbWljc0ppdHRlclNpemVUbmFtZVpwbG90Sml0dGVyW3Bsb3RTcGFjaW5nWnNoYXBlQ291bnRfEBBzaGFwZUZsaXBYSml0dGVyXXNoYXBlSW52ZXJ0ZWRdc2hhcGVSb3RhdGlvblxzaGFwZVNjYXR0ZXKAAyM/0zMzMzMzM4ACIz/gAAAAAAAAIz/ZmZmZmZmaI0AIAAAAAAAACQgjP/AAAAAAAABaQ2hhaW4gbGlua9IeHyAhWCRjbGFzc2VzWiRjbGFzc25hbWWiISJbU2lsaWNhQnJ1c2hYTlNPYmplY3TRJCVUcm9vdIABEgABhqAACAARABsAJAApADIARABJAE8AZABrAIAAhQCQAJwApwC6AMgA1gDjAOUA7gDwAPkBAgELAQwBDQEWASEBJgEvAToBPQFJAVIBVQFaAVwAAAAAAAACAQAAAAAAAAAnAAAAAAAAAAAAAAAAAAABYQ==";

    public static void Run()
    {
        RunStamps();
        RunHairlines();
        RunTaper();
        RunImport().GetAwaiter().GetResult();
        RunSamples().GetAwaiter().GetResult();
    }

    /// <summary>A tip of <paramref name="w"/>×<paramref name="h"/> painting its left half only (to see turns and flips).</summary>
    private static BrushStamp HalfTip(int w, int h)
    {
        var a = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w / 2; x++)
                a[y * w + x] = 255;
        return new BrushStamp { Name = "half", Width = w, Height = h, Alpha = a };
    }

    private static void RunStamps()
    {
        // Spacing: stamps a tip's size apart leave gaps between square dots.
        var dot = new BrushStamp { Width = 4, Height = 4, Alpha = Enumerable.Repeat((byte)255, 16).ToArray(), Spacing = 2f };
        var canvas = PaintCanvas.Blank(LayerKind.Color, 200, 20);
        var s = new PaintStroke(canvas, new BrushSettings(BrushTip.Image, 1, 1, Stamp: dot), Vector4.One, false);
        for (var x = 0.05f; x <= 0.95f; x += 0.01f)
            s.To(new Vector2(x, 0.5f), new Vector2(2.5f / 200, 2.5f / 20));
        var row = Enumerable.Range(0, 200).Select(x => canvas.Pixels[(10 * 200 + x) * 4 + 3] > 0).ToArray();
        var dots = 0;
        for (var x = 1; x < 200; x++)
            if (row[x] && !row[x - 1])
                dots++;
        // 2.5 px radius: 5 px across, a step of 2 × 5 = 10 px over 180 px.
        Check(dots is >= 15 and <= 20, $"picture tips: stamps are their spacing apart ({dots} dots over 180 px)");

        // A tip painting its top half, following a stroke that goes down: turned 90°, its top is the stroke's right
        // side (+x), so only that side is painted. (Its top half kept upright would cover both sides of the line.)
        var half = HalfTip(8, 8);
        half.Alpha = new byte[64];
        for (var i = 0; i < 32; i++)
            half.Alpha[i] = 255;
        half.FollowStroke = true;
        var c1 = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        var down = new PaintStroke(c1, new BrushSettings(BrushTip.Image, 1, 1, Stamp: half), Vector4.One, false);
        down.To(new Vector2(0.5f, 0.2f), new Vector2(8f / 64));
        down.To(new Vector2(0.5f, 0.8f), new Vector2(8f / 64));
        int left = 0, right = 0;
        for (var y = 20; y < 44; y++)
        {
            for (var x = 24; x < 32; x++)
                left += c1.Pixels[(y * 64 + x) * 4 + 3] > 0 ? 1 : 0;
            for (var x = 32; x < 40; x++)
                right += c1.Pixels[(y * 64 + x) * 4 + 3] > 0 ? 1 : 0;
        }
        Check(right > left * 3, $"picture tips: the tip turns to follow the stroke ({left} left, {right} right)");

        var still = HalfTip(8, 8);
        var c2 = PaintCanvas.Blank(LayerKind.Color, 64, 64);
        var fixedStroke = new PaintStroke(c2, new BrushSettings(BrushTip.Image, 1, 1, Stamp: still), Vector4.One, false);
        fixedStroke.To(new Vector2(0.5f, 0.2f), new Vector2(8f / 64));
        fixedStroke.To(new Vector2(0.5f, 0.8f), new Vector2(8f / 64));
        left = right = 0;
        for (var y = 20; y < 44; y++)
        {
            for (var x = 24; x < 32; x++)
                left += c2.Pixels[(y * 64 + x) * 4 + 3] > 0 ? 1 : 0;
            for (var x = 32; x < 40; x++)
                right += c2.Pixels[(y * 64 + x) * 4 + 3] > 0 ? 1 : 0;
        }
        Check(left > right * 3, $"picture tips: without following, the tip keeps its angle ({left} left, {right} right)");

        // The eraser and the mask brush stamp the same way.
        var mask = LayerMask.For(64, 64);
        new MaskStroke(mask, true, new BrushSettings(BrushTip.Image, 1, 1, Stamp: still)).To(new Vector2(0.5f), new Vector2(8f / 64));
        Check(mask.Alpha[32 * 64 + 28] == 0 && mask.Alpha[32 * 64 + 36] == 255, "picture tips: the eraser hides the tip's shape");

        // Relief: a tip raises its shape on a height canvas.
        var relief = PaintCanvas.Blank(LayerKind.Normal, 64, 64);
        new PaintStroke(relief, new BrushSettings(BrushTip.Image, 1, 1, Stamp: still), Vector4.One, false, true).To(new Vector2(0.5f), new Vector2(8f / 64));
        Check(relief.Pixels[(32 * 64 + 28) * 4] == 255 && relief.Pixels[(32 * 64 + 36) * 4] == PaintCanvas.FlatHeight,
              "picture tips: on a relief layer the tip raises its shape");

        // Scatter and count: stamps land off the line.
        var spray = new BrushStamp { Width = 2, Height = 2, Alpha = new byte[] { 255, 255, 255, 255 }, Scatter = 2f, Count = 4, Spacing = 1f };
        var c3 = PaintCanvas.Blank(LayerKind.Color, 128, 128);
        var sp = new PaintStroke(c3, new BrushSettings(BrushTip.Image, 1, 1, Seed: 5, Stamp: spray), Vector4.One, false);
        for (var x = 0.2f; x <= 0.8f; x += 0.02f)
            sp.To(new Vector2(x, 0.5f), new Vector2(2f / 128));
        var off = 0;
        for (var y = 0; y < 128; y++)
            for (var x = 0; x < 128; x++)
                if (Math.Abs(y - 64) > 3 && c3.Pixels[(y * 128 + x) * 4 + 3] > 0)
                    off++;
        Check(off > 20, $"picture tips: scatter throws stamps off the line ({off} px off it)");

        // A round brush without a picture still works with the picture tip chosen.
        var c4 = PaintCanvas.Blank(LayerKind.Color, 32, 32);
        new PaintStroke(c4, new BrushSettings(BrushTip.Image, 1, 1), Vector4.One, false).To(new Vector2(0.5f), new Vector2(0.2f));
        Check(c4.Pixels[(16 * 32 + 16) * 4 + 3] == 255, "picture tips: with no picture the brush is round");
    }

    /// <summary>Brushes thinner than a pixel (down to 0.1 in the panel): a one-pixel line, fainter the thinner the brush.</summary>
    private static void RunHairlines()
    {
        byte Line(float radiusPx, bool mask)
        {
            if (mask)
            {
                var m = LayerMask.For(64, 64);
                var ms = new MaskStroke(m, true, new BrushSettings(BrushTip.Round, 1, 1));
                ms.To(new Vector2(0.1f, 32.5f / 64), new Vector2(radiusPx / 64));
                ms.To(new Vector2(0.9f, 32.5f / 64), new Vector2(radiusPx / 64));
                return (byte)(255 - m.Alpha[32 * 64 + 32]);
            }
            var c = PaintCanvas.Blank(LayerKind.Color, 64, 64);
            var s = new PaintStroke(c, new BrushSettings(BrushTip.Round, 1, 1), Vector4.One, false);
            s.To(new Vector2(0.1f, 32.5f / 64), new Vector2(radiusPx / 64));
            s.To(new Vector2(0.9f, 32.5f / 64), new Vector2(radiusPx / 64));
            return c.Pixels[(32 * 64 + 32) * 4 + 3];
        }
        foreach (var mask in new[] { false, true })
        {
            var what = mask ? "eraser" : "brush";
            byte full = Line(1f, mask), half = Line(0.3f, mask), hair = Line(0.05f, mask);
            Check(full == 255, $"hairlines: a one-pixel {what} line is solid ({full})");
            Check(half > hair && half < full, $"hairlines: a thinner {what} paints fainter ({full} > {half} > {hair})");
            Check(hair > 0, $"hairlines: the thinnest {what} still leaves a trace ({hair})");
        }
    }

    /// <summary>Taper: a stroke narrows to a point at both ends when it ends, and stays as wide in the middle.</summary>
    private static void RunTaper()
    {
        int Width(RgbaImage c, int x)
        {
            var n = 0;
            for (var y = 0; y < c.Height; y++)
                if (c.Pixels[(y * c.Width + x) * 4 + 3] > 127)
                    n++;
            return n;
        }
        RgbaImage Line(float taper, bool mirror)
        {
            var c = PaintCanvas.Blank(LayerKind.Color, 200, 40);
            var s = new PaintStroke(c, new BrushSettings(BrushTip.Round, 1, 1, Taper: taper), Vector4.One, false);
            for (var x = 0.05f; x <= 0.951f; x += 0.05f)
            {
                s.To(new Vector2(x, 0.5f), new Vector2(6f / 200, 6f / 40));
                if (mirror)
                    s.To(new Vector2(1 - x, 0.25f), new Vector2(3f / 200, 3f / 40), 1);
            }
            s.Finish();
            return c;
        }
        var flat = Line(0f, false);
        var tapered = Line(0.4f, false);
        Check(Width(flat, 16) >= 10 && Width(flat, 184) >= 10, $"taper: without it the ends are as wide ({Width(flat, 16)})");
        Check(Width(tapered, 100) == Width(flat, 100), $"taper: the middle keeps its width ({Width(tapered, 100)})");
        Check(Width(tapered, 20) < Width(tapered, 60) && Width(tapered, 60) < Width(tapered, 100) && Width(tapered, 180) < Width(tapered, 140),
              $"taper: narrows towards both ends ({Width(tapered, 20)} < {Width(tapered, 60)} < {Width(tapered, 100)} > {Width(tapered, 140)} > {Width(tapered, 180)})");
        // A click (no drag) paints the brush whole, tapered or not, with a round tip or a picture.
        foreach (var picture in new[] { false, true })
        {
            var tip = picture ? new BrushStamp { Width = 8, Height = 2, Alpha = Enumerable.Repeat((byte)255, 16).ToArray(), Spacing = 3f } : null;
            var c = PaintCanvas.Blank(LayerKind.Color, 64, 64);
            var click = new PaintStroke(c, new BrushSettings(picture ? BrushTip.Image : BrushTip.Round, 1, 1, Stamp: tip, Taper: 0.45f), Vector4.One, false);
            click.To(new Vector2(0.5f), new Vector2(8f / 64));
            click.Finish();
            var centre = c.Pixels[(32 * 64 + 32) * 4 + 3];
            Check(centre == 255, $"taper: a click with a {(picture ? "picture" : "round")} brush paints it whole ({centre})");
        }
        var both = Line(0.4f, true);
        int Upper(int x) => Enumerable.Range(0, 13).Count(y => both.Pixels[(y * 200 + x) * 4 + 3] > 127);
        Check(Upper(100) >= 5 && Upper(20) < Upper(100) && Upper(180) < Upper(100),
              $"taper: a mirrored line is tapered on its own ({Upper(20)} < {Upper(100)} > {Upper(180)})");
    }

    private static Task<RgbaImage> Fake(byte[] bytes) => Task.FromResult(MiniPng.Decode(bytes));

    private static async Task RunImport()
    {
        // ---- pictures: polarity and trimming
        var dark = Builders.Solid(20, 20, 255, 255, 255);
        for (var y = 5; y < 10; y++)
            for (var x = 5; x < 15; x++)
                dark.Pixels[(y * 20 + x) * 4] = dark.Pixels[(y * 20 + x) * 4 + 1] = dark.Pixels[(y * 20 + x) * 4 + 2] = 0;
        var tip = BrushImport.FromPicture(dark, "dark")!;
        Check(tip.Width == 12 && tip.Height == 7 && tip.Alpha[3 * 12 + 5] == 255 && tip.Alpha[0] == 0,
              $"brush import: a dark shape on white paints the shape, trimmed with a pixel round it ({tip.Width}×{tip.Height})");
        var light = Builders.Solid(20, 20, 0, 0, 0);
        light.Pixels[(10 * 20 + 10) * 4] = light.Pixels[(10 * 20 + 10) * 4 + 1] = light.Pixels[(10 * 20 + 10) * 4 + 2] = 255;
        var lt = BrushImport.FromPicture(light, "light")!;
        Check(lt.Width == 3 && lt.Alpha[4] == 255, "brush import: a light shape on black paints the shape");
        var clear = Builders.Solid(10, 10, 0, 0, 0, 0);
        clear.Pixels[(5 * 10 + 5) * 4 + 3] = 200;
        Check(BrushImport.FromPicture(clear, "clear") is { Width: 3 } ct && ct.Alpha[4] == 200, "brush import: a transparent picture paints where it is opaque");
        Check(BrushImport.FromPicture(Builders.Solid(8, 8, 255, 255, 255), "blank") == null, "brush import: a blank picture is no brush");

        // ---- Photoshop: a version 6 file with one raw and one PackBits tip
        var abr = Abr6(new[] { (3, 2, false), (4, 3, true) });
        var problems = new List<BrushProblem>();
        var tips = BrushImport.Abr(abr, "set", problems);
        Check(tips.Count == 2 && tips[0].Width == 3 && tips[0].Height == 2 && tips[1].Width == 4 && tips[1].Height == 3 &&
              tips.All(t => t.Alpha.All(a => a == 255)) && problems.Count == 0,
              $"brush import: Photoshop sampled tips, raw and packed ({string.Join(", ", tips.Select(t => $"{t.Width}×{t.Height}"))})");
        problems.Clear();
        BrushImport.Abr(new byte[] { 0, 6, 0, 2, (byte)'8', (byte)'B', (byte)'I', (byte)'M', (byte)'s', (byte)'a', (byte)'m', (byte)'p', 0, 0, 0, 0 }, "empty", problems);
        Check(problems.Count == 1 && problems[0].Kind == BrushProblemKind.AbrNoPictures, "brush import: a Photoshop file of computed brushes says so");

        // ---- Procreate: its settings, and a set with a shape and one with a built-in shape
        var settings = BinaryPlist.KeyedRoot(Convert.FromBase64String(ProcreateArchive))!;
        Check(settings["name"] as string == "Chain link" && settings["plotSpacing"] is double sp && Math.Abs(sp - 0.4) < 1e-6,
              "brush import: Procreate's settings are read from its archive");
        var shape = MiniPng.Encode(Builders.Solid(6, 6, 255, 255, 255));
        var set = Zip(("A/Brush.archive", Convert.FromBase64String(ProcreateArchive)), ("A/Shape.png", shape), ("B/Brush.archive", Convert.FromBase64String(ProcreateArchive)));
        problems.Clear();
        var pro = await BrushImport.FromFile("chains.brushset", set, Fake, problems);
        Check(pro.Count == 1 && pro[0].Name == "Chain link" && Math.Abs(pro[0].Spacing - 0.4f) < 1e-4f && pro[0].FollowStroke && pro[0].Count == 3 &&
              pro[0].FlipJitter && Math.Abs(pro[0].Scatter - 0.5f) < 1e-4f && Math.Abs(pro[0].SizeJitter - 0.3f) < 1e-4f && pro[0].Source == "chains.brushset",
              "brush import: a Procreate brush with its name and settings");
        Check(problems.Any(p => p.Kind == BrushProblemKind.ProcreateBuiltIn && p.Detail == "1"), "brush import: a brush with Procreate's own shape is left out and said");

        // ---- zips of anything, and what can't be read
        var zip = Zip(("pack/dot.png", MiniPng.Encode(light)), ("pack/brushes.abr", abr), ("pack/csp.sut", new byte[] { 1 }), ("__MACOSX/pack/._dot.png", new byte[] { 1 }));
        problems.Clear();
        var all = await BrushImport.FromFile("pack.zip", zip, Fake, problems);
        Check(all.Count == 3 && problems.Count(p => p.Kind == BrushProblemKind.ClipStudio) == 1, $"brush import: a zip of pictures and brush files ({all.Count} tips, {problems.Count} problems)");

        Check(all.All(t => t.Pack == "pack") && all.Count(t => t.Source == "brushes.abr") == 2, "brush import: every tip of a zip belongs to its pack, and keeps the file it came from");
        var nested = Zip(("inner/more", zip), ("readme.txt", new byte[] { 1, 2 }));
        problems.Clear();
        var deep = await BrushImport.FromFile("7c0ffee1-Big_Pack.zip", nested, Fake, problems, pack: null);
        Check(deep.Count == 3 && deep.All(t => t.Pack == "Big Pack"), $"brush import: a zip inside a zip (no extension), its pack named from the outer file ({deep.Count}, {deep.FirstOrDefault()?.Pack})");
        Check(deep.Select(t => t.Hash).Distinct().Count() == 3 && deep[0].Hash == BrushImport.FromPicture(light, "again")!.Hash,
              "brush import: each tip has a fingerprint of its picture, the same for the same picture");
        var named = await BrushImport.FromFile("dot.png", MiniPng.Encode(light), Fake, problems, pack: "Freckles");
        Check(named.Single().Pack == "Freckles", "brush import: a folder import names the pack");

        // ---- Clip Studio: the tip's picture in a tar entry, spread over overflow pages that are out of order
        var leaf = Builders.Solid(48, 48, 255, 255, 255);
        var noise = new Random(3);
        for (var y = 4; y < 40; y++)
            for (var x = 6; x < 30; x++)
                leaf.Pixels[(y * 48 + x) * 4] = leaf.Pixels[(y * 48 + x) * 4 + 1] = leaf.Pixels[(y * 48 + x) * 4 + 2] = (byte)noise.Next(0, 90);
        var leafPng = MiniPng.Encode(leaf);
        var sut = Sut(leafPng);
        problems.Clear();
        var csp = await BrushImport.FromFile("leaf.sut", sut, Fake, problems);
        Check(sut.Length > 4 * 512 && csp.Count == 1 && csp[0].Width == 26 && csp[0].Height == 38 && problems.Count == 0,
              $"brush import: a Clip Studio brush's tip is read across its database pages ({csp.Count} tips, {problems.Count} problems)");
    }

    /// <summary>
    /// A minimal Clip Studio brush file: an SQLite header (512-byte pages) and a tar entry "thumbnail/thumbnail.png"
    /// holding <paramref name="png"/>, kept in overflow pages (a 4-byte link to the next page, then data) in the order
    /// 2, 5, 3, 4, … so that reading it has to follow the links.
    /// </summary>
    private static byte[] Sut(byte[] png)
    {
        const int page = 512;
        var header = new byte[512];
        var name = System.Text.Encoding.ASCII.GetBytes("thumbnail/thumbnail.png");
        Buffer.BlockCopy(name, 0, header, 0, name.Length);
        var size = System.Text.Encoding.ASCII.GetBytes(Convert.ToString(png.Length, 8).PadLeft(11, '0') + "\0");
        Buffer.BlockCopy(size, 0, header, 124, size.Length);
        var payload = header.Concat(png).ToArray();
        var chunks = (payload.Length + page - 5) / (page - 4);
        // Page numbers (1-based) in chain order: 2, then the rest with the last two swapped.
        var order = Enumerable.Range(2, chunks).ToList();
        if (chunks >= 3)
            (order[1], order[^1]) = (order[^1], order[1]);
        var file = new byte[(chunks + 1) * page];
        System.Text.Encoding.ASCII.GetBytes("SQLite format 3\0").CopyTo(file, 0);
        file[16] = page >> 8;
        file[17] = page & 0xFF;
        for (var i = 0; i < chunks; i++)
        {
            var at = (order[i] - 1) * page;
            var next = i + 1 < chunks ? order[i + 1] : 0;
            file[at] = (byte)(next >> 24);
            file[at + 1] = (byte)(next >> 16);
            file[at + 2] = (byte)(next >> 8);
            file[at + 3] = (byte)next;
            var take = Math.Min(page - 4, payload.Length - i * (page - 4));
            Buffer.BlockCopy(payload, i * (page - 4), file, at + 4, take);
        }
        return file;
    }

    /// <summary>A Photoshop brush file (version 6.2) of solid tips: (width, height, PackBits).</summary>
    private static byte[] Abr6((int W, int H, bool Packed)[] tips)
    {
        var samp = new MemoryStream();
        foreach (var (w, h, packed) in tips)
        {
            var body = new MemoryStream();
            body.Write(new byte[301]);
            BE(body, 0, 4); BE(body, 0, 4); BE(body, h, 4); BE(body, w, 4);
            BE(body, 8, 2);
            body.WriteByte(packed ? (byte)1 : (byte)0);
            if (!packed)
                body.Write(Enumerable.Repeat((byte)255, w * h).ToArray());
            else
            {
                for (var y = 0; y < h; y++)
                    BE(body, 2, 2);
                for (var y = 0; y < h; y++)
                {
                    body.WriteByte((byte)(sbyte)(1 - w));
                    body.WriteByte(255);
                }
            }
            var bytes = body.ToArray();
            BE(samp, bytes.Length, 4);
            samp.Write(bytes);
            while (samp.Length % 4 != 0)
                samp.WriteByte(0);
        }
        var file = new MemoryStream();
        BE(file, 6, 2); BE(file, 2, 2);
        file.Write("8BIMsamp"u8);
        BE(file, (int)samp.Length, 4);
        file.Write(samp.ToArray());
        return file.ToArray();
    }

    private static void BE(Stream s, int v, int size)
    {
        for (var i = size - 1; i >= 0; i--)
            s.WriteByte((byte)(v >> (i * 8)));
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files)
            {
                using var e = z.CreateEntry(name).Open();
                e.Write(data);
            }
        return m.ToArray();
    }

    /// <summary>Real brush packs, when SKINSTUDIO_BRUSHES names a folder of them (not in the repository: their authors' work).</summary>
    private static async Task RunSamples()
    {
        var folder = Environment.GetEnvironmentVariable("SKINSTUDIO_BRUSHES");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f))
        {
            var problems = new List<BrushProblem>();
            var tips = await BrushImport.FromFile(file, File.ReadAllBytes(file), Fake, problems);
            Console.WriteLine($"   sample {Path.GetFileName(file)}: {tips.Count} tip(s) " +
                              string.Join(", ", tips.Take(4).Select(t => $"{t.Name} {t.Width}×{t.Height} sp {t.Spacing:0.00}{(t.FollowStroke ? " follows" : "")}")) +
                              (problems.Count > 0 ? "  | " + string.Join("; ", problems.Select(p => $"{p.Kind} {p.File} {p.Detail}")) : ""));
        }
    }
}

/// <summary>A small PNG reader and writer for the tests (8-bit grey, grey+alpha, RGB, RGBA and palette; not interlaced).</summary>
internal static class MiniPng
{
    public static RgbaImage Decode(byte[] d)
    {
        if (d.Length < 8 || d[0] != 0x89 || d[1] != (byte)'P')
            throw new InvalidDataException("not a PNG");
        int w = 0, h = 0, depth = 0, type = 0;
        byte[]? palette = null, trns = null;
        var idat = new MemoryStream();
        var p = 8;
        while (p + 8 <= d.Length)
        {
            var len = d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3];
            var kind = System.Text.Encoding.ASCII.GetString(d, p + 4, 4);
            var data = d.AsSpan(p + 8, len);
            switch (kind)
            {
                case "IHDR":
                    w = data[0] << 24 | data[1] << 16 | data[2] << 8 | data[3];
                    h = data[4] << 24 | data[5] << 16 | data[6] << 8 | data[7];
                    depth = data[8];
                    type = data[9];
                    if (data[12] != 0)
                        throw new InvalidDataException("interlaced PNG");
                    break;
                case "PLTE":
                    palette = data.ToArray();
                    break;
                case "tRNS":
                    trns = data.ToArray();
                    break;
                case "IDAT":
                    idat.Write(data);
                    break;
            }
            p += 12 + len;
        }
        if (depth != 8 && !(type == 3 && depth <= 8))
            throw new InvalidDataException($"PNG depth {depth}");
        var channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException($"PNG type {type}") };
        var bitsPer = depth * channels;
        var stride = (w * bitsPer + 7) / 8;
        var bpp = Math.Max(1, bitsPer / 8);
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new byte[(stride + 1) * h];
        var read = 0;
        while (read < raw.Length)
        {
            var n = z.Read(raw, read, raw.Length - read);
            if (n == 0)
                break;
            read += n;
        }
        var cur = new byte[stride];
        var prev = new byte[stride];
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var f = raw[y * (stride + 1)];
            Buffer.BlockCopy(raw, y * (stride + 1) + 1, cur, 0, stride);
            for (var i = 0; i < stride; i++)
            {
                int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                cur[i] = (byte)(cur[i] + f switch
                {
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => 0,
                });
            }
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4;
                switch (type)
                {
                    case 0:
                        px[o] = px[o + 1] = px[o + 2] = cur[x];
                        px[o + 3] = 255;
                        break;
                    case 2:
                        px[o] = cur[x * 3]; px[o + 1] = cur[x * 3 + 1]; px[o + 2] = cur[x * 3 + 2]; px[o + 3] = 255;
                        break;
                    case 3:
                    {
                        var idx = depth == 8 ? cur[x] : (cur[x * depth / 8] >> (8 - depth - x * depth % 8)) & ((1 << depth) - 1);
                        px[o] = palette![idx * 3]; px[o + 1] = palette[idx * 3 + 1]; px[o + 2] = palette[idx * 3 + 2];
                        px[o + 3] = trns != null && idx < trns.Length ? trns[idx] : (byte)255;
                        break;
                    }
                    case 4:
                        px[o] = px[o + 1] = px[o + 2] = cur[x * 2];
                        px[o + 3] = cur[x * 2 + 1];
                        break;
                    default:
                        Buffer.BlockCopy(cur, x * 4, px, o, 4);
                        break;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    public static byte[] Encode(RgbaImage img)
    {
        var m = new MemoryStream();
        m.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
        var ihdr = new byte[13];
        Put(ihdr, 0, img.Width);
        Put(ihdr, 4, img.Height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        Chunk(m, "IHDR", ihdr);
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            for (var y = 0; y < img.Height; y++)
            {
                z.WriteByte(0);
                z.Write(img.Pixels, y * img.Width * 4, img.Width * 4);
            }
        Chunk(m, "IDAT", raw.ToArray());
        Chunk(m, "IEND", Array.Empty<byte>());
        return m.ToArray();
    }

    private static void Put(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static void Chunk(Stream s, string kind, byte[] data)
    {
        var len = new byte[4];
        Put(len, 0, data.Length);
        s.Write(len);
        s.Write(System.Text.Encoding.ASCII.GetBytes(kind));
        s.Write(data);
        s.Write(new byte[4]); // CRC: not checked by the reader
    }
}
