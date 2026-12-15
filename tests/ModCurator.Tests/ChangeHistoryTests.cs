using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using ModCurator.Fixes;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Undo history: kept per kind, saved to disk, and undoing one kind leaves the other kind's changes alone.</summary>
public static class ChangeHistoryTests
{
    public static void Run()
    {
        var file = Path.Combine(Path.GetTempPath(), "mc_undo_" + Guid.NewGuid().ToString("N"), "undo-history.json");
        var h = new ChangeHistory(file);
        h.Push(ChangeKind.Move, new List<ChangeItem> { new() { Dir = "a", Name = "A", From = "Root A", To = "Hair/Root A" } });
        h.Push(ChangeKind.Rename, new List<ChangeItem> { new() { Dir = "a", Name = "A", From = "Hair/Root A", To = "Hair/A" } });
        h.Push(ChangeKind.Disable, new List<ChangeItem> { new() { Dir = "b", Name = "B", Collection = Guid.NewGuid() } });
        Check(h.Count(ChangeKind.Move) == 1 && h.Count(ChangeKind.Rename) == 1 && h.Count(ChangeKind.Disable) == 1, "one step of each kind");

        var again = new ChangeHistory(file);
        Check(again.Count(ChangeKind.Move) == 1 && again.Last(ChangeKind.Rename)!.Items[0].To == "Hair/A" && again.Last(ChangeKind.Disable)!.Items[0].Collection != Guid.Empty,
              "history survives a reload (saved to disk)");

        // The mod was moved (Root A → Hair/Root A) and then renamed (→ Hair/A).
        var move = again.Pop(ChangeKind.Move)!.Items[0];
        Check(ChangeHistory.UndoTarget(ChangeKind.Move, move, "Hair/A") == "A", "undo move puts the folder back and keeps the new name");
        var rename = again.Last(ChangeKind.Rename)!.Items[0];
        Check(ChangeHistory.UndoTarget(ChangeKind.Rename, rename, "Hair/A") == "Hair/Root A", "undo rename puts the name back and keeps the folder");
        Check(ChangeHistory.UndoTarget(ChangeKind.Rename, rename, "Other/A") == "Other/Root A", "undo rename after a later move keeps that move");
        Check(again.Count(ChangeKind.Move) == 0 && again.Count(ChangeKind.Rename) == 1, "popping a move leaves the renames");

        for (var i = 0; i < ChangeHistory.MaxStepsPerKind + 5; i++)
            again.Push(ChangeKind.Move, new List<ChangeItem> { new() { Dir = "x" + i, From = "a", To = "b" } });
        Check(again.Count(ChangeKind.Move) == ChangeHistory.MaxStepsPerKind && again.Count(ChangeKind.Rename) == 1,
              "each kind keeps at most 30 steps without dropping the other kinds");
        again.Push(ChangeKind.Move, new List<ChangeItem>());
        Check(again.Count(ChangeKind.Move) == ChangeHistory.MaxStepsPerKind, "an empty batch is not a step");

        File.WriteAllText(file, "{ not json");
        Check(new ChangeHistory(file).Count(ChangeKind.Move) == 0, "a broken history file is ignored, not a crash");
        Directory.Delete(Path.GetDirectoryName(file)!, true);

        // Comparing two decoders: identical images → 0, different sizes → never equal.
        var a = new RgbaImage { Width = 2, Height = 1, Pixels = new byte[] { 0, 0, 0, 0, 10, 10, 10, 10 } };
        var b = new RgbaImage { Width = 2, Height = 1, Pixels = new byte[] { 0, 0, 0, 0, 10, 10, 10, 18 } };
        Check(HairMath.MeanDifference(a, a) == 0 && HairMath.MeanDifference(a, b) == 1, "mean difference between two decodes");
        Check(HairMath.MeanDifference(a, new RgbaImage { Width = 1, Height = 2, Pixels = new byte[8] }) == double.MaxValue, "different sizes never match");
    }
}
