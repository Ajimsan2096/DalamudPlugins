using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>What is no longer used must not stay in memory while the game runs.</summary>
public static class MemoryTests
{
    public static void Run()
    {
        Inks();
        Stores();
        Texts();
        Masks();
        Closes();
        Packs();
        History();
        TexPieces();
        Measures();
        SavesOnPause();
    }

    private static bool Gone(WeakReference reference)
    {
        for (var i = 0; i < 10 && reference.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return !reference.IsAlive;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Ink(RgbaImage picture, float tolerance) => new(NormalMath.FromInk(picture, Vector3.One, tolerance));

    private static void Inks()
    {
        var picture = Builders.Solid(64, 64, 20, 20, 20);
        var held = NormalMath.FromInk(picture, Vector3.One, 0.01f);
        var made = Enumerable.Range(2, 40).Select(i => Ink(picture, i / 100f)).ToList();
        Check(made.Take(30).All(Gone), "memory: the reliefs a slider goes through are let go");
        Check(NormalMath.InkReady(picture, Vector3.One, 0.41f, ReliefSource.Edges, false), "memory: the last one is kept");
        Check(ReferenceEquals(held, NormalMath.FromInk(picture, Vector3.One, 0.01f)), "memory: one that is still painted with isn't made again");
        GC.KeepAlive(picture);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference SaveOne(PaintStore paintings, MaskStore masks)
    {
        var layer = new Layer { Painted = true, Image = Builders.Solid(64, 64, 1, 2, 3), Mask = LayerMask.For(64, 64) };
        paintings.Name(new[] { layer });
        paintings.Save(new[] { layer });
        masks.Save(new[] { layer });
        return new WeakReference(layer.Image!.Pixels);
    }

    private static void Stores()
    {
        var folder = Directory.CreateTempSubdirectory("ss-memory").FullName;
        try
        {
            var paintings = new PaintStore(Path.Combine(folder, "paint"));
            var masks = new MaskStore(Path.Combine(folder, "masks"));
            var old = SaveOne(paintings, masks);
            Check(paintings.Remembered == 1 && masks.Remembered == 1, "memory: what was saved is remembered");
            var kept = new Layer { Painted = true, Image = Builders.Solid(64, 64, 9, 9, 9) };
            paintings.Name(new[] { kept });
            paintings.Save(new[] { kept });
            masks.Save(new[] { kept });
            Check(paintings.Remembered == 1 && masks.Remembered == 1 && Gone(old), "memory: the painting of a deleted layer is let go");
            var at = File.GetLastWriteTimeUtc(kept.ImagePath);
            Thread.Sleep(20);
            paintings.Save(new[] { kept });
            Check(File.GetLastWriteTimeUtc(kept.ImagePath) == at, "memory: and one that is still there isn't written again");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void Texts()
    {
        var folder = Directory.CreateTempSubdirectory("ss-memory").FullName;
        try
        {
            using var fonts = new FontStore(Path.Combine(folder, "fonts"), new OnlineFonts(Path.Combine(folder, "online")) { Allowed = () => false });
            using var painter = new TextPainter(fonts, Path.Combine(folder, "texts"), (_, _) => { });
            // Nothing written needs no font, and is a picture like any other.
            var layer = new Layer { Text = new TextStyle { Text = "" } };
            var layers = new List<Layer> { layer };
            painter.Tick(layers);
            Check(painter.Pending == 1, "memory: a text is being drawn");
            var none = new List<Layer>();
            for (var i = 0; i < 500 && painter.Pending > 0; i++)
            {
                painter.Tick(none);
                Thread.Sleep(2);
            }
            Check(painter.Pending == 0 && layer.Image == null, "memory: the picture of a deleted text is let go");
            for (var i = 0; i < 1000 && painter.Waits(layer); i++)
            {
                painter.Tick(layers);
                Thread.Sleep(2);
            }
            Check(layer.Image != null && !painter.Waits(layer), "memory: and if the text comes back, it is drawn");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void Masks()
    {
        var history = new UndoStack();
        var layers = new List<Layer> { new() { Mask = LayerMask.For(2048, 2048) } };
        for (var i = 0; i < 100; i++)
        {
            history.Push(layers);
            layers[0].Mask = LayerMask.For(8, 8);
        }
        history.Push(layers);
        var steps = 0;
        while (history.Undo(layers) is { } back)
            (layers, steps) = (back, steps + 1);
        Check(steps == 100, $"memory: a hundred steps with a mask are still kept ({steps})");
    }

    private static void Closes()
    {
        var done = 0;
        Closing.Each(() => done++, () => throw new InvalidOperationException("test"), () => done++);
        Check(done == 2, "closing: a part that fails doesn't leave the others open");
    }

    private static RgbaImage Noise(int w, int h, int seed)
    {
        var px = new byte[w * h * 4];
        new Random(seed).NextBytes(px);
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (PackedPicture A, PackedPicture B, byte[] First, byte[] Second, WeakReference Gone) Two()
    {
        // Not a multiple of 64, with noise, a plain part and a clear one.
        var a = Noise(200, 130, 1);
        Array.Fill(a.Pixels, (byte)77, 0, 200 * 70 * 4);
        Array.Clear(a.Pixels, 200 * 70 * 4, 200 * 10 * 4);
        TileLog.Of(a.Pixels, 200, 130);
        var b = PaintCanvas.Copy(a);
        b.Pixels[(100 * 200 + 150) * 4] ^= 1;
        var (pa, pb) = (PackedPicture.Of(a), PackedPicture.Of(b));
        pa.Pack(null, false);
        pb.Pack(pa, false);
        return (pa, pb, (byte[])a.Pixels.Clone(), (byte[])b.Pixels.Clone(), new WeakReference(a.Pixels));
    }

    private static void Packs()
    {
        var (a, b, first, second, gone) = Two();
        Check(b.Bytes == 64 * 64 * 4 && a.Bytes < first.Length, $"packed: only the square a stroke touched is kept again ({b.Bytes})");
        Check(Gone(gone), "packed: the whole picture is let go");
        var (back, next) = (a.Open(), b.Open());
        Check(back.Pixels.AsSpan().SequenceEqual(first) && next.Pixels.AsSpan().SequenceEqual(second), "packed: and comes back byte by byte");
        Check(ReferenceEquals(PackedPicture.Of(back), a) && a.Is(back) && !b.Is(back), "packed: as the same picture");
        Check(Seen.Now(next.Pixels).Since(Seen.Now(back.Pixels), 200, 130) is not null, "packed: and knows what it comes from, to repaint only what changed");
    }

    private static void History()
    {
        var history = new UndoStack();
        var layers = new List<Layer> { new() { Painted = true, Image = PaintCanvas.Blank(LayerKind.Color, 1024, 1024) } };
        var states = new List<byte[]>();
        for (var i = 0; i < 10; i++)
        {
            history.Push(layers);
            states.Add((byte[])layers[0].Image!.Pixels.Clone());
            layers[0].Image = PaintCanvas.Copy(layers[0].Image!);
            new PaintStroke(layers[0].Image!, new BrushSettings(BrushTip.Round, 1f, 1f), Vector4.One, false).To(new(0.05f + i * 0.09f, 0.5f), new(0.03f));
        }
        states.Add((byte[])layers[0].Image!.Pixels.Clone());
        history.Push(layers);
        history.WaitForPacking();
        Check(history.Bytes(layers) < 4 * 1024 * 1024 * 3, $"history: ten strokes take little more than the nearest pictures ({history.Bytes(layers) >> 20} MB)");
        var right = true;
        for (var i = 9; i >= 0; i--)
        {
            layers = history.Undo(layers)!;
            history.WaitForPacking();
            right &= layers[0].Image!.Pixels.AsSpan().SequenceEqual(states[i]);
        }
        Check(right && history.Undo(layers) == null, "history: undoing brings back each picture as it was");
        for (var i = 1; i <= 10; i++)
        {
            layers = history.Redo(layers)!;
            history.WaitForPacking();
            right &= layers[0].Image!.Pixels.AsSpan().SequenceEqual(states[i]);
        }
        Check(right && history.Redo(layers) == null, "history: and redoing too");
    }

    private static void TexPieces()
    {
        // Taller than what is written at once.
        var image = Noise(600, 1500, 3);
        var bytes = SkinStudio.Formats.TexWriter.ToBytes(image);
        var back = TexReader.Read(bytes);
        Check(back.Width == 600 && back.Height == 1500 && back.Pixels.AsSpan().SequenceEqual(image.Pixels), "tex: written in pieces, it reads the same");
        var (small, w, h) = SkinStudio.Formats.TexWriter.Downsample(image.Pixels, 600, 1500);
        var at = 80 + image.Pixels.Length;
        Check(bytes[at] == small[2] && bytes[at + 2] == small[0] && bytes[at + (w * h - 1) * 4] == small[(w * h - 1) * 4 + 2], "tex: and so do its smaller copies");
    }

    private static void Measures()
    {
        var (times, spent) = (Perf.Times(Job.View3D), Perf.Milliseconds(Job.View3D));
        using (Perf.Time(Job.View3D))
        {
            Check(Perf.Running.Contains(Job.View3D), "perf: says what is being done");
            Thread.Sleep(20);
        }
        Check(!Perf.Running.Contains(Job.View3D) && Perf.Times(Job.View3D) == times + 1 && Perf.Milliseconds(Job.View3D) - spent >= 15 && Perf.Longest(Job.View3D) >= 15, "perf: and how long it took");

        var (own, all) = PerfVerdict.Gpu(new[]
        {
            ("pid_12_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 40.0), ("pid_123_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30.0), ("pid_12_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 5.0), ("odd", 99.0),
        }, 12);
        Check(own == 40 && all == 70, "perf: the graphics card is as busy as its busiest part");

        PerfSample Sample() => new() { Busy = new double[Perf.Jobs.Length], RamFree = 8L << 30, RamTotal = 16L << 30, Vram = 2L << 30, VramBudget = 7L << 30, GpuAll = 60, CpuAll = 40, PerFrame = 1 };
        Check(PerfVerdict.Of(new[] { Sample() }).Count == 0 && PerfVerdict.Of(Array.Empty<PerfSample>()).Count == 0, "perf: no trouble when there is none");
        Check(PerfVerdict.Of(new[] { Sample() with { RamFree = 500L << 20, Vram = 7L << 30 } }).SequenceEqual(new[] { PerfTrouble.VideoMemory, PerfTrouble.Memory }), "perf: says which memory is full");
        Check(PerfVerdict.Of(new[] { Sample() with { RamFree = null, RamTotal = null, Vram = null, GpuAll = null, CpuAll = null } }).Count == 0, "perf: what can't be measured is no trouble");
    }

    private static void SavesOnPause()
    {
        var folder = Directory.CreateTempSubdirectory("bodystudio-pause").FullName;
        try
        {
            var paintings = new PaintStore(folder);
            var saver = new LayerSaver(new MaskStore(folder), paintings, new StrokeQueue(), TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(30));
            var layer = new Layer { Painted = true, Image = Noise(64, 64, 0) };
            paintings.Name(new[] { layer });
            byte Saved() => TexReader.Read(layer.ImagePath).Pixels[0];
            byte Next()
            {
                layer.Image = PaintCanvas.Copy(layer.Image!);
                layer.Image.Pixels[0]++;
                saver.Save(new[] { layer });
                return layer.Image.Pixels[0];
            }
            var first = Next();
            Check(SpinWait.SpinUntil(() => File.Exists(layer.ImagePath), 5000) && Saved() == first, "saving: a layer without a file is written at once");
            for (var i = 0; i < 5; i++)
                Next();
            Thread.Sleep(100);
            Check(Saved() == first, "saving: one that has it waits for a pause");
            var last = layer.Image!.Pixels[0];
            Check(SpinWait.SpinUntil(() => Saved() == last, 5000), "saving: and is written then, as it is last");
            last = Next();
            saver.Flush().Wait();
            Check(Saved() == last, "saving: or at once when it is asked for");

            var busy = new LayerSaver(new MaskStore(folder), paintings, new StrokeQueue(), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(300));
            var from = Saved();
            for (var i = 0; i < 12; i++)
            {
                layer.Image = PaintCanvas.Copy(layer.Image!);
                layer.Image.Pixels[0]++;
                busy.Save(new[] { layer });
                Thread.Sleep(50);
            }
            Check(SpinWait.SpinUntil(() => Saved() != from, 5000), "saving: without a pause it doesn't wait forever");
            busy.Flush().Wait();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
