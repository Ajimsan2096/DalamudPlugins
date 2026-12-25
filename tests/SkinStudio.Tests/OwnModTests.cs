using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Ipc;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Reads, saves and reads again, with files on disk and a stand-in for Penumbra's mods.</summary>
public static class OwnModTests
{
    private const string Colour = "chara/bibo_mid_base.tex", Normal = "chara/bibo_mid_norm.tex";
    private const string Model = "chara/equipment/e0000/model/c1801e0000_top.mdl";
    private const string Material = "chara/human/c1801/obj/body/b0001/material/v0001/mt_c1801b0001_bibo.mtrl";

    private sealed class FakePenumbra : IModSwitch
    {
        public readonly string Root;
        public readonly Dictionary<string, (int Priority, Dictionary<string, string> Files)> On = new();
        public readonly HashSet<string> Off = new(), OthersTemporary = new();
        public int Refuse;
        public bool Old;
        public int TurnedOff;

        public FakePenumbra(string root) => Root = root;

        public IReadOnlyList<(string Folder, bool Temporary)> EnabledMods(Guid collection) => On.Keys.Select(f => (f, OthersTemporary.Contains(f))).ToList();

        public int TurnOff(Guid collection, string folder)
        {
            if (Old)
                throw new InvalidOperationException("no such IPC");
            if (Refuse != 0)
                return Refuse;
            Off.Add(folder);
            TurnedOff++;
            return 0;
        }

        public int TurnBack(Guid collection, string folder) => Off.Remove(folder) ? 0 : 1;

        public string Resolve(string game) =>
            On.Where(m => !Off.Contains(m.Key) && m.Value.Files.ContainsKey(game)).OrderByDescending(m => m.Value.Priority).Select(m => m.Value.Files[game]).FirstOrDefault() ?? game;

        /// <summary>What the character has loaded: it does not change until it is drawn again.</summary>
        public Dictionary<string, HashSet<string>> Drawn() =>
            new[] { Model, Material, Colour, Normal }.GroupBy(Resolve).ToDictionary(g => g.Key, g => g.ToHashSet());

        public void Install(string folder)
        {
            var dir = Path.Combine(Root, folder);
            var files = (JObject)JObject.Parse(File.ReadAllText(Path.Combine(dir, "default_mod.json")))["Files"]!;
            On[folder] = (On.Where(m => m.Key != folder).Select(m => m.Value.Priority).DefaultIfEmpty(0).Max() + 1,
                          files.Properties().ToDictionary(p => p.Name, p => Path.Combine(dir, p.Value.ToString().Replace('\\', Path.DirectorySeparatorChar))));
        }
    }

