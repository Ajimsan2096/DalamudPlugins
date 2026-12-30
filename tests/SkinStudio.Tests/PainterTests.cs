using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>The brush held down, as the window does it: strokes on their queue and the painter ticking every frame.</summary>
public static class PainterTests
{
    public static void Run()
    {
        var px = new byte[1024 * 1024 * 4];
        Array.Fill(px, (byte)200);
        var body = new BakeSurface
        {
            Positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0) },
            Normals = Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            Uvs = new Vector2[] { new(0, 1), new(1, 1), new(1, 0), new(0, 0) },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
        };
        var tex = new SkinTexture { GamePath = "a_d.tex", Source = "", Role = TextureRole.Diffuse, Image = new RgbaImage { Width = 1024, Height = 1024, Pixels = px } };
        var group = new SkinGroup
        {
            Key = "skin", Diffuse = tex,
            Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "", ModelSource = "", Surfaces = new() { body } } },
        };
        var scan = new BodyScan { Groups = new() { group }, Notes = new(), Collection = Guid.NewGuid(), CollectionName = "" };
        var layer = new Layer { Kind = LayerKind.Color, Painted = true, GroupKey = "skin", Center = new(0.5f), Size = Vector2.One, Image = PaintCanvas.Blank(LayerKind.Color, 1024, 1024) };
        var preview = new LivePreview();
        var painter = new Painter(new Configuration(), preview, () => false);
        var strokes = new StrokeQueue();
        void Frame() { painter.Tick(scan, new[] { layer }); Thread.Sleep(10); }
        bool Until(Func<bool> done)
        {
            for (var w = Stopwatch.StartNew(); w.Elapsed.TotalSeconds < 10; Frame())
                if (done())
                    return true;
            return false;
        }
        painter.MarkDirty();
        Check(Until(() => preview.Shown == 1), "painter: the game gets the first painting");

        byte Alpha(float x) => layer.Image!.Pixels[(512 * 1024 + (int)(x * 1024)) * 4 + 3];
        int Seen(float x) => painter.Display(tex)!.Pixels[(painter.Display(tex)!.Height / 2 * painter.Display(tex)!.Width + (int)(x * painter.Display(tex)!.Width)) * 4];
        var before = layer.Image!;
        layer.Image = strokes.Take(before);
        var stroke = new PaintStroke(layer.Image, new BrushSettings(BrushTip.Round, 1f, 1f), new Vector4(0, 0, 0, 1), false, before: before.Pixels);
        var updates = 0;
        var last = painter.Revision;
        for (var i = 0; i <= 60; i++)
        {
            var at = 0.1f + i * 0.01f;
            strokes.Run(() => { if (stroke.To(new(at, 0.5f), new(0.02f))) painter.MarkDirty(); });
            painter.Hold();
            Frame();
            if (painter.Revision != last && (last = painter.Revision) > 0)
                updates++;
        }
        var shown = Seen(0.4f);
        Check(updates >= 5 && shown < 20 && Alpha(0.4f) == 255, $"painter: a dragged stroke shows while the button is held ({updates} times)");
        Check(preview.Shown == 1, "painter: the game waits until the button is let go");
        Check(Until(() => preview.Shown == 2) && Seen(0.7f) < 20, "painter: and gets the stroke afterwards");
        Held();
    }

    private static void Held()
    {
        static int Sum(byte[] px) => px.Sum(b => (int)b);
        foreach (var tip in new[] { BrushTip.Round, BrushTip.Airbrush, BrushTip.Spray, BrushTip.Chalk })
        {
            var c = PaintCanvas.Blank(LayerKind.Color, 128, 128);
            var s = new PaintStroke(c, new BrushSettings(tip, 0.2f, 0.6f), Vector4.One, false);
            s.To(new(0.3f, 0.5f), new(0.15f));
            s.To(new(0.7f, 0.5f), new(0.15f), 1);
            var most = 0;
            int Alpha(int from, int to) => Enumerable.Range(0, 128 * 128).Where(i => i % 128 >= from && i % 128 < to).Sum(i => c.Pixels[i * 4 + 3]);
            int click = Sum(c.Pixels), left = Alpha(0, 60), right = Alpha(68, 128), seen = TileLog.Of(c.Pixels, 128, 128).Revision;
            for (var i = 0; i < 10; i++)
                s.Hold();
            var some = Sum(c.Pixels);
            for (var i = 0; i < 300; i++)
                s.Hold();
            for (var o = 3; o < c.Pixels.Length; o += 4)
                most = Math.Max(most, c.Pixels[o]);
            Check(some > click && Sum(c.Pixels) > some && most <= 153 && TileLog.Of(c.Pixels, 128, 128).Revision > seen, $"held {tip}: keeps painting, up to its strength");
            Check(Alpha(0, 60) > left && Alpha(68, 128) > right && Alpha(60, 68) == 0, $"held {tip}: where it is, and on the other side with mirror strokes");
            Check(!s.Hold(false, false), $"held {tip}: nothing while the mouse is off the layer");
            s.Lift(1);
            s.Lift(0);
            Check(!s.Hold(), $"held {tip}: nothing once it is lifted");
        }

        PaintStroke Tapered(RgbaImage on, int held)
        {
            var s = new PaintStroke(on, new BrushSettings(BrushTip.Round, 0.2f, 1f, Taper: 0.3f), Vector4.One, false);
            for (var x = 0.2f; x < 0.81f; x += 0.1f)
            {
                s.To(new(x, 0.5f), new(0.08f));
                for (var i = 0; i < held && MathF.Abs(x - 0.5f) < 0.01f; i++)
                    s.Hold();
            }
            s.Finish();
            return s;
        }
        RgbaImage plain = PaintCanvas.Blank(LayerKind.Color, 128, 128), more = PaintCanvas.Blank(LayerKind.Color, 128, 128);
        Tapered(plain, 0);
        Tapered(more, 30);
        Check(Sum(more.Pixels) > Sum(plain.Pixels), "held: what was added stays when the ends are tapered");

        var mask = LayerMask.For(128, 128);
        var erase = new MaskStroke(mask, true, new BrushSettings(BrushTip.Round, 0.1f, 1f));
        erase.To(new(0.5f), new(0.2f));
        int first = Sum(mask.Alpha), revision = mask.Revision;
        erase.Hold();
        Check(Sum(mask.Alpha) < first && mask.Revision > revision, "held eraser: keeps hiding the picture");
    }
}
