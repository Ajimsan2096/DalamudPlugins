using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class BodyTests
{
    private sealed class FakeFiles : IGameFiles
    {
        public Dictionary<string, string> LoadedMap { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Resolved { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> Loaded => LoadedMap;
        public string Resolve(string gamePath) => Resolved.TryGetValue(gamePath, out var r) ? r : gamePath;
        public byte[]? Read(string source) => Files.TryGetValue(source, out var b) ? b : null;
    }

    private static byte[] Tri(string material) => TriAt(material, Vector3.Zero);

    private static byte[] TriAt(string material, Vector3 at) => Builders.Mdl(
        new[] { at, at + Vector3.UnitX, at + Vector3.UnitY }, new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
        new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY }, new ushort[] { 0, 1, 2 }, material);

    public static void Run()
    {
        const string body = "chara/human/c1801/obj/body/b0001";
        var tex = TexWriter.ToBytes(Builders.Solid(16, 16, 200, 150, 120));
        var nrm = TexWriter.ToBytes(Builders.Solid(16, 16, 128, 128, 255));
        var skin = Builders.Mtrl("skin.shpk", ($"{body}/texture/c1801b0001_base.tex", MtrlReader.SamplerDiffuse, false),
                                              ($"{body}/texture/c1801b0001_norm.tex", MtrlReader.SamplerNormal, false));
        var cloth = Builders.Mtrl("character.shpk", ("chara/equipment/e0100/texture/v01_c0201e0100_top_base.tex", MtrlReader.SamplerDiffuse, false));

        var f = new FakeFiles();
        f.LoadedMap["chara/equipment/e0100/model/c0201e0100_top.mdl"] = "chara/equipment/e0100/model/c0201e0100_top.mdl";
        f.Files["chara/equipment/e0100/model/c0201e0100_top.mdl"] = Tri("/mt_c0201b0001_a.mtrl");
        f.LoadedMap[$"{body}/material/v0001/mt_c1801b0001_a.mtrl"] = @"C:\mods\body\skin.mtrl";
        f.Files[@"C:\mods\body\skin.mtrl"] = skin;
        f.LoadedMap["chara/equipment/e0000/model/c1801e0000_dwn.mdl"] = @"C:\mods\body\legs.mdl";
        f.Files[@"C:\mods\body\legs.mdl"] = Tri("/mt_c0201b0001_a.mtrl");
        f.LoadedMap["chara/equipment/e0100/model/c0201e0100_glv.mdl"] = "chara/equipment/e0100/model/c0201e0100_glv.mdl";
        f.Files["chara/equipment/e0100/model/c0201e0100_glv.mdl"] = Tri("/mt_c0201e0100_glv_a.mtrl");
        f.Files["chara/equipment/e0100/material/v0001/mt_c0201e0100_glv_a.mtrl"] = cloth;
        f.Files["chara/human/c0201/obj/body/b0001/model/c0201b0001_glv.mdl"] = TriAt("/mt_c0201b0001_a.mtrl", new Vector3(3, 0, 0));
        f.LoadedMap[$"{body}/texture/c1801b0001_base.tex"] = @"C:\mods\body\base.tex";
        f.Files[@"C:\mods\body\base.tex"] = tex;
        f.Files[$"{body}/texture/c1801b0001_norm.tex"] = nrm;

        Check(BodyLoader.MaterialPath(f, "/mt_c0201b0001_a.mtrl") == $"{body}/material/v0001/mt_c1801b0001_a.mtrl",
              "material: skin named for another race uses the loaded one");
        Check(BodyLoader.MaterialPath(f, "/mt_c0201b0001_b.mtrl") == "chara/human/c0201/obj/body/b0001/material/v0001/mt_c0201b0001_b.mtrl",
              "material: built path when not loaded");
        Check(BodyLoader.MaterialPath(f, "/mt_c0201e0100_glv_a.mtrl") == "chara/equipment/e0100/material/v0001/mt_c0201e0100_glv_a.mtrl",
              "material: gear path");

        var notes = new List<string>();
        var details = new List<string>();
        var groups = BodyLoader.Load(f, notes, details);
        Check(details.Any(d => d.Contains("c1801e0000_dwn.mdl") && d.Contains("1 mesh")) && details.Any(d => d.Contains("skin.shpk, 1 triangles")),
              "details: each model and material read is reported:\n" + string.Join("\n", details));
        Check(groups.Count == 1, $"body: one skin ({groups.Count})");
        var g = groups.FirstOrDefault();
        Check(g != null && g.Slots.SequenceEqual(new[] { BodySlot.Body, BodySlot.Hands, BodySlot.Legs }), "body: torso, hands (fallback) and legs share it");
        Check(g?.Diffuse?.Source == @"C:\mods\body\base.tex" && g.Diffuse.Image.Width == 16, "body: colour texture read from the mod");
        Check(g?.Normal?.Image.Pixels[0] == 128, "body: normal texture read from the game");
        Check(notes.Count == 0, "body: nothing failed: " + string.Join("; ", notes));
        Check(g!.Materials.Count == 1 && g.Materials[0].GamePath == $"{body}/material/v0001/mt_c1801b0001_a.mtrl" &&
              g.Materials[0].Source == @"C:\mods\body\skin.mtrl" && g.Materials[0].Data.SequenceEqual(skin),
              "body: the skin keeps its material once, as loaded (for wet or oily skin)");
        Check(g!.Parts.Single(p => p.Slot == BodySlot.Body).FromGear && !g.Parts.Single(p => p.Slot == BodySlot.Legs).FromGear,
              "body: gear skin only when no base body can be read");

        f.Resolved["chara/equipment/e0000/model/c1801e0000_top.mdl"] = @"C:\mods\body\top.mdl";
        f.Files[@"C:\mods\body\top.mdl"] = Tri("/mt_c0201b0001_a.mtrl");
        var withBase = BodyLoader.Load(f, new List<string>()).Single().Parts.Single(p => p.Slot == BodySlot.Body);
        Check(!withBase.FromGear && withBase.ModelSource == @"C:\mods\body\top.mdl", "body: base body preferred over the gear you wear");

        f.LoadedMap["chara/human/c1801/obj/body/b0001/model/c1801b0001_top.mdl"] = @"C:\mods\body\joins.mdl";
        f.Files[@"C:\mods\body\joins.mdl"] = TriAt("/mt_c0201b0001_a.mtrl", new Vector3(0, 5, 0));
        var torso = BodyLoader.Load(f, new List<string>()).Single().Parts.Where(p => p.Slot == BodySlot.Body).ToList();
        Check(torso.Count == 2 && torso.All(p => !p.FromGear)
              && torso.Any(p => p.ModelSource == @"C:\mods\body\top.mdl") && torso.Any(p => p.ModelSource == @"C:\mods\body\joins.mdl"),
              $"body: smallclothes and the human body model together ({torso.Count})");
        f.Files[@"C:\mods\body\joins.mdl"] = TriAt("/mt_c0201b0001_a.mtrl", new Vector3(0.005f, 0, 0.005f));
        var covered = BodyLoader.Load(f, new List<string>()).Single().Parts.Where(p => p.Slot == BodySlot.Body).ToList();
        Check(covered.Count == 1 && covered[0].ModelSource == @"C:\mods\body\top.mdl", $"body: a join the body covers is left out ({covered.Count})");
        f.Resolved.Clear();
        f.LoadedMap.Remove("chara/human/c1801/obj/body/b0001/model/c1801b0001_top.mdl");

        var pic = Builders.Solid(2, 2, 0, 0, 0);
        var layers = new List<Layer>
        {
            new() { Image = pic, Kind = LayerKind.Color, GroupKey = g!.Key },
            new() { Image = pic, Kind = LayerKind.Normal, GroupKey = "other" },
            new() { Image = pic, Kind = LayerKind.Normal, Mode = PlacementMode.Projected },
        };
        var jobs = TextureJob.Plan(groups, layers);
        Check(jobs.Count == 2, "plan: colour and normal textures");
        Check(jobs.Single(j => j.Kind == LayerKind.Normal).Layers.Count == 1, "plan: a flat layer of another skin is left out, a projected one reaches it");
        Check(jobs.Single(j => j.Kind == LayerKind.Color).Surfaces.Count == 3, "plan: every part's surfaces");
    }

    public static void RunGameBodyUnderGear()
    {
        const string human = "chara/human/c0201/obj/body/b0001";
        var tex = TexWriter.ToBytes(Builders.Solid(16, 16, 200, 150, 120));
        var game = Builders.Mtrl("skin.shpk", ($"{human}/texture/c0201b0001_base.tex", MtrlReader.SamplerDiffuse, false));
        var bibo = Builders.Mtrl("skin.shpk", ("chara/bibo_mid_base.tex", MtrlReader.SamplerDiffuse, false));
        var f = new FakeFiles();
        f.LoadedMap[$"{human}/material/v0001/mt_c0201b0001_a.mtrl"] = @"C:\mods\rue\matte.mtrl";
        f.Files[@"C:\mods\rue\matte.mtrl"] = game;
        f.LoadedMap[$"{human}/material/v0001/mt_c0201b0001_bibo.mtrl"] = @"C:\mods\pores\bibo.mtrl";
        f.Files[@"C:\mods\pores\bibo.mtrl"] = bibo;
        f.Files[$"{human}/texture/c0201b0001_base.tex"] = tex;
        f.Files["chara/bibo_mid_base.tex"] = tex;
        f.LoadedMap["chara/equipment/e0000/model/c0201e0000_glv.mdl"] = @"C:\mods\rue\hands.mdl";
        f.Files[@"C:\mods\rue\hands.mdl"] = TriAt("/mt_c0201b0001_bibo.mtrl", new Vector3(3, 0, 0));
        var at = 0f;
        foreach (var part in new[] { "top", "dwn", "sho" })
        {
            f.LoadedMap[$"chara/equipment/e6141/model/c0201e6141_{part}.mdl"] = $"chara/equipment/e6141/model/c0201e6141_{part}.mdl";
            f.Files[$"chara/equipment/e6141/model/c0201e6141_{part}.mdl"] = Tri("/mt_c0201e6141_top_a.mtrl");
            f.Files[$"chara/equipment/e0000/model/c0201e0000_{part}.mdl"] = TriAt("/mt_c0201b0001_a.mtrl", new Vector3(0, at += 3, 0));
        }

        var details = new List<string>();
        var groups = BodyLoader.Load(f, new List<string>(), details);
        var parts = groups.SelectMany(g => g.Parts).ToList();
        Check(parts.Where(p => p.Slot != BodySlot.Hands).All(p => p.GameBodyUnderGear) && parts.Count(p => p.Slot != BodySlot.Hands) == 3,
              "game body under gear: torso, legs and feet flagged");
        Check(!parts.Single(p => p.Slot == BodySlot.Hands).GameBodyUnderGear, "game body under gear: modded hands not flagged");
        Check(details.Any(d => d.Contains("its base model is the game's own")), "game body under gear: told in the details");

        f.LoadedMap["chara/equipment/e0000/model/c0201e0000_glv.mdl"] = "chara/equipment/e0000/model/c0201e0000_glv.mdl";
        f.Files["chara/equipment/e0000/model/c0201e0000_glv.mdl"] = TriAt("/mt_c0201b0001_a.mtrl", new Vector3(3, 0, 0));
        Check(BodyLoader.Load(f, new List<string>()).SelectMany(g => g.Parts).All(p => !p.GameBodyUnderGear),
              "game body under gear: nothing flagged on an unmodded body");
    }

    public static void RunWornBody()
    {
        const string human = "chara/human/c0101/obj/body/b0001";
        const string gear = "chara/equipment/e6169/model/c0101e6169_dwn.mdl", clothes = "chara/equipment/e0000/model/c0101e0000_dwn.mdl";
        const string wornFile = @"C:\mods\legs\worn.mdl", baseFile = @"C:\mods\body\sfw.mdl";
        var f = new FakeFiles();
        f.LoadedMap[$"{human}/material/v0001/mt_c0101b0001_a.mtrl"] = $"{human}/material/v0001/mt_c0101b0001_a.mtrl";
        f.Files[$"{human}/material/v0001/mt_c0101b0001_a.mtrl"] = Builders.Mtrl("skin.shpk", ($"{human}/texture/c0101b0001_base.tex", MtrlReader.SamplerDiffuse, false));
        f.Files[$"{human}/texture/c0101b0001_base.tex"] = TexWriter.ToBytes(Builders.Solid(16, 16, 200, 150, 120));
        f.LoadedMap[gear] = wornFile;
        f.Resolved[clothes] = baseFile;
        f.Files[baseFile] = Tri("/mt_c0101b0001_a.mtrl");
        f.Files[$"{human}/model/c0101b0001_dwn.mdl"] = TriAt("/mt_c0101b0001_a.mtrl", new Vector3(0, 5, 0));

        List<SkinPart> Legs(List<string>? details = null) =>
            BodyLoader.Load(f, new List<string>(), details).SelectMany(g => g.Parts).Where(p => p.Slot == BodySlot.Legs).ToList();

        f.Files[wornFile] = Builders.Mdl(
            new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new Vector3(0.2f, 0.2f, 0.3f) }, Enumerable.Repeat(Vector3.UnitZ, 4).ToArray(),
            new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One }, new ushort[] { 0, 1, 2, 0, 1, 3 }, "/mt_c0101b0001_a.mtrl");
        var details = new List<string>();
        var legs = Legs(details);
        Check(legs.Count == 1 && legs[0].ModelSource == wornFile && !legs[0].FromGear, "worn body: a modded item with the whole body and more is read as the body");
        Check(details.Any(d => d.Contains("used instead")), "worn body: told in the details");

        f.Files[wornFile] = TriAt("/mt_c0101b0001_a.mtrl", new Vector3(0, 0.5f, 0));
        legs = Legs();
        Check(legs.Count == 1 && legs[0].ModelSource == baseFile, "worn body: an item that shows only part of the skin leaves the base body, without the game's legs over it");

        f.Files[wornFile] = Tri("/mt_c0101b0001_a.mtrl");
        f.LoadedMap[gear] = gear;
        f.Files[gear] = f.Files[wornFile];
        Check(Legs().Single().ModelSource == baseFile, "worn body: the game's own item never replaces a body mod");

        f.Resolved.Clear();
        f.LoadedMap.Remove(gear);
        f.Files[clothes] = f.Files[baseFile];
        Check(Legs().Count == 2, "worn body: without a body mod the game's legs still fill what the smallclothes leave out");
    }
}
