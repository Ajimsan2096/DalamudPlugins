using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Newtonsoft.Json;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class UndoAndProjectTests
{
    public static void RunUndo()
    {
        var layers = new List<Layer> { new() { Name = "a" } };
        var h = new UndoStack();

        h.Push(layers);
        h.Push(layers);
        Check(h.Undo(layers) == null, "undo: pushes without a change leave nothing to undo");

        h.Push(layers);
        layers[0].Opacity = 0.5f;
        var back = h.Undo(layers);
        Check(back != null && Near(back[0].Opacity, 1f), "undo: a change is undone");
        layers = back!;
        var again = h.Redo(layers);
        Check(again != null && Near(again[0].Opacity, 0.5f), "redo: and done again");
        layers = again!;

        h.Undo(layers);
        layers[0].Opacity = 1f;
        h.Push(layers);
        Check(h.CanRedo(layers), "redo: a click that changes nothing keeps it");
        h.Push(layers);
        layers[0].Opacity = 0.2f;
        Check(!h.CanRedo(layers), "redo: a change after undoing ends it at once");

        var m = new UndoStack();
        var withMask = new List<Layer> { new() { Name = "m" } };
        m.Push(withMask);
        withMask[0].Mask = LayerMask.For(8, 8);
        Check(m.Undo(withMask) is { } u && u[0].Mask == null, "undo: a brush stroke is a step");

        var mask = LayerMask.For(16, 16);
        Check(mask.IsFull, "mask: full at first");
        new MaskStroke(mask, true, 1f, 0.99f).To(new Vector2(0.5f), new Vector2(0.2f));
        Check(!mask.IsFull, "mask: not full after a stroke (cache follows the revision)");
    }

    public static void RunProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "skinstudio-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var mod = Path.Combine(root, "My tattoo");
            var dir = Path.Combine(mod, ProjectFile.Folder);
            Directory.CreateDirectory(dir);
            var layer = new Layer { Name = "rose", Opacity = 0.7f, Center = new Vector2(0.3f, 0.4f), Mode = PlacementMode.Projected, Origin = new Vector3(0, 1, 0.1f) };
            layer.ImagePath = $"{layer.Id:N}.png";
            File.WriteAllBytes(Path.Combine(dir, layer.ImagePath), new byte[] { 1 });
            var mask = LayerMask.For(10, 10);
            new MaskStroke(mask, true, 1f, 0.99f).To(new Vector2(0.5f), new Vector2(0.3f));
            File.WriteAllBytes(Path.Combine(dir, $"{layer.Id:N}.mask"), mask.ToBytes());
            File.WriteAllText(Path.Combine(dir, ProjectFile.File), JsonConvert.SerializeObject(new { Version = 1, Layers = new[] { layer } }));
            File.WriteAllText(Path.Combine(mod, "meta.json"), "{\"Name\":\"My tattoo\",\"Author\":\"me\"}");
            Directory.CreateDirectory(Path.Combine(root, "Other mod"));

            var found = ProjectFile.Find(root);
            Check(found.Count == 1 && found[0].Name == "My tattoo" && found[0].Author == "me" && found[0].Layers == 1, "project: saved mods are found, others are not");

            var loaded = ProjectFile.Load(mod).Layers;
            Check(loaded.Count == 1 && loaded[0].Id == layer.Id && loaded[0].Name == "rose" && Near(loaded[0].Opacity, 0.7f), "project: layers come back with their settings");
            Check(loaded[0].Mode == PlacementMode.Projected && Near(loaded[0].Origin.Z, 0.1f) && Near(loaded[0].Center.Y, 0.4f), "project: placement comes back");
            Check(Path.IsPathRooted(loaded[0].ImagePath) && File.Exists(loaded[0].ImagePath), "project: picture paths point into the mod");
            Check(loaded[0].Mask is { IsFull: false } lm && lm.Width == 10, "project: what was erased comes back");
            Check(ProjectFile.Find(Path.Combine(root, "missing")).Count == 0, "project: a missing mod folder finds nothing");

            Check(ModFolder.For(root, "My tattoo", out var known) == "My tattoo" && known, "save: a mod made here is updated");
            Check(ModFolder.For(root, "Other mod", out var other) == "Other mod (2)" && !other, "save: another author's mod is never written over");
            Check(ModFolder.For(root, "New", out var fresh) == "New" && !fresh, "save: a free name is used as it is");
            Check(ModFolder.FreeName(root, "My tattoo") == "My tattoo 2" && ModFolder.FreeName(root, "New") == "New", "save: a new project gets a name no mod has");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
