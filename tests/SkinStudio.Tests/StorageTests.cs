using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class StorageTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "skinstudio-storage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            RunProject(Path.Combine(root, "project"));
            RunUntrusted(Path.Combine(root, "untrusted"));
            RunMod(Path.Combine(root, "mod"));
            RunPmp(Path.Combine(root, "pmp"));
            RunUnsaved(Path.Combine(root, "unsaved"));
            RunNames();
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static LayerMask Erased()
    {
        var mask = LayerMask.For(8, 8);
        mask.Alpha[0] = 0;
        mask.Revision++;
        return mask;
    }

    private static string Text(string mod) => File.ReadAllText(Path.Combine(mod, ProjectFile.Folder, ProjectFile.File));

    private static string[] Files(string mod) => Directory.GetFiles(Path.Combine(mod, ProjectFile.Folder)).Select(f => Path.GetFileName(f)!).OrderBy(f => f).ToArray();

    private static void RunProject(string root)
    {
        var mine = Path.Combine(root, "Users", "Jane");
        var mod = Path.Combine(root, "mod");
        Directory.CreateDirectory(mine);
        File.WriteAllBytes(Path.Combine(mine, "rose.png"), new byte[] { 1, 2, 3 });
        var rose = new Layer { Name = "rose", ImagePath = Path.Combine(mine, "rose.png"), Mask = Erased() };
        var gone = new Layer { Name = "gone", ImagePath = Path.Combine(mine, "gone.png") };
        var open = new Layer { Name = "still open", ImagePath = Path.Combine(mine, "deleted.png"), Image = Builders.Solid(4, 4, 9, 8, 7) };
        var paint = new Layer { Name = "paint", Painted = true, ImagePath = Path.Combine(mine, "old.tex"), Image = Builders.Solid(4, 4, 1, 2, 3) };
        var wet = new Layer { Name = "wet", Kind = LayerKind.Material };
        var body = new SavedBody { Model = "c0201", Skins = new() { new SavedSkin { Key = "k", Slots = new() { BodySlot.Legs } } } };

        var missing = ProjectWriter.Write(mod, new[] { rose, gone, open, paint, wet }, body);
        Check(missing.Select(l => l.Name).SequenceEqual(new[] { "gone" }), "project: it says which picture could not be kept");
        Check(!Text(mod).Contains("Jane") && !Text(mod).Contains(root), "project: the user's folders are not written in it");
        Check(rose.ImagePath.Contains("Jane"), "project: the open layers keep their own pictures");
        Check(Files(mod).SequenceEqual(new[] { $"{rose.Id:N}.png", $"{rose.Id:N}.mask", $"{open.Id:N}.tex", $"{paint.Id:N}.tex", ProjectFile.File }.OrderBy(f => f)), "project: pictures, paintings and masks go with it");

        var loaded = ProjectFile.Load(mod);
        Check(loaded.Body is { Model: "c0201" } b && b.Skins.Single().Slots.Single() == BodySlot.Legs, "project: the body it was made on comes back");
        Check(loaded.Layers.Count == 5 && loaded.Layers[0].Mask is { IsFull: false } && File.Exists(loaded.Layers[0].ImagePath), "project: and its layers");
        Check(Path.GetFileName(loaded.Layers[1].ImagePath) == "gone.png" && !File.Exists(loaded.Layers[1].ImagePath), "project: a lost picture is still called by its name");
        Check(loaded.Layers[4].ImagePath.Length == 0, "project: a layer without a picture has no path");

        // Open it, duplicate a layer, delete the first one and save: the copy still uses the first one's file.
        var copy = loaded.Layers[0].Clone();
        ProjectWriter.Write(mod, new[] { copy }, body, new[] { copy.ImagePath });
        Check(File.ReadAllBytes(Path.Combine(mod, ProjectFile.Folder, $"{copy.Id:N}.png")).Length == 3 && File.Exists(copy.ImagePath), "project: the copy of a deleted layer keeps its picture");
        ProjectWriter.Write(mod, new[] { copy }, body);
        Check(Files(mod).Length == 3, "project: what no layer uses goes away");
        ProjectWriter.Write(mod, ProjectFile.Load(mod).Layers, body);
        Check(ProjectFile.Load(mod).Layers.Single().ImagePath is var same && File.Exists(same), "project: saving over the mod it was opened from keeps its pictures");
    }

    private static void RunUntrusted(string root)
    {
        var dir = Path.Combine(root, "mod", ProjectFile.Folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(root, "secret.png"), "x");
        void Project(object project) => File.WriteAllText(Path.Combine(dir, ProjectFile.File), JsonConvert.SerializeObject(project));
        var paths = new[] { Path.Combine(root, "secret.png"), "../../secret.png", "..\\..\\secret.png", "C:\\Users\\Jane\\secret.png", "\\\\server\\share\\secret.png", "..", "C:secret.png" };
        Project(new { Version = 1, Layers = paths.Select(p => new Layer { ImagePath = p }) });
        var loaded = ProjectFile.Load(Path.Combine(root, "mod"));
        Check(loaded.Layers.Count == paths.Length && loaded.Layers.All(l => l.ImagePath.Length == 0 || Path.GetDirectoryName(l.ImagePath) == dir && !File.Exists(l.ImagePath)), "someone's project: pictures are only taken from its own folder");
        Check(loaded.Body == null, "someone's project: one of an earlier version opens without its body");

        File.WriteAllText(Path.Combine(dir, ProjectFile.File), "{\"Version\":2,\"Body\":null,\"Layers\":[null,{\"Name\":null,\"ImagePath\":null,\"GroupKey\":null}]}");
        var odd = ProjectFile.Load(Path.Combine(root, "mod")).Layers.Single();
        Check(odd is { Name: "", ImagePath: "", GroupKey: "" }, "someone's project: empty values don't break it");

        foreach (var body in new[] { "{\"Skins\":[null,{\"Key\":null,\"Slots\":null}]}", "{\"Skins\":null}", "{\"Skins\":[{\"Slots\":[\"Wings\"]}]}", "[]", "3" })
        {
            File.WriteAllText(Path.Combine(dir, ProjectFile.File), $"{{\"Version\":2,\"Body\":{body},\"Layers\":[{{\"GroupKey\":\"a\"}}]}}");
            var strange = ProjectFile.Load(Path.Combine(root, "mod"));
            SkinRemap.Apply(strange.Body, new[] { new SkinGroup { Key = "b", Parts = new() { new SkinPart { Slot = BodySlot.Body, ModelGamePath = "", ModelSource = "", Surfaces = new() } } } }, strange.Layers);
            Check(strange.Layers.Single().GroupKey == "b", $"someone's project: an odd body doesn't break it ({body})");
        }

        Project(new { Version = ProjectFile.Version + 1, Layers = Array.Empty<Layer>() });
        var refused = false;
        try { ProjectFile.Load(Path.Combine(root, "mod")); }
        catch (InvalidDataException) { refused = true; }
        Check(refused, "someone's project: one of a newer version is not opened halfway");
    }

    private static void RunMod(string mod)
    {
        const string a = "chara/a/one.tex", b = "chara/b/two.tex", c = "chara/b/three.tex";
        string At(string game) => Path.Combine(mod, game.Replace('/', Path.DirectorySeparatorChar));
        void Save(string content, params string[] games)
        {
            using var w = new ModWriter(mod);
            foreach (var g in games)
                File.WriteAllText(w.Stage(g), content);
            w.Commit(new JObject { ["Name"] = content });
        }
        using (var w = new ModWriter(mod))
            File.WriteAllText(w.Stage(a), "half");
        Check(!Directory.Exists(mod), "save: a new mod that could not be finished leaves nothing behind");

        Save("first", a, b);
        Check(JObject.Parse(File.ReadAllText(Path.Combine(mod, "default_mod.json")))["Files"]![a]!.ToString() == "chara\\a\\one.tex", "save: the mod lists its files as Penumbra does");
        var before = File.ReadAllText(Path.Combine(mod, "default_mod.json"));
        using (var w = new ModWriter(mod))
        {
            File.WriteAllText(w.Stage(a), "half");
            Check(File.ReadAllText(At(a)) == "first", "save: the old textures stay while the new ones are made");
        }
        Check(File.ReadAllText(At(a)) == "first" && File.ReadAllText(At(b)) == "first" && File.ReadAllText(Path.Combine(mod, "default_mod.json")) == before && !Directory.Exists(Path.Combine(mod, ProjectFile.Folder, "new")),
              "save: one that fails leaves the mod saved before as it was");

        Directory.CreateDirectory(Path.Combine(mod, "chara", "option"));
        File.WriteAllText(Path.Combine(mod, "chara", "option", "mine.tex"), "added in Penumbra");
        Save("second", c);
        Check(File.ReadAllText(At(c)) == "second" && !File.Exists(At(a)) && !File.Exists(At(b)) && !Directory.Exists(Path.GetDirectoryName(At(a))), "save: textures that are no longer painted go away");
        Check(File.Exists(Path.Combine(mod, "chara", "option", "mine.tex")), "save: files added to the mod by hand stay");

        var outside = Path.Combine(Path.GetDirectoryName(mod)!, "outside.txt");
        File.WriteAllText(outside, "x");
        File.WriteAllText(Path.ChangeExtension(outside, ".tex"), "x");
        File.WriteAllText(Path.Combine(mod, "note.txt"), "x");
        Directory.CreateDirectory(Path.Combine(mod, ProjectFile.Folder));
        File.WriteAllText(Path.Combine(mod, ProjectFile.Folder, "p.tex"), "x");
        File.WriteAllText(Path.Combine(mod, "default_mod.json"), new JObject { ["Files"] = new JObject { ["1"] = "..\\outside.txt", ["2"] = outside, ["3"] = "note.txt", ["4"] = "chara\\..\\..\\outside.txt", ["5"] = "..\\outside.tex", ["6"] = "skinstudio\\p.tex" } }.ToString());
        Save("third", c);
        Check(File.Exists(outside) && File.Exists(Path.ChangeExtension(outside, ".tex")) && File.Exists(Path.Combine(mod, "note.txt")) && File.Exists(Path.Combine(mod, ProjectFile.Folder, "p.tex")), "save: a mod from someone else can't have other files removed");
        var refused = false;
        using (var w = new ModWriter(mod))
            foreach (var path in new[] { "chara/../../outside.tex", "skinstudio/a.tex", "chara/run.exe" })
                try { w.Stage(path); refused = false; break; }
                catch (InvalidDataException) { refused = true; }
        Check(refused, "save: nothing is written outside the mod, nor over the project");
    }

    private static void RunPmp(string root)
    {
        var mod = Path.Combine(root, "mod");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "p.png"), "picture");
        Layer L(string name) => new() { Name = name, ImagePath = Path.Combine(root, "p.png"), Mask = Erased() };
        Layer shown = L("shown"), hidden = L("hidden"), guide = L("guide");
        hidden.Visible = false;
        guide.Guide = true;
        using (var w = new ModWriter(mod))
        {
            File.WriteAllText(w.Stage("chara/a.tex"), "texture");
            ProjectWriter.Write(mod, new[] { shown, hidden, guide }, new SavedBody { Model = "c0201" });
            w.Commit(new JObject { ["Name"] = "mod" });
        }
        var pmp = Path.Combine(root, "mod.pmp");
        string[] Entries()
        {
            using var zip = ZipFile.OpenRead(pmp);
            return zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }
        PmpFile.Write(mod, pmp, false);
        Check(Entries().SequenceEqual(new[] { "chara/a.tex", "default_mod.json", "meta.json" }), "share: a .pmp only has the finished mod");
        PmpFile.Write(mod, pmp, true);
        Check(Entries().SequenceEqual(new[] { "chara/a.tex", "default_mod.json", "meta.json", $"skinstudio/{shown.Id:N}.mask", $"skinstudio/{shown.Id:N}.png", "skinstudio/project.json" }.OrderBy(n => n, StringComparer.Ordinal)),
              "share: with layers, it has the visible ones, without guides or hidden layers");
        var there = Path.Combine(root, "there");
        ZipFile.ExtractToDirectory(pmp, there);
        var opened = ProjectFile.Load(there);
        Check(opened.Layers.Single().Name == "shown" && File.Exists(opened.Layers[0].ImagePath) && opened.Layers[0].Mask != null && opened.Body?.Model == "c0201" && !Text(there).Contains("guide"), "share: and opens somewhere else");
        Check(ProjectFile.Load(mod).Layers.Count == 3, "share: the mod in Penumbra keeps them all");

        // Penumbra's compression and antivirus programs open a mod's files right after they are written.
        var texture = Path.Combine(mod, "chara", "a.tex");
        var taken = new FileStream(texture, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var packing = Task.Run(() => PmpFile.Write(mod, pmp, true));
        var waited = !packing.Wait(500);
        taken.Dispose();
        packing.Wait();
        using (var zip = ZipFile.OpenRead(pmp))
        using (var packed = new StreamReader(zip.GetEntry("chara/a.tex")!.Open()))
            Check(waited && packed.ReadToEnd() == "texture", "share: a file that is taken is waited for, and goes in whole");

        Directory.Delete(Path.Combine(mod, ProjectFile.Folder), true);
        var failed = false;
        try { PmpFile.Write(mod, pmp, true); }
        catch (IOException) { failed = true; }
        Check(failed && Entries().Length == 6 && Directory.GetFiles(root, "*.tmp").Length == 0, "share: a .pmp that can't be made leaves the one before");
    }

    private static void RunUnsaved(string root)
    {
        var store = new UnsavedStore(root);
        Check(store.Find().Count == 0, "not saved: nothing at first");
        var layer = new Layer { Name = "work", Painted = true, Image = Builders.Solid(4, 4, 5, 6, 7), Mask = Erased() };
        Check(store.Keep(new[] { layer }, new SavedBody { Model = "c0801" }, new ProjectName("Dragon", "Dragon mod"), "me").Result, "not saved: a copy is kept");
        var copy = store.Find().Single();
        Check(copy is { Name: "Dragon", Mod: "Dragon mod", Author: "me", Layers: 1 }, "not saved: it says which project it is and where it was saved before");
        var back = ProjectFile.Load(store.FolderOf(copy));
        Check(back.Layers.Single().Id == layer.Id && File.Exists(back.Layers[0].ImagePath) && back.Layers[0].Mask != null && back.Body?.Model == "c0801", "not saved: its painting and what was erased come back");

        for (var i = 0; i < UnsavedStore.Copies + 1; i++)
            store.Keep(new[] { new Layer { Name = "n" + i } }, null, new ProjectName("n" + i, ""), "");
        store.Done.Wait();
        Check(store.Find().Count == UnsavedStore.Copies + 2, "not saved: copies made in the same second don't replace each other");
        File.SetLastWriteTime(Path.Combine(store.FolderOf(copy), ProjectFile.Folder, ProjectFile.File), DateTime.Now.AddDays(-2));
        Directory.CreateDirectory(Path.Combine(root, "half.tmp"));
        store.Tidy(back.Layers);
        Check(store.Find().Count == UnsavedStore.Copies + 1 && store.Find().Any(c => c.Folder == copy.Folder) && !Directory.Exists(Path.Combine(root, "half.tmp")), "not saved: the last ones stay, and the one in use");
        store.Tidy(Array.Empty<Layer>());
        Check(store.Find().Count == UnsavedStore.Copies && store.Find().All(c => c.Folder != copy.Folder), "not saved: older ones go away");
    }

    private sealed class Host : IProjectHost
    {
        public ProjectName Project { get; set; } = new("Dragon", "Dragon mod");
        public List<string> At = new();
        public void Repaint() { }
        public void Save() { }
        public void Reloaded() => At.Add(Project.Folder);
    }

    private static void RunNames()
    {
        var host = new Host();
        var list = new List<Layer> { new() { Name = "dragon" } };
        var ed = new ProjectEditor(list, host);
        ed.Edit(() => list[0].Opacity = 0.5f);
        host.Project = new("Dragon 2", "Dragon mod");
        ed.ReplaceAll(new[] { new Layer { Name = "rose" } }, new ProjectName("Rose", "Rose mod"));
        Check(host.Project == new ProjectName("Rose", "Rose mod"), "undo: opening a project saves to its mod from then on");
        ed.Edit(() => list[0].Opacity = 0.2f);
        ed.Undo();
        Check(host.Project.Name == "Rose", "undo: a change in it is undone in it");
        ed.Undo();
        Check(list.Single().Name == "dragon" && host.Project == new ProjectName("Dragon 2", "Dragon mod"), "undo: going back to the project before goes back to its mod, so saving doesn't write over the other");
        Check(host.At.Last() == "Dragon mod", "undo: known before the skin is looked at");
        ed.Undo();
        Check(host.Project.Name == "Dragon 2" && Near(list[0].Opacity, 1f), "undo: and goes on from there");
        ed.Redo();
        ed.Redo();
        Check(list.Single().Name == "rose" && host.Project == new ProjectName("Rose", "Rose mod"), "redo: forward again, to the other mod");
    }
}