    private static ProjectIdentity Project(IEnumerable<Layer> layers, params string[] folders) =>
        new(layers.Select(l => l.Id).ToHashSet(), folders.ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static (List<SkinGroup> Skins, GameFiles Files, BodyScan Scan) Read(FakePenumbra penumbra, ProjectIdentity project, Dictionary<string, string>? before = null)
    {
        var drawn = penumbra.Drawn();
        var on = penumbra.EnabledMods(Guid.Empty);
        var own = OwnMods.Find(penumbra.Root, on.Select(m => m.Folder), project);
        var aside = new ModsAside(penumbra);
        try
        {
            aside.Take(Guid.Empty, on.Where(m => own.Folders.Contains(m.Folder)));
            var files = new GameFiles(drawn, penumbra.Resolve, own.Holds, before);
            var skins = BodyLoader.Load(files, new List<string>());
            return (skins, files, new BodyScan
            {
                Groups = skins, Notes = new(), Collection = Guid.Empty, CollectionName = "", SavedMods = own.Saved.ToList(), Aside = own.Folders.ToHashSet(StringComparer.OrdinalIgnoreCase),
            });
        }
        finally
        {
            aside.Return();
        }
    }

    private static RgbaImage Save(FakePenumbra penumbra, string folder, IReadOnlyList<SkinGroup> skins, IReadOnlyList<Layer> layers, Action<ModWriter>? more = null)
    {
        var dir = Path.Combine(penumbra.Root, folder);
        var painted = TextureJob.Plan(skins, layers).Single().Bake(new BakeOptions(), default);
        using var mod = new ModWriter(dir);
        TexWriter.Write(mod.Stage(Colour), painted);
        more?.Invoke(mod);
        ProjectWriter.Write(dir, layers, SavedBody.Of(skins, layers));
        mod.Commit(new JObject { ["Name"] = folder });
        penumbra.Install(folder);
        return painted;
    }

    private static int Red(RgbaImage img, float u, float v) => Builders.Px(img, (int)(u * img.Width), (int)(v * img.Height))[0];

    private static Layer Tattoo(string key, float at) => new()
    {
        Name = "tattoo", GroupKey = key, Center = new(at, at), Size = new(0.2f, 0.2f), Opacity = 0.5f, Image = Builders.Solid(32, 32, 0, 0, 0),
    };

    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "skinstudio-own-" + Guid.NewGuid().ToString("N"));
        try
        {
            RunAll(root);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void RunAll(string root)
    {
        var body = Path.Combine(root, "Body mod");
        Directory.CreateDirectory(body);
        byte[] Mdl(float size) => Builders.Mdl(new[] { Vector3.Zero, Vector3.UnitX * size, Vector3.UnitY, new Vector3(size, 1, 0) }, Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
                                               new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One }, new ushort[] { 0, 1, 2, 1, 3, 2 }, "/mt_c0201b0001_bibo.mtrl");
        File.WriteAllBytes(Path.Combine(body, "top.mdl"), Mdl(1));
        File.WriteAllBytes(Path.Combine(body, "skin.mtrl"), Builders.Mtrl("skin.shpk", (Colour, MtrlReader.SamplerDiffuse, false), (Normal, MtrlReader.SamplerNormal, false)));
        File.WriteAllBytes(Path.Combine(body, "base.tex"), TexWriter.ToBytes(Builders.Solid(256, 256, 200, 150, 120)));
        File.WriteAllBytes(Path.Combine(body, "norm.tex"), TexWriter.ToBytes(Builders.Solid(256, 256, 128, 128, 255)));
        FakePenumbra Fresh()
        {
            var p = new FakePenumbra(root);
            p.On["Body mod"] = (0, new()
            {
                [Model] = Path.Combine(body, "top.mdl"), [Material] = Path.Combine(body, "skin.mtrl"),
                [Colour] = Path.Combine(body, "base.tex"), [Normal] = Path.Combine(body, "norm.tex"),
            });
            return p;
        }

        var penumbra = Fresh();
        var clean = Read(penumbra, Project(Array.Empty<Layer>())).Skins;
        var tattoo = Tattoo(clean[0].Key, 0.25f);
        var layers = new List<Layer> { tattoo };
        var first = Save(penumbra, "My skin", clean, layers);
        Check(Red(clean[0].Diffuse!.Image, 0.25f, 0.25f) == 200 && Red(first, 0.25f, 0.25f) == 100, "own mod: a tattoo at half strength halves the skin");
        Check(penumbra.Resolve(Colour).Contains("My skin"), "own mod: the saved mod is what the game shows");

        for (var i = 1; i <= 3; i++)
        {
            var (again, files, _) = Read(penumbra, Project(layers, "My skin"));
            Check(again[0].Diffuse!.Source == Path.Combine(body, "base.tex") && files.Covering == null, $"own mod: reading {i} takes the skin of the body mod under it");
            Check(Save(penumbra, "My skin", again, layers).Pixels.SequenceEqual(first.Pixels), $"own mod: save {i} after reading again is the same, not darker");
        }
        Check(penumbra.TurnedOff == 3 && penumbra.Off.Count == 0 && penumbra.Resolve(Colour).Contains("My skin"), "own mod: it is on again after each reading");

        var under = Read(penumbra, Project(layers)).Skins;
        Check(Red(under[0].Diffuse!.Image, 0.25f, 0.25f) == 200, "own mod: known by its layers when the project forgot where it was saved");
        tattoo.Center = new(0.75f, 0.75f);
        var moved = Save(penumbra, "My skin", under, layers);
        Check(Red(moved, 0.25f, 0.25f) == 200 && Red(moved, 0.75f, 0.75f) == 100, "own mod: a tattoo that is moved leaves no mark where it was");

        Save(penumbra, "My skin, copy", under, layers);
        var both = Read(penumbra, Project(layers, "My skin, copy"));
        Check(both.Skins[0].Diffuse!.Source == Path.Combine(body, "base.tex") && both.Scan.Aside.Count == 2, "own mod: saved under two names, neither counts as skin");

        // Another project: the first tattoo is now part of the skin.
        var second = new List<Layer> { Tattoo(clean[0].Key, 0.25f) };
        penumbra.On.Remove("My skin, copy");
        Check(!both.Scan.Fits(Project(second)) && both.Scan.Fits(Project(layers, "My skin, copy")), "own mod: a new project needs the skin read again, the same one doesn't");
        var over = Read(penumbra, Project(second, "Second"));
        Check(Red(over.Skins[0].Diffuse!.Image, 0.75f, 0.75f) == 100 && over.Scan.Aside.Count == 0, "own mod: tattoos of other projects stay under a new one");
        Check(over.Scan.Fits(Project(second, "Second")) && !over.Scan.Fits(Project(second, "Second", "My skin")), "own mod: saving over a mod that is in the skin needs it read again without it");
        Save(penumbra, "Second", over.Skins, second);
        over.Scan.Saved(new SavedMod("Second", second.Select(l => l.Id).ToHashSet()));
        Check(over.Scan.Fits(Project(second, "Second")) && !over.Scan.Fits(Project(Array.Empty<Layer>())), "own mod: after saving, the project goes on with the same reading; a new one reads it in");
        var stacked = Read(penumbra, Project(second, "Second")).Skins[0].Diffuse!.Image;
        Check(Red(stacked, 0.75f, 0.75f) == 100 && Red(stacked, 0.25f, 0.25f) == 200, "own mod: only the project's own mod is set aside");

        RunWhole(Fresh(), clean, layers, Mdl);
        RunRefused(Fresh(), clean, layers, body);

        var own = OwnMods.Find(root, new[] { "My skin", "Body mod", "gone" }, Project(layers));
        Check(own.Saved.Count == 1 && own.Holds(Path.Combine(root, "My skin", "chara", "a.tex")), "own mod: a mod without a project is never one of ours");
        Check(!own.Holds(Path.Combine(root, "My skin 2", "a.tex")) && !own.Holds(root + "2/My skin/a.tex") && !own.Holds(Colour) && own.Owner(Path.Combine(root, "loose.tex")) == null,
              "own mod: files of other folders are not its files");
        Check(FacePaintSkin.GamePath("C:\\mods\\My skin\\chara\\common\\texture\\decal_face\\_decal_3.tex", new Dictionary<string, string>(), 3) == FacePaintSkin.GamePathOf(3),
              "own mod: a face paint loaded from a file is known by its number, not by where the file is");
    }

