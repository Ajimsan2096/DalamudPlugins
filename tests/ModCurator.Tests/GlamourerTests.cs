using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Fixes;
using Newtonsoft.Json.Linq;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Design organizer (learning the user's folders) and the direct edits of Glamourer's design files.</summary>
public static class GlamourerTests
{
    public static void Run()
    {
        Organizer();
        Characters();
        Files(newFormat: true);
        Files(newFormat: false);
        History();
        ParseMods();
    }

    /// <summary>Mod associations as Glamourer writes them now (Version/State/Settings) and as older files did.</summary>
    private static void ParseMods()
    {
        var now = JObject.Parse("""
            {"FileVersion":2,"Identifier":"00000000-0000-0000-0000-000000000001","Name":"Look",
             "Equipment":{"Body":{"ItemId":1,"Apply":true}},
             "Mods":[{"Name":"Bibo+","Directory":"bibo","Version":3,"State":"Enabled","Priority":5,"Settings":{"Size":{"Options":["Big"],"DisableAllUnknown":false}}},
                     {"Name":"Gone","Directory":"gone","Version":3,"State":"RemoveTemporary"}]}
            """);
        var d = new DesignEntry();
        DiskReader.ParseDesign(now, d);
        Check(d.Mods.Count == 2, "new format: both associations read");
        Check(!d.Mods[0].Remove && d.Mods[1].Remove, "new format: State RemoveTemporary means remove");
        var old = JObject.Parse("""{"Mods":[{"Name":"A","Directory":"a","Enabled":true,"Priority":0,"Settings":{"G":["x"]}},{"Name":"B","Directory":"b","Remove":true}]}""");
        var o = new DesignEntry();
        DiskReader.ParseDesign(old, o);
        Check(o.Mods.Count == 2 && !o.Mods[0].Remove && o.Mods[1].Remove, "old format: Remove flag read");
    }

    private static DesignEntry D(string path, int gear = 0, int customize = 0, bool hair = false, string? race = null, int mods = 0)
    {
        var d = new DesignEntry { Id = Guid.NewGuid(), Path = path, Name = path.Split('/').Last(), DataRead = true, GearSlots = gear, CustomizeValues = customize, HairOnly = hair, RaceCode = race, RaceApplied = race != null };
        for (var i = 0; i < mods; i++)
            d.Mods.Add(new ModAssociation { Name = "Mod" + i, Directory = "mod" + i });
        return d;
    }

    private static void Organizer()
    {
        Check(DesignOrganizer.Key(D("a", gear: 3)) == "Outfit", "equipment only is an outfit");
        Check(DesignOrganizer.Key(D("a", customize: 4, hair: true)) == "Hair", "hair only is hair");
        Check(DesignOrganizer.Key(D("a", customize: 9)) == "Appearance", "customize only is appearance");
        Check(DesignOrganizer.Key(D("a", gear: 2, customize: 9)) == "Look", "both is a full look");
        Check(DesignOrganizer.Key(D("a", mods: 1)) == "Mods", "only mods is a mod set");
        Check(DesignOrganizer.Key(D("a")) == null, "nothing applied is unclear");

        var g = new GlamourerState();
        // The user's folders: "Clothes" holds outfits, "Chars/Miqo" holds Miqo'te looks, "Chars/Aura" Au Ra looks.
        g.Designs.AddRange(new[]
        {
            D("Clothes/Coat", gear: 5), D("Clothes/Dress", gear: 4), D("Clothes/Odd look", gear: 4, customize: 3),
            D("Chars/Miqo/Kitty", gear: 2, customize: 20, race: "c0801"), D("Chars/Miqo/Kitty 2", customize: 20, race: "c0801"),
            D("Chars/Aura/Scales", gear: 2, customize: 20, race: "c1401"), D("Chars/Aura/Scales 2", customize: 20, race: "c1401"), D("Chars/Aura/Scales 3", customize: 20, race: "c1401"), D("Chars/Aura/Scales 4", customize: 20, race: "c1401"),
        });
        var outfit = D("New coat", gear: 3);
        var miqo = D("New miqo", customize: 15, race: "c0801");
        var hrothLook = D("Hroth look", gear: 1, customize: 15, race: "c1501");
        var hair = D("Bob", customize: 3, hair: true);
        var unclear = D("Empty");
        var lost = D("Chars/Aura/Lost miqo", customize: 15, race: "c0801");
        var named = D("Clothes", gear: 1);
        var clash = D("Coat", gear: 3);
        g.Designs.AddRange(new[] { outfit, miqo, hrothLook, hair, unclear, lost, named, clash });

        var cfg = new Configuration();
        var plan = DesignOrganizer.Plan(g, cfg);
        string? To(DesignEntry d) => plan.Moves.FirstOrDefault(m => m.Design == d)?.To;
        Check(To(outfit) == "Clothes", $"root outfit goes to the learnt outfit folder ({To(outfit)})");
        Check(To(miqo) == "Chars/Miqo", $"root Miqo'te appearance goes to the Miqo'te folder ({To(miqo)})");
        Check(To(hrothLook) == "Full looks", $"a look of a race with no folder goes to the default ({To(hrothLook)})");
        Check(plan.Moves.First(m => m.Design == hrothLook).NewFolder, "the default folder is new");
        Check(To(hair) == "Hair", $"hair goes to the default hair folder ({To(hair)})");
        Check(To(unclear) == null && plan.Unclear == 1, "a design that applies nothing is not moved");
        Check(To(lost) == "Chars/Miqo", $"a Miqo'te design in the Au Ra folder goes to the Miqo'te folder ({To(lost)})");
        Check(plan.Moves.First(m => m.Design == clash).Clash, "moving onto an existing name is flagged");
        Check(To(D("x")) == null && !plan.Moves.Any(m => m.Design.Folder.Length > 0 && m.Design != lost), "designs already in folders stay");

        Check(plan.Homes["Outfit"] == ("Clothes", true), $"the outfit folder is shown as learnt ({plan.Homes["Outfit"]})");
        Check(plan.Homes["Hair"] == ("Hair", false), "a type with no folder shows its default");
        Check(plan.RaceHomes.GetValueOrDefault("Miqo'te F") == "Chars/Miqo" && plan.RaceHomes.GetValueOrDefault("Au Ra F") == "Chars/Aura", "race folders are listed");
        Check(plan.Counts.GetValueOrDefault("Outfit") == 5 && plan.Counts.GetValueOrDefault("Hair") == 1, $"designs counted by type (outfits {plan.Counts.GetValueOrDefault("Outfit")})");

        cfg.DesignFolderNames["Hair"] = "Hairstyles/";
        cfg.Ignored.Add(DesignOrganizer.NeverMoveKey(outfit.Id));
        plan = DesignOrganizer.Plan(g, cfg);
        Check(To(hair) == "Hairstyles", $"custom default folder names are used ({To(hair)})");
        Check(To(outfit) == null, "designs marked never-move are skipped");
        Check(plan.Homes["Hair"] == ("Hairstyles", false), "the custom default folder is shown");
    }

    /// <summary>Folders per character ("Female Au'Ra", "Male Viera/Casual"…) whose designs only were made on that race.</summary>
    private static void Characters()
    {
        DesignEntry Made(string path, string race) { var d = D(path, gear: 4, customize: 20, race: race); d.RaceApplied = false; return d; }
        var g = new GlamourerState();
        g.Designs.AddRange(new[]
        {
            Made("Female Au'Ra/Female - AST", "c1401"), Made("Female Au'Ra/Female - Casual", "c1401"), Made("Female Au'Ra/Female - BRD", "c1401"),
            Made("Male Viera/Casual/Male - Casualish", "c1701"), Made("Male Viera/Casual/Male - Classy", "c1701"),
            Made("Male Viera/Jobs/Male - Ast", "c1701"), Made("Male Viera/Housewear/Male - Night Clothes", "c1701"),
            // Made on the Au Ra but kept with the Viera on purpose: not applied race, so it stays.
            Made("Male Viera/Casual/Male - Xmas Attempt", "c1401"),
        });
        var looseViera = Made("Male - New", "c1701");
        var looseAura = Made("Female - New", "c1401");
        g.Designs.AddRange(new[] { looseViera, looseAura });
        var plan = DesignOrganizer.Plan(g, new Configuration());
        string? To(DesignEntry d) => plan.Moves.FirstOrDefault(m => m.Design == d)?.To;
        Check(plan.RaceHomes.GetValueOrDefault("Viera M") == "Male Viera", $"the Viera character folder is the top one ({plan.RaceHomes.GetValueOrDefault("Viera M")})");
        Check(plan.RaceHomes.GetValueOrDefault("Au Ra F") == "Female Au'Ra", "the Au Ra character folder is learnt");
        Check(!plan.Homes["Look"].Learnt, $"one character's folder is not the folder for every full look ({plan.Homes["Look"]})");
        Check(To(looseViera) == "Male Viera" && To(looseAura) == "Female Au'Ra", $"loose designs go to their character ({To(looseViera)}, {To(looseAura)})");
        Check(plan.Moves.Count == 2, $"nothing else moves ({plan.Moves.Count})");
        Check(RaceFamilies.Parse("Female Au'Ra") == ("Au Ra", 'F') && RaceFamilies.Parse("Male Viera") == ("Viera", 'M'), "gender-first folder names are read");
    }

    private static void Files(bool newFormat)
    {
        var tag = newFormat ? "new format" : "sort_order.json";
        var dir = Path.Combine(Path.GetTempPath(), "mc_glam_" + Guid.NewGuid().ToString("N"));
        var backup = Path.Combine(dir, "backup");
        Directory.CreateDirectory(Path.Combine(dir, "designs"));
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var mods = new JArray(
            new JObject { ["Name"] = "Broken", ["Directory"] = "broken", ["Enabled"] = true, ["Priority"] = 3, ["Settings"] = new JObject { ["Colour"] = new JArray("Red") } },
            new JObject { ["Name"] = "Fine", ["Directory"] = "fine", ["Enabled"] = true });
        var designA = new JObject { ["Identifier"] = a, ["Name"] = "Old name", ["SortOrderName"] = "Old name", ["Mods"] = mods };
        var designB = new JObject { ["Identifier"] = b, ["Name"] = "Other" };
        if (newFormat)
            designA["FileSystemFolder"] = "Somewhere";
        File.WriteAllText(DesignFiles.DesignFile(dir, a), designA.ToString());
        File.WriteAllText(DesignFiles.DesignFile(dir, b), designB.ToString());
        if (!newFormat)
            File.WriteAllText(DesignFiles.SortOrderFile(dir), new JObject { ["Data"] = new JObject { [a.ToString()] = "Somewhere/Old name", [b.ToString()] = "Other" }, ["EmptyFolders"] = new JArray(), ["LockedPaths"] = new JArray() }.ToString());

        JObject Read(Guid id) => JObject.Parse(File.ReadAllText(DesignFiles.DesignFile(dir, id)));
        string? Sort(Guid id) => newFormat ? null : JObject.Parse(File.ReadAllText(DesignFiles.SortOrderFile(dir)))["Data"]?[id.ToString()]?.ToString();

        // Move and rename A, move B to a nested folder.
        var edits = new List<DesignEdit>
        {
            new() { Id = a, Folder = "Looks/Miqo", Leaf = "Old name", Name = "New name", OldFolder = "Somewhere", OldName = "Old name" },
            new() { Id = b, Folder = "Outfits", Leaf = "Other", OldName = "Other" },
        };
        var (done, error) = DesignFiles.Apply(dir, backup, edits);
        Check(done == 2 && error == null, $"[{tag}] two designs changed ({done}, {error})");
        var ja = Read(a);
        Check(ja["FileSystemFolder"]?.ToString() == "Looks/Miqo" && ja["Name"]?.ToString() == "New name", $"[{tag}] folder and name written");
        Check(ja["SortOrderName"] == null, $"[{tag}] a sort name equal to the old name is dropped");
        Check(File.Exists(Path.Combine(backup, "designs", a + ".json")), $"[{tag}] design backed up");
        Check(!Directory.EnumerateFiles(dir, "*.mctmp", SearchOption.AllDirectories).Any(), $"[{tag}] no temporary files left");
        if (!newFormat)
        {
            Check(Sort(a) == "Looks/Miqo/New name", $"[{tag}] sort order path of A ({Sort(a)})");
            Check(Sort(b) == "Outfits/Other", $"[{tag}] sort order path of B ({Sort(b)})");
            Check(File.Exists(Path.Combine(backup, "sort_order.json")), $"[{tag}] sort order backed up");
        }

        // Back to the root.
        (done, _) = DesignFiles.Apply(dir, backup, new List<DesignEdit> { new() { Id = b, Folder = string.Empty, Leaf = "Other" } });
        Check(done == 1 && Read(b)["FileSystemFolder"] == null, $"[{tag}] moving to the root removes the folder");
        if (!newFormat)
            Check(Sort(b) == "Other", $"[{tag}] sort order path at the root ({Sort(b)})");

        // Remove an association, then add it back whole.
        var remove = new DesignEdit { Id = a, RemoveMods = { new JObject { ["Name"] = "Broken", ["Directory"] = "BROKEN" } } };
        (done, _) = DesignFiles.Apply(dir, backup, new List<DesignEdit> { remove });
        var left = Read(a)["Mods"] as JArray;
        Check(done == 1 && left?.Count == 1 && left[0]["Name"]?.ToString() == "Fine", $"[{tag}] association removed");
        Check(remove.Removed.Count == 1 && remove.Removed[0]["Settings"]?["Colour"]?[0]?.ToString() == "Red", $"[{tag}] the removed association is kept whole");
        (done, _) = DesignFiles.Apply(dir, backup, new List<DesignEdit> { new() { Id = a, AddMods = remove.Removed.ToList() } });
        left = Read(a)["Mods"] as JArray;
        Check(done == 1 && left?.Count == 2 && left.Any(m => m["Priority"]?.Value<int>() == 3), $"[{tag}] association added back with its settings");
        (done, _) = DesignFiles.Apply(dir, backup, new List<DesignEdit> { new() { Id = a, AddMods = remove.Removed.ToList() } });
        Check(done == 0, $"[{tag}] adding an association that is already there changes nothing");

        var (_, missing) = DesignFiles.Apply(dir, backup, new List<DesignEdit> { new() { Id = Guid.NewGuid(), Folder = "X" } });
        Check(missing != null, $"[{tag}] a missing design is reported");
        Directory.Delete(dir, true);
    }

    private static void History()
    {
        var id = Guid.NewGuid();
        var move = new DesignEdit { Id = id, Folder = "Outfits", OldFolder = "", OldName = "Coat" };
        var step = new ChangeStep { Kind = ChangeKind.DesignMove, Items = DesignHistory.Items(new List<DesignEdit> { move }, ChangeKind.DesignMove) };
        var now = new DesignEntry { Id = id, Name = "Coat", Path = "Outfits/Coat" };
        var undo = DesignHistory.UndoEdits(step, g => g == id ? now : null);
        Check(undo.Count == 1 && undo[0].Folder == "" && undo[0].Leaf == "Coat", "undoing a move puts the design back in its old folder");

        var rename = new DesignEdit { Id = id, Name = "Coat (2)", OldName = "Coat" };
        step = new ChangeStep { Kind = ChangeKind.DesignRename, Items = DesignHistory.Items(new List<DesignEdit> { rename }, ChangeKind.DesignRename) };
        now = new DesignEntry { Id = id, Name = "Coat (2)", Path = "Coat (2)" };
        undo = DesignHistory.UndoEdits(step, g => g == id ? now : null);
        Check(undo.Count == 1 && undo[0].Name == "Coat" && undo[0].Folder == null, "undoing a rename restores the old name only");

        var mods = new DesignEdit { Id = id };
        mods.Removed.Add(new JObject { ["Name"] = "Broken", ["Directory"] = "broken", ["Priority"] = 3 });
        step = new ChangeStep { Kind = ChangeKind.DesignMods, Items = DesignHistory.Items(new List<DesignEdit> { mods }, ChangeKind.DesignMods) };
        undo = DesignHistory.UndoEdits(step, g => g == id ? now : null);
        Check(undo.Count == 1 && undo[0].AddMods.Count == 1 && undo[0].AddMods[0]["Priority"]?.Value<int>() == 3, "undoing an association removal adds it back whole");
        Check(DesignHistory.UndoEdits(step, _ => null).Count == 0, "designs that are gone are skipped");
    }
}
