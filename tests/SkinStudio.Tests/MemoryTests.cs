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
}
