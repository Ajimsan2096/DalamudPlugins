using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Analysis;
using ModCurator.Data;
using Newtonsoft.Json.Linq;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Male / female mods (from their files and names) and refit packs, on a fake mod folder.</summary>
public static class GenderTests
{
    public static void Run()
    {
        // ---------------------------------------------------------------- reading gender
        Check(Genders.FromPaths(new[] { "chara/human/c0101/obj/body/b0001/texture/c0101b0001_base.tex" }) == 'M', "TBSE body files (c0101) are male");
        Check(Genders.FromPaths(new[] { "chara/equipment/e6001/model/c0201e6001_top.mdl" }) == 'F', "c0201 gear is female");
        Check(Genders.FromPaths(new[] { "chara/equipment/e6001/model/c0101e6001_top.mdl", "chara/equipment/e6001/model/c0201e6001_top.mdl" }) == null, "both genders: unisex");
        Check(Genders.FromName("Drenched Wet Skin TBSE 7.0") == 'M', "TBSE in the name is male");
        Check(Genders.FromName("[HS] Bibo+ Mani-Pedi Megapack") == 'F', "Bibo in the name is female");
        Check(Genders.FromName("Mani Pedi Mega Pack") == null, "no gender in the name");
        Check(Genders.OfFolder("Gear/Gear - Female/Body") == 'F' && Genders.OfFolder("Bodies/TBSE") == 'M' && Genders.OfFolder("Gear/Weapons") == null, "folder names");
        Check(Genders.Swap("Gear/Personal - Female/Outfits", 'M') == "Gear/Personal - Male/Outfits", "swap Female → Male in a path");

        // ---------------------------------------------------------------- organizing
        var root = Path.Combine(Path.GetTempPath(), "mcg_" + Guid.NewGuid().ToString("N"));
        void W(string path, object o) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JToken.FromObject(o).ToString()); }
        var n = 0;
        ModEntry Mk(string path, params string[] games)
        {
            var dir = "g" + (++n);
            var files = new Dictionary<string, string>();
            var k = 0;
            foreach (var g in games)
            {
                var local = $"files/f{++k}_{Path.GetFileName(g)}";
                files[g] = local;
                Directory.CreateDirectory(Path.Combine(root, dir, "files"));
                File.WriteAllText(Path.Combine(root, dir, local), dir + k);
            }
            W(Path.Combine(root, dir, "meta.json"), new { Name = path.Split('/').Last() });
            W(Path.Combine(root, dir, "default_mod.json"), new { Files = files });
            return new ModEntry { Dir = dir, Name = path.Split('/').Last(), Path = path };
        }
        string Gear(string race, int e, string slot) => $"chara/equipment/e{e:0000}/model/{race}e{e:0000}_{slot}.mdl";
        string Body(string race, int i) => $"chara/human/{race}/obj/body/b000{i}/texture/{race}b000{i}_base.tex";
        string[] Feet(string race, int from) => Enumerable.Range(from, 10).Select(e => Gear(race, e, "sho")).ToArray();

        try
        {
            var mods = new List<ModEntry>
            {
                Mk("Gear/Gear - Female/Body/Top A", Gear("c0201", 100, "top")), Mk("Gear/Gear - Female/Body/Top B", Gear("c0201", 101, "top")),
                Mk("Gear/Personal - Female/Outfits/Set A", Gear("c0201", 110, "top"), Gear("c0201", 110, "dwn")),
                Mk("Gear/Personal - Female/Outfits/Set B", Gear("c0201", 111, "top"), Gear("c0201", 111, "dwn")),
                Mk("Bodies/TBSE/The Body SE", Body("c0101", 1)), Mk("Bodies/TBSE/Wet skin TBSE", Body("c0101", 2)),
                Mk("Bodies/Tattoos/Tattoo A", "chara/common/texture/decal_body_a.tex"), Mk("Bodies/Tattoos/Tattoo B", "chara/common/texture/decal_body_b.tex"),
                Mk("Bodies/Tattoos/Tattoo C", "chara/common/texture/skin_c.tex"),
                Mk("Peaky x Sinners [Suit]", Gear("c0101", 120, "top"), Gear("c0101", 120, "dwn")),
                Mk("Nick's Sweater", Gear("c0201", 130, "top")),
                Mk("Male Sweater", Gear("c0101", 131, "top")),
                Mk("Texturas/Upscales/Mani Pedi Mega Pack", Feet("c0201", 200)),
            };
            var disk = new DiskReader();
            foreach (var m in mods) m.Files = disk.ReadMod(root, m.Dir);
            var p = new PenumbraState { ModDirectory = root, Mods = mods, Version = (5, 19) };
            var plan = Organizer.Plan(p, new Configuration(), OrganizeScope.Everything, true);
            string? To(string name) => plan.Moves.FirstOrDefault(x => x.Mod.Name == name)?.To;
            foreach (var mv in plan.Moves)
                Console.WriteLine($"   move {mv.Mod.Path} → {mv.To} ({mv.Reason})");

            Check(To("The Body SE") == null && To("Wet skin TBSE") == null, "TBSE bodies stay in Bodies/TBSE");
            Check(To("Peaky x Sinners [Suit]") == "Gear/Personal - Male/Outfits", $"male outfit goes to the male outfits folder: {To("Peaky x Sinners [Suit]")}");
            Check(To("Nick's Sweater") == "Gear/Gear - Female/Body", $"female top goes to the female folder: {To("Nick's Sweater")}");
            Check(To("Male Sweater") == "Gear/Gear - Male/Body", $"male top does not go to the female folder: {To("Male Sweater")}");
            Check(mods.Last().Files.Items == 10 && FolderScheme.Key(mods.Last().Files) == "GearPack", "many items is a refit pack");
            Check(To("Mani Pedi Mega Pack") == "Gear/Refits & Packs", $"refit pack gets its own folder: {To("Mani Pedi Mega Pack")}");

            // ------------------------------------------------------------ cases from a real list
            string Pap(int i) => $"chara/human/c0101/animation/a0001/bt_common/resident/idle{i}.pap";
            string FaceTex(string race, int i) => $"chara/human/{race}/obj/face/f000{i}/texture/{race}f000{i}_fac_base.tex";
            string FaceMdl(string race, int i) => $"chara/human/{race}/obj/face/f000{i}/model/{race}f000{i}_fac.mdl";
            var real = new List<ModEntry>
            {
                Mk("Animations/NSFW/Packs/P1", Pap(1)), Mk("Animations/NSFW/Packs/P2", Pap(2)), Mk("Animations/NSFW/Packs/P3", Pap(3)),
                Mk("Idles/I1", Pap(4)), Mk("Idles/I2", Pap(5)),
                Mk("Animations/Bypass Emote", Pap(6)), Mk("Misc/Others/ReAnimate", Pap(7)), Mk("Misc/Others/Other thing", "ui/icon/000000/000001.tex"),
                Mk("Face - Hairs/Makeups/Aerin/A", FaceTex("c1401", 1)), Mk("Face - Hairs/Makeups/Aerin/B", FaceTex("c1401", 2)),
                Mk("Face - Hairs/Makeups/Aerin/C", FaceTex("c1401", 3)), Mk("Face - Hairs/Makeups/Other/D", FaceTex("c0801", 1)),
                Mk("Face - Hairs/Makeups/Other/E", FaceTex("c0801", 2)),
                Mk("Face - Hairs/Hair/Viera/H1", "chara/human/c1801/obj/hair/h0101/model/c1801h0101_hir.mdl"),
                Mk("Face - Hairs/Hair/Viera/H2", "chara/human/c1801/obj/hair/h0102/model/c1801h0102_hir.mdl"),
                Mk("Face - Hairs/Sculpts/Viera/Mizuki Reworked", FaceMdl("c1701", 1), FaceTex("c1701", 1)),
                Mk("Face - Hairs/Sculpts/Viera/Other sculpt", FaceMdl("c1701", 2)),
                Mk("Texturas/Upscales/Everyone Bites", FaceTex("c0101", 1), FaceTex("c0201", 1), FaceTex("c1401", 1), FaceTex("c1801", 1)),
                Mk("Gear/Gear - Male/Feet/Vans Authentic", Gear("c0101", 300, "sho"), Gear("c0201", 300, "sho"), Gear("c0201", 300, "sho").Replace("_sho", "_sho_b")),
                Mk("Gear/Gear - Male/Feet/Boots", Gear("c0101", 301, "sho")), Mk("Gear/Gear - Male/Feet/Boots 2", Gear("c0101", 302, "sho")),
                Mk("Texturas/Upscales/Kartoffels Upscaled Equipment Textures",
                   Enumerable.Range(400, 10).Select(e => $"chara/equipment/e{e:0000}/texture/v01_c0201e{e:0000}_top_norm.tex").ToArray()),
                Mk("Misc/Others/Venues/Puls8 Cityscape", "bg/ffxiv/sea_s1/twn/common/texture/s1t0_a0_sky.tex", Gear("c0101", 500, "sho")),
                Mk("Misc/Better Limit Cut Markers", "vfx/lockon/eff/m0361trg_a1t.avfx", "vfx/lockon/eff/m0361trg_a2t.avfx"),
            };
            foreach (var m in real) m.Files = disk.ReadMod(root, m.Dir);
            var p2 = new PenumbraState { ModDirectory = root, Mods = real, Version = (5, 19) };
            var plan2 = Organizer.Plan(p2, new Configuration(), OrganizeScope.Everything, true);
            string? To2(string name) => plan2.Moves.FirstOrDefault(x => x.Mod.Name == name)?.To;
            foreach (var mv in plan2.Moves)
                Console.WriteLine($"   move {mv.Mod.Path} → {mv.To} ({mv.Reason})");
            Check(To2("Bypass Emote") == null, "animation in Animations stays");
            Check(To2("ReAnimate") is { } re && !re.Contains("NSFW"), $"animations never go into the NSFW folder: {To2("ReAnimate")}");
            Check(To2("Mizuki Reworked") == null, $"a face sculpt in Sculpts stays: {To2("Mizuki Reworked")}");
            Check(To2("Everyone Bites") == "Face - Hairs/Face textures", $"face textures of every race get their own folder: {To2("Everyone Bites")}");
            Check(real.First(m => m.Name == "Vans Authentic").Files.Gender == null && To2("Vans Authentic") == null, "shoes with male and female models are unisex and stay");
            var kart = real.First(m => m.Name.StartsWith("Kartoffels")).Files;
            Check(kart.Gender == null && FolderScheme.Key(kart) == "GearPack", "texture upscales of many items: a pack for both genders");
            Check(To2("Puls8 Cityscape") == null, "mods in a Venues folder stay");
            Check(To2("Better Limit Cut Markers") == "UI", $"head markers go to UI: {To2("Better Limit Cut Markers")}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* temp */ }
        }
    }
}
