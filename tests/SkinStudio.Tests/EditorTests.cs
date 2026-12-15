using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>The project editor: every change is undoable and reported once; bursts merge; skins are kept on remap.</summary>
public static class EditorTests
{
    private sealed class Host : IProjectHost
    {
        public int Repaints, Saves, Reloads;
        public void Repaint() => Repaints++;
        public void Save() => Saves++;
        public void Reloaded() => Reloads++;
    }

    public static void Run()
    {
        var list = new List<Layer>();
        var host = new Host();
        var now = new DateTime(2026, 1, 1);
        var ed = new ProjectEditor(list, host, () => now);

        var a = new Layer { Name = "a" };
        var b = new Layer { Name = "b" };
        ed.Add(new[] { a, b });
        Check(list.Count == 2 && ed.SelectedId == b.Id && host.Saves == 1, "editor: add selects the last layer and saves once");

        var copy = ed.Duplicate(a, " copy");
        Check(list.IndexOf(copy) == 1 && copy.Name == "a copy" && copy.Id != a.Id && ed.Selected == copy, "editor: a duplicate goes just above and is selected");

        ed.MoveOnto(b, a);
        Check(list[0] == b && list[1] == a, "editor: dropping a layer on another puts it there");

        ed.Shift(b, +1);
        Check(list[1] == b, "editor: shift moves one step up");
        ed.Shift(list[^1], +1);
        Check(list.Count == 3, "editor: shifting the top layer up changes nothing");

        ed.Selected = copy;
        ed.Delete(copy);
        Check(list.Count == 2 && ed.SelectedId == null, "editor: delete clears the selection of the deleted layer");

        Check(ed.Undo() && list.Count == 3 && host.Reloads >= 1, "editor: undo brings the deleted layer back (and reloads pictures)");
        Check(ed.Redo() && list.Count == 2, "editor: redo deletes it again");

        // Bursts: many taps, one undo step, written once they stop.
        var saves = host.Saves;
        var target = list[0];
        var opacity = target.Opacity;
        for (var i = 0; i < 5; i++)
        {
            ed.Burst(() => target.Opacity -= 0.1f);
            now += TimeSpan.FromSeconds(0.2);
        }
        Check(host.Saves == saves, "editor: a burst is not written while it goes on");
        now += TimeSpan.FromSeconds(1);
        ed.Tick();
        Check(host.Saves == saves + 1, "editor: and is written once it stops");
        ed.Undo();
        Check(Near(list[0].Opacity, opacity), "editor: the whole burst is one undo step");

        // Replace keeps the position and is undoable.
        var edited = list[0].Snapshot();
        edited.Opacity = 0.25f;
        ed.Replace(list[0], edited);
        Check(list[0] == edited, "editor: replace swaps in the edited copy");
        ed.Undo();
        Check(!Near(list[0].Opacity, 0.25f), "editor: replace is undoable");

        ed.ReplaceAll(Array.Empty<Layer>());
        Check(list.Count == 0 && ed.SelectedId == null, "editor: a new project empties the list");
        ed.Undo();
        Check(list.Count == 2, "editor: and undo brings the layers back");

        ed.SetAllVisible(false);
        Check(list.All(l => !l.Visible), "editor: hide all");

        // Skins changed: the hands layer stays on the hands.
        static SkinGroup G(string key, params BodySlot[] slots) => new()
        {
            Key = key,
            Parts = slots.Select(s => new SkinPart { Slot = s, ModelGamePath = "", ModelSource = "", Surfaces = new() }).ToList(),
        };
        var before = new List<SkinGroup> { G("body", BodySlot.Body, BodySlot.Legs), G("hands", BodySlot.Hands) };
        var after = new List<SkinGroup> { G("body2", BodySlot.Body, BodySlot.Legs), G("hands2", BodySlot.Hands) };
        var hand = new Layer { GroupKey = "hands" };
        var lost = new Layer { GroupKey = "gone" };
        var kept = new Layer { GroupKey = "body2" };
        var moved = SkinRemap.Apply(before, after, new[] { hand, lost, kept });
        Check(moved && hand.GroupKey == "hands2", "remap: a layer follows its body part to the new skin");
        Check(lost.GroupKey == "body2" && kept.GroupKey == "body2", "remap: an unknown skin goes to the first one; a present one stays");
        Check(!SkinRemap.Apply(before, after, new[] { kept }), "remap: nothing to move reports no change");
    }
}