    /// <summary>A saved mod with a model and a material too, as with a split face or a wet skin.</summary>
    private static void RunWhole(FakePenumbra penumbra, IReadOnlyList<SkinGroup> clean, IReadOnlyList<Layer> layers, Func<float, byte[]> mdl)
    {
        Save(penumbra, "Whole", clean, layers, mod =>
        {
            File.WriteAllBytes(mod.Stage(Model), mdl(3));
            File.WriteAllBytes(mod.Stage(Material), Builders.Mtrl("skin.shpk", ("chara/bodystudio/own.tex", MtrlReader.SamplerDiffuse, false), (Normal, MtrlReader.SamplerNormal, false)));
        });
        var skin = Read(penumbra, Project(layers, "Whole")).Skins.Single();
        Check(skin.Key == clean[0].Key && skin.Surfaces.Single().Positions.Max(p => p.X) < 1.01f, "own mod: its model and material are set aside with its textures");
    }

    private static void RunRefused(FakePenumbra penumbra, IReadOnlyList<SkinGroup> clean, IReadOnlyList<Layer> layers, string body)
    {
        Save(penumbra, "Stuck", clean, layers);
        void Left(string why)
        {
            var (_, files, _) = Read(penumbra, Project(layers, "Stuck"));
            Check(files.Covering?.Contains("Stuck") == true, $"own mod: {why}: it is said, not painted over");
            var known = Read(penumbra, Project(layers, "Stuck"), new() { [Colour] = Path.Combine(body, "base.tex") });
            Check(known.Files.Covering == null && Red(known.Skins[0].Diffuse!.Image, 0.75f, 0.75f) == 200, $"own mod: {why}: the skin of the last reading is used");
        }
        penumbra.Refuse = 19;
        Left("Penumbra refuses to turn it off");
        (penumbra.Refuse, penumbra.Old) = (0, true);
        Left("an older Penumbra can't turn it off");
        penumbra.Old = false;
        penumbra.OthersTemporary.Add("Stuck");
        Left("another plugin turned it on for a while");
        Check(penumbra.TurnedOff == 0 && penumbra.Off.Count == 0, "own mod: another plugin's setting is not touched");

        penumbra.OthersTemporary.Clear();
        var aside = new ModsAside(penumbra);
        aside.Take(Guid.Empty, new[] { ("Stuck", false) });
        aside.Close();
        aside.Take(Guid.Empty, new[] { ("Stuck", false) });
        Check(penumbra.TurnedOff == 1 && penumbra.Off.Count == 0, "own mod: unloading the plugin in the middle of a reading turns it on again, for good");
    }
}
