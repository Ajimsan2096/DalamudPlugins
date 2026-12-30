using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class LiveTests
{
    private const int Size = 512;

    public static void Run()
    {
        Log();
        foreach (var kind in new[] { LayerKind.Color, LayerKind.Normal, LayerKind.Mask })
            Bakes(kind);
        InkAndLists();
        Cancelled();
        Heights();
        Views();
        Strokes();
        Pieces();
        Background();
    }

    private static List<BakeSurface> Body() => new()
    {
        Tube(new Vector3(-0.15f, 0, 0), new Vector2(0.02f, 0.02f), new Vector2(0.47f, 0.97f)),
        Tube(new Vector3(0.15f, 0, 0), new Vector2(0.52f, 0.02f), new Vector2(1.06f, 0.97f)),
    };

    private static BakeSurface Tube(Vector3 at, Vector2 from, Vector2 to)
    {
        const int around = 24, along = 16;
        var pos = new List<Vector3>();
        var nrm = new List<Vector3>();
        var uv = new List<Vector2>();
        var idx = new List<int>();
        for (var y = 0; y <= along; y++)
            for (var x = 0; x <= around; x++)
            {
                var (sin, cos) = MathF.SinCos(x * MathF.Tau / around);
                nrm.Add(new Vector3(sin, 0, cos));
                pos.Add(at + nrm[^1] * 0.08f + new Vector3(0, 0.3f - 0.6f * y / along, 0));
                uv.Add(new Vector2(from.X + (to.X - from.X) * x / around, from.Y + (to.Y - from.Y) * y / along));
            }
        for (var y = 0; y < along; y++)
            for (var x = 0; x < around; x++)
            {
                var i = y * (around + 1) + x;
                idx.AddRange(new[] { i, i + around + 1, i + 1, i + 1, i + around + 1, i + around + 2 });
            }
        return new BakeSurface { Positions = pos.ToArray(), Normals = nrm.ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray() };
    }

    private static RgbaImage Noise(int size, int seed, bool opaque = true)
    {
        var px = new byte[size * size * 4];
        new Random(seed).NextBytes(px);
        for (var i = 3; opaque && i < px.Length; i += 4)
            px[i] = 255;
        return new RgbaImage { Width = size, Height = size, Pixels = px };
    }

    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    private static void Log()
    {
        var a = Noise(256, 1);
        var log = TileLog.Of(a.Pixels, 256, 256);
        var start = Seen.Now(a.Pixels);
        log.Touch(70, 10);
        log.Commit();
        var b = PaintCanvas.Copy(a);
        var lb = TileLog.Of(b.Pixels, 256, 256);
        lb.Touch(200, 200);
        lb.Commit();
        var c = PaintCanvas.Copy(a);
        var lc = TileLog.Of(c.Pixels, 256, 256);
        lc.Touch(0, 130);
        lc.Commit();
        Seen sb = Seen.Now(b.Pixels), sc = Seen.Now(c.Pixels), sa = Seen.Now(a.Pixels);
        string List(TileSet? t) => t == null ? "?" : string.Join(" ", t.Rects().Select(r => $"{r.X0 / 64},{r.Y0 / 64}"));
        Check(List(sa.Since(start, 256, 256)) == "1,0" && List(sa.Since(sa, 256, 256)) == "", "squares: what changed since it was seen, and only that");
        Check(List(sb.Since(start, 256, 256)) == "1,0 3,3" && List(sa.Since(sb, 256, 256)) == "3,3", "squares: a copy keeps the history, also going back (undo)");
        Check(List(sc.Since(sb, 256, 256)) == "0,2 3,3", "squares: two copies of the same picture differ in what each painted");
        Check(Seen.Now(Noise(256, 2).Pixels).Since(sb, 256, 256) == null, "squares: an unrelated picture may differ anywhere");
    }

    private static void Bakes(LayerKind kind)
    {
        var body = Body();
        var skin = Noise(Size, 3);
        var options = new BakeOptions { Heights = new HeightReliefs() };
        var live = new LiveBake(skin, kind, body);
        var canvas = PaintCanvas.Blank(kind, Size, Size);
        var paint = new Layer { Kind = kind, Painted = true, FromHeight = kind == LayerKind.Normal, Center = new(0.5f), Size = Vector2.One, Image = canvas };
        var sticker = new Layer { Kind = kind, Mode = PlacementMode.Projected, Image = Noise(64, 4, false), Origin = new(0.15f, 0, 0.08f), WorldSize = new(0.1f), Depth = 0.05f };
        var flat = new Layer { Kind = kind, Image = Noise(64, 5, false), Center = new(0.2f, 0.3f), Size = new(0.2f, 0.1f), Rotation = 0.4f, Opacity = 0.7f };
        var layers = new List<Layer> { flat, paint, sticker };
        void Compare(string what, int most = int.MaxValue)
        {
            var reached = new HashSet<Guid>();
            var whole = Baker.Bake(skin, kind, body, layers, reached, new BakeOptions());
            var tiles = live.Update(layers.Select(l => l.Snapshot()), options);
            Check(Same(whole.Pixels, live.Output.Pixels) && reached.SetEquals(live.Reached.Where(id => layers.Any(l => l.Id == id && l.Visible))) && tiles.Count <= most,
                  $"live {kind}: {what}, same as painting it all ({tiles.Count} of {tiles.Columns * tiles.Rows} squares)");
        }
        Compare("the first time");
        Compare("nothing changed", 0);
        paint.Image = PaintCanvas.Copy(canvas);
        var stroke = new PaintStroke(paint.Image, new BrushSettings(BrushTip.Round, 0.5f, 1f), new Vector4(0.8f, 0.2f, 0.1f, 1f), false, kind == LayerKind.Normal, canvas.Pixels);
        stroke.To(new(0.3f, 0.5f), new(0.02f));
        Compare("a brush stroke", 12);
        stroke.To(new(0.4f, 0.55f), new(0.02f));
        Compare("the stroke goes on", 16);
        var painted = paint.Image;
        paint.Image = canvas;
        Compare("undoing the stroke", 20);
        paint.Image = painted;
        Compare("redoing it", 20);
        sticker.Origin += new Vector3(0, 0.05f, 0);
        Compare("moving a sticker", 40);
        flat.Center += new Vector2(0.05f, 0);
        Compare("moving a flat layer", 40);
        sticker.Mask = LayerMask.For(64, 64);
        new MaskStroke(sticker.Mask, true, 1f, 0.5f).To(new(0.5f), new(0.2f));
        Compare("erasing part of a sticker", 40);
        flat.Mask = LayerMask.For(64, 64);
        var mask = new MaskStroke(flat.Mask, true, 1f, 0.5f);
        mask.To(new(0.5f), new(0.1f));
        Compare("erasing part of a flat layer", 40);
        mask.To(new(0.7f, 0.5f), new(0.1f));
        Compare("erasing goes on", 40);
        flat.Visible = false;
        Compare("hiding a layer", 40);
        layers.Reverse();
        Compare("reordering");
        layers.Remove(sticker);
        flat.Visible = true;
        Compare("deleting one and showing another");
        layers.Clear();
        Compare("no layers left");
        Check(Same(live.Output.Pixels, skin.Pixels), $"live {kind}: without layers, the skin as it was");
    }

    private static void InkAndLists()
    {
        var body = Body();
        var skin = Noise(Size, 6);
        var ink = PaintCanvas.Blank(LayerKind.Color, Size, Size);
        var relief = new Layer { Kind = LayerKind.Normal, FromInk = true, Painted = true, Center = new(0.5f), Size = Vector2.One, Image = ink };
        var live = new LiveBake(skin, LayerKind.Normal, body);
        live.Update(new[] { relief.Snapshot() }, new BakeOptions { KeepInk = true });
        relief.Image = PaintCanvas.Copy(ink);
        new PaintStroke(relief.Image, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false).To(new(0.3f, 0.4f), new(0.05f));
        var quick = live.Update(new[] { relief.Snapshot() }, new BakeOptions { KeepInk = true });
        Check(!quick.Any, "live ink relief: waits while painting");
        live.Update(new[] { relief.Snapshot() }, new BakeOptions());
        Check(Same(live.Output.Pixels, Baker.Bake(skin, LayerKind.Normal, body, new[] { relief }).Pixels), "live ink relief: follows the ink afterwards");
    }

    private static void Cancelled()
    {
        var body = Body();
        var skin = Noise(Size, 7);
        var layer = new Layer { Image = Noise(64, 8), Center = new(0.3f), Size = new(0.3f) };
        var live = new LiveBake(skin, LayerKind.Color, body);
        var threw = false;
        try { live.Update(new[] { layer.Snapshot() }, new BakeOptions(), new CancellationToken(true)); }
        catch (OperationCanceledException) { threw = true; }
        live.Update(new[] { layer.Snapshot() }, new BakeOptions());
        Check(threw && Same(live.Output.Pixels, Baker.Bake(skin, LayerKind.Color, body, new[] { layer }).Pixels), "live: a cancelled paint is finished by the next one");
    }

    private static void Heights()
    {
        var reliefs = new HeightReliefs();
        var a = PaintCanvas.Blank(LayerKind.Normal, 256, 256);
        reliefs.Of(a);
        var b = PaintCanvas.Copy(a);
        new PaintStroke(b, new BrushSettings(BrushTip.Round, 0.2f, 1f), Vector4.One, false, true).To(new(0.25f), new(0.1f));
        Check(Same(reliefs.Of(b).Pixels, NormalMath.FromHeight(b).Pixels), "live relief: only what was painted is worked out again");
        Check(Same(reliefs.Of(a).Pixels, NormalMath.FromHeight(a).Pixels), "live relief: and back when undone");
    }

    private static void Views()
    {
        var body = Body();
        var color = Noise(Size, 9);
        var scene = RenderScene.Of(new[] { (body.Take(1), 0), (body.Skip(1), 1) });
        var cam = OrbitCamera.Fit(scene.Min, scene.Max);
        cam.Yaw = 0.5f;
        var tint = new TintedSkin();
        var tones = new CharacterColors { Skin = new(0.8f, 0.6f, 0.5f) };
        RgbaImage Tint() => tint.Update(color, null, tones, false, null, body);
        var maps = new RenderMaps(new RgbaImage?[] { Tint(), color }, new RgbaImage?[] { null, null }, new RgbaImage?[] { null, null }, true, null);
        var frame = new RenderFrame(scene, 300, 200);
        SoftRenderer.Look(frame, maps, cam, 300, 200);
        SoftRenderer.Paint(frame, maps);
        var before = (byte[])frame.Rgba.Clone();
        var seen = Seen.Now(color.Pixels);
        TileLog.Of(color.Pixels, Size, Size);
        new PaintStroke(color, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(1, 0, 0, 1), false).To(new(0.25f, 0.5f), new(0.12f));
        new PaintStroke(color, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(0, 0, 1, 1), false).To(new(0.75f, 0.5f), new(0.12f));
        var tiles = Seen.Now(color.Pixels).Since(seen, Size, Size)!.Scaled(Size, Size, 1);
        Check(Same(Tint().Pixels, CharacterLook.Skin(color, null, tones, false).Pixels), "live colours: the tint follows what is painted");
        SoftRenderer.Paint(frame, maps, new TileSet?[] { tiles, tiles });
        var whole = SoftRenderer.Render(scene, maps.Color, maps.Normal, true, cam, 300, 200);
        Check(!Same(before, frame.Rgba) && Same(whole.Rgba, frame.Rgba), "live 3D: repainting only what changed is the same as drawing it all");
        SoftRenderer.Look(frame, maps, cam, 150, 100);
        SoftRenderer.Paint(frame, maps);
        var small = SoftRenderer.Render(scene, maps.Color, maps.Normal, true, cam, 150, 100);
        Check(frame.Rgba.AsSpan(0, 150 * 100 * 4).SequenceEqual(small.Rgba) && frame.Width == 150, "live 3D: a frame is reused for a smaller view");

        var view = new LiveView();
        view.Draw(frame, false, maps, cam, 300, 200);
        Check(!view.Draw(frame, true, maps, cam, 300, 200), "live 3D: nothing to draw when nothing changed");
        new PaintStroke(color, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(0, 1, 0, 1), false).To(new(0.25f, 0.4f), new(0.1f));
        Tint();
        before = (byte[])frame.Rgba.Clone();
        Check(view.Draw(frame, true, maps, cam, 300, 200) && !Same(before, frame.Rgba) &&
              Same(SoftRenderer.Render(scene, maps.Color, maps.Normal, true, cam, 300, 200).Rgba, frame.Rgba), "live 3D: a stroke shows without drawing the view again");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        cam.Yaw = 1f;
        try { view.Draw(frame, false, maps, cam, 300, 200, stop.Token); } catch (OperationCanceledException) { }
        view.Draw(frame, false, maps, cam, 300, 200);
        Check(Same(SoftRenderer.Render(scene, maps.Color, maps.Normal, true, cam, 300, 200).Rgba, frame.Rgba), "live 3D: a cancelled view is drawn whole the next time");
    }

    private static void Strokes()
    {
        var canvas = PaintCanvas.Blank(LayerKind.Color, 256, 256);
        PaintStroke Go(RgbaImage on, byte[]? before)
        {
            var s = new PaintStroke(on, new BrushSettings(BrushTip.Airbrush, 0.5f, 0.8f, 0.3f, 3, Taper: 0.4f), new Vector4(0.4f, 0.5f, 0.6f, 1), false, before: before);
            for (var i = 0; i < 10; i++)
                s.To(new(0.2f + i * 0.05f, 0.5f), new(0.05f));
            s.Finish();
            return s;
        }
        RgbaImage a = PaintCanvas.Copy(canvas), b = PaintCanvas.Copy(canvas);
        Go(a, null);
        Go(b, canvas.Pixels);
        Check(Same(a.Pixels, b.Pixels) && !Same(a.Pixels, canvas.Pixels), "live strokes: painting over the picture before it needs no copy of its own");
    }

    private static void Pieces()
    {
        RgbaImage big = Noise(512, 21, false), small = Noise(256, 22, false);
        var kept = (byte[])small.Pixels.Clone();
        var (whole, _, _) = SkinStudio.Formats.TexWriter.Downsample(big.Pixels, 512, 512);
        var tiles = new TileSet(256, 256) { [1, 2] = true };
        var seen = Seen.Now(small.Pixels);
        WorkSize.Reduce(big, small, tiles);
        bool ok = true;
        for (var i = 0; i < whole.Length; i++)
        {
            int x = i / 4 % 256, y = i / 4 / 256;
            ok &= small.Pixels[i] == (x / 64 == 1 && y / 64 == 2 ? whole[i] : kept[i]);
        }
        Check(ok && Seen.Now(small.Pixels).Since(seen, 256, 256) is null or { Count: 1 }, "live view: the full painting replaces the draft only where asked");

        RgbaImage before = Noise(128, 23), after = Noise(256, 24);
        var all = ColourOverlay.Changes(before, after);
        var part = new byte[70 * 40 * 4];
        Array.Fill(part, (byte)9);
        ColourOverlay.Changes(before, after, part, 100, 30, 70, 40);
        ok = true;
        for (var y = 0; y < 40; y++)
            ok &= part.AsSpan(y * 70 * 4, 70 * 4).SequenceEqual(all.Pixels.AsSpan(((30 + y) * 256 + 100) * 4, 70 * 4));
        Check(ok, "colour on top: a piece is the same as that part of the whole");
    }

    private static void Background()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bodystudio-" + Guid.NewGuid().ToString("N"));
        try
        {
            var queue = new StrokeQueue();
            var order = new List<int>();
            for (var i = 0; i < 50; i++)
            {
                var n = i;
                queue.Run(() => order.Add(n));
            }
            queue.Run(() => throw new InvalidOperationException("test"));
            queue.Run(() => order.Add(50));
            queue.Wait();
            Check(order.SequenceEqual(Enumerable.Range(0, 51)), "strokes: painted in order, and one that fails doesn't stop the rest");

            var picture = Noise(64, 30, false);
            queue.Run(() => new PaintStroke(picture, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false).To(new(0.5f), new(0.2f)));
            queue.Prepare(new[] { picture });
            var copy = queue.Take(picture);
            Check(!ReferenceEquals(copy.Pixels, picture.Pixels) && Same(copy.Pixels, picture.Pixels) && !ReferenceEquals(queue.Take(picture), copy),
                  "strokes: the copy made ahead has everything painted before it, and is used once");

            var paintings = new PaintStore(Path.Combine(folder, "paint"));
            var masks = new MaskStore(Path.Combine(folder, "masks"));
            var saver = new LayerSaver(masks, paintings, queue);
            var layer = new Layer { Painted = true, Image = Noise(64, 31, false), Mask = LayerMask.For(64, 64) };
            paintings.Name(new[] { layer });
            for (var i = 0; i < 5; i++)
            {
                layer.Image = PaintCanvas.Copy(layer.Image!);
                var on = layer.Image;
                var at = 0.1f + i * 0.2f;
                queue.Run(() => { Thread.Sleep(5); new PaintStroke(on, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false).To(new(at), new(0.05f)); });
                saver.Save(new[] { layer });
            }
            new MaskStroke(layer.Mask!, true, 1f, 1f).To(new(0.5f), new(0.3f));
            saver.Save(new[] { layer });
            saver.Flush().Wait();
            var file = new FileInfo(layer.ImagePath);
            var expected = Path.Combine(folder, "expected.tex");
            SkinStudio.Formats.TexWriter.Write(expected, layer.Image!, copies: false);
            Check(file.Exists && File.ReadAllBytes(file.FullName).AsSpan().SequenceEqual(File.ReadAllBytes(expected)), "saving in the background: the file ends with the last stroke");
            var read = new Layer { Id = layer.Id };
            masks.Load(read);
            Check(read.Mask != null && Same(read.Mask.Alpha, layer.Mask!.Alpha), "saving in the background: and the last mask");

            // A stroke that starts while the save of the one before is still waiting for it.
            var next = new Layer { Painted = true, Image = Noise(64, 32, false) };
            paintings.Name(new[] { next });
            using var first = new ManualResetEventSlim();
            using var second = new ManualResetEventSlim();
            queue.Run(() => first.Wait());
            saver.Save(new[] { next });
            queue.Run(() => { second.Wait(); new PaintStroke(next.Image!, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false).To(new(0.5f), new(0.2f)); });
            saver.Save(new[] { next });
            first.Set();
            Thread.Sleep(200);
            second.Set();
            saver.Flush().Wait();
            queue.Wait();
            SkinStudio.Formats.TexWriter.Write(expected, next.Image!, copies: false);
            Check(File.ReadAllBytes(next.ImagePath).AsSpan().SequenceEqual(File.ReadAllBytes(expected)), "saving in the background: a stroke painted while it waits is saved too");
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }
}
