using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Fixes;
using ModCurator.Ipc;
using Newtonsoft.Json.Linq;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Names, hair maths, duplicates, placement, folder splits and gear pieces, on a fake mod folder.</summary>
public static class OrganizeTests
{
    public static void Run()
    {
        // ---------------------------------------------------------------- names
        foreach (var (name, expect) in new[] {
            ("Comfy seat  - bottom", "Comfy seat - bottom"),
            ("[yllisne] Expressive Buns [revived!] 0.2", "[yllisne] Expressive Buns [revived!]"),
            ("BoneFactor Animation SFX V2.2", "BoneFactor Animation SFX"),
            ("Eorzean-Nightlife-V3", "Eorzean-Nightlife"),
            ("[BoneFactor] BJ Engine 1.1", "[BoneFactor] BJ Engine"),
            ("[Mittens] Seated Pose [Gsit1_2] [Phys] V2", "[Mittens] Seated Pose [Gsit1_2] [Phys]"),
            ("[Noff] Kneel Pose Test 3.8.2", "[Noff] Kneel Pose Test"),
            ("Illusio Vitae Custom Skeletons V2_3", "Illusio Vitae Custom Skeletons"),
            ("V1", null),
            ("Drenched Wet Skin TBSE 7.0", "Drenched Wet Skin TBSE"),
            ("The Body SE-X Dawntrail Muscular Textures V1_0_1", "The Body SE-X Dawntrail Muscular Textures"),
            ("Man Bun m_54.ttmp", "Man Bun m_54"),
            ("[178] Buckler", null),
            ("[HS] [Tre-YAB-rue] No.2 Type B Leggings", null),
        })
        {
            var got = Names.Clean(name);
            Check(got == expect, $"Clean(\"{name}\") = \"{got}\" (expected \"{expect}\")");
        }

        // ---------------------------------------------------------------- hair maths
        var w = 64; var h = 64;
        var mask = new byte[w * h * 4]; var normal = new byte[w * h * 4];
        var rnd = new Random(1);
        for (var i = 0; i < w * h; i++)
        {
            mask[i * 4] = (byte)rnd.Next(100, 200); mask[i * 4 + 1] = (byte)rnd.Next(50, 150); mask[i * 4 + 2] = 10;
            mask[i * 4 + 3] = (byte)(i % 10 == 0 ? 255 : 0); // highlights on 10 %
            normal[i * 4] = 128; normal[i * 4 + 1] = 128; normal[i * 4 + 2] = 0; normal[i * 4 + 3] = 255;
        }
        var mImg = new RgbaImage { Width = w, Height = h, Pixels = mask };
        var nImg = new RgbaImage { Width = w, Height = h, Pixels = normal };
        var before = HairMath.LitShare(mImg);
        Check(before < HairMath.DawntrailShare, $"Endwalker mask lit share {before:P0} < 60 %");
        var r0 = mask[0]; var g0 = mask[1];
        HairMath.Convert(mImg, nImg, 0);
        Check(HairMath.LitShare(mImg) == 1, "converted mask: every pixel takes the hair colour");
        var a = r0 + (255 - r0) * 0.35f;
        Check(Math.Abs(mask[3] - a) <= 1 && Math.Abs(mask[0] - r0 * 0.28f) <= 1 && Math.Abs(mask[2] - a * 0.7f) <= 1
              && Math.Abs(mask[1] - ((255 - g0) + (255 - (255 - g0)) * 0.55f)) <= 1, "mask channels follow guide A3/A4 (Soft)");
        Check(normal[2] == 255 && normal[6] == 0 && normal[0] == 128 && normal[3] == 255, "normal B = old highlights, R/A untouched");
        // normal of another size is sampled
        var small = new RgbaImage { Width = 32, Height = 32, Pixels = new byte[32 * 32 * 4] };
        var m2 = new RgbaImage { Width = 64, Height = 64, Pixels = (byte[])mask.Clone() };
        HairMath.Convert(m2, small, 1);
        Check(true, "normal of another size does not crash");

        // DDS reading: legacy BGRA header and DX10 RGBA
        byte[] Dds(bool dx10, bool bgra)
        {
            var hdr = new byte[dx10 ? 148 : 128];
            BitConverter.GetBytes(0x20534444u).CopyTo(hdr, 0); BitConverter.GetBytes(2u).CopyTo(hdr, 12); BitConverter.GetBytes(1u).CopyTo(hdr, 16);
            if (dx10) { BitConverter.GetBytes(0x30315844u).CopyTo(hdr, 84); BitConverter.GetBytes(bgra ? 87u : 28u).CopyTo(hdr, 128); }
            else { BitConverter.GetBytes(32u).CopyTo(hdr, 88); BitConverter.GetBytes(bgra ? 0x00FF0000u : 0x000000FFu).CopyTo(hdr, 92); }
            var px = bgra ? new byte[] { 3, 2, 1, 4, 30, 20, 10, 40 } : new byte[] { 1, 2, 3, 4, 10, 20, 30, 40 };
            return hdr.Concat(px).ToArray();
        }
        foreach (var (dx, bg) in new[] { (false, true), (false, false), (true, true), (true, false) })
        {
            var img = HairMath.ReadDds(Dds(dx, bg));
            Check(img.Width == 1 && img.Height == 2 && img.Pixels.SequenceEqual(new byte[] { 1, 2, 3, 4, 10, 20, 30, 40 }), $"ReadDds dx10={dx} bgra={bg}");
        }

        // ---------------------------------------------------------------- mods on disk
        var root = Path.Combine(Path.GetTempPath(), "mc3_" + Guid.NewGuid().ToString("N"));
        void W(string path, object o) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JToken.FromObject(o).ToString()); }
        int n = 0;
        ModEntry Mk(string path, Dictionary<string, string> contents)
        {
            var dir = "m" + (++n);
            var files = new Dictionary<string, string>();
            var k = 0;
            foreach (var (g, c) in contents)
            {
                var local = $"files/f{++k}_{Path.GetFileName(g)}";
                files[g] = local;
                Directory.CreateDirectory(Path.Combine(root, dir, "files"));
                File.WriteAllText(Path.Combine(root, dir, local), c);
            }
            W(Path.Combine(root, dir, "meta.json"), new { Name = path.Split('/').Last() });
            W(Path.Combine(root, dir, "default_mod.json"), new { Files = files });
            return new ModEntry { Dir = dir, Name = path.Split('/').Last(), Path = path };
        }
        Dictionary<string, string> D(params (string, string)[] x) => x.ToDictionary(t => t.Item1, t => t.Item2);
        string Top(int e) => $"chara/equipment/e{e:0000}/model/c0101e{e:0000}_top.mdl";
        string Slot(int e, string s) => $"chara/equipment/e{e:0000}/model/c0201e{e:0000}_{s}.mdl";
        const string Pap = "chara/human/c0101/animation/a0001/bt_common/emote/dance.pap";
        const string Pap2 = "chara/human/c0101/animation/a0001/bt_common/resident/idle.pap";
        const string EmoteVfx = "vfx/emote/eff/emt_dote_circle.avfx";
        const string SkillVfx = "vfx/ability/eff/abl_fire.avfx";
        const string Scd = "sound/vfx/emote/se_dance.scd";
        const string Hn = "chara/human/c0801/obj/hair/h0102/texture/--c0801h0102_hir_n.tex";
        const string Hs = "chara/human/c0801/obj/hair/h0102/texture/--c0801h0102_hir_s.tex";

        var mods = new List<ModEntry>
        {
            // emotes folder (learnt as Emote)
            Mk("Animations/Emotes/Dance A", D((Pap, "a"))), Mk("Animations/Emotes/Dance B", D((Pap, "b"))), Mk("Animations/Emotes/Dance C", D((Pap, "c"))),
            Mk("Animations/Emotes/Dote circle", D((EmoteVfx, "dote"))),                  // emote VFX → stays
            Mk("Animations/Emotes/Skill VFX here", D((SkillVfx, "fire"))),               // VFX, not emote → same family, stays
            Mk("Animations/Meme/Heart Pose", D((Pap, "h"), (EmoteVfx, "v"), (Scd, "s"))), // anim + vfx + sound: not a pack, stays
            Mk("Animations/Meme/Stayin alive", D((Pap2, "h"), (SkillVfx, "v"), (Scd, "s"))),
            Mk("VFX/Skills/Fire", D((SkillVfx, "1"))), Mk("VFX/Skills/Ice", D((SkillVfx, "2"))),
            Mk("Animations/Emotes/Lost Coat", D((Top(9), "coat"))),                      // gear in animations → moves
            Mk("Root Emote VFX", D((EmoteVfx, "root"))),                                 // root → Animations/Emotes
            // duplicates: same sizes, different bytes (recolours) vs. a real copy
            Mk("Bodies/Tattoos/V1", D(("chara/common/texture/skin_m.tex", "AAAA"))),
            Mk("Bodies/Tattoos/V2", D(("chara/common/texture/skin_m.tex", "BBBB"))),
            Mk("Bodies/Tattoos/Copy", D(("chara/common/texture/skin_m.tex", "AAAA"))),
            // hair
            Mk("Hair/Old Hair", D((Hn, "n"), (Hs, "s"))),
            Mk("Hair/Converted Hair", D((Hn, "n2"), (Hs, "s2"))),
        };
        // big gear folder
        var slots = new[] { "met", "top", "glv", "dwn", "sho" };
        for (var i = 0; i < 70; i++)
            mods.Add(Mk($"Gear/Gear - Female/Item {i}", D((Slot(100 + i, slots[i % 5]), $"g{i}"))));
        mods.Add(Mk("Gear/Gear - Female/Odd one", D(("chara/accessory/a0001/model/c0201a0001_ear.mdl", "e"))));
        mods.Add(Mk("Gear/Gear - Female/Outfit", D((Slot(300, "top"), "o1"), (Slot(300, "dwn"), "o2"), (Slot(300, "sho"), "o3"))));
        mods.Add(Mk("Gear/Gear - Female/Outfit 2", D((Slot(301, "top"), "o1"), (Slot(301, "dwn"), "o2"), (Slot(301, "glv"), "o3"))));

        var disk = new DiskReader();
        foreach (var m in mods) m.Files = disk.ReadMod(root, m.Dir);
        foreach (var m in mods.Where(m => m.Files.Fingerprint.Length > 0).GroupBy(m => m.Files.Fingerprint).Where(g => g.Count() > 1).SelectMany(g => g))
            DiskReader.ComputeContentHash(root, m.Dir, m.Files);
        var p = new PenumbraState { ModDirectory = root, Mods = mods, Version = (5, 19) };
        var c = new CollectionEntry { Id = Guid.NewGuid(), Name = "Main" };
        foreach (var m in mods) c.Settings[m.Dir] = new ModSetting(true, 0, new(), false);
        p.Collections.Add(c);

        HairChecks.Load(Path.Combine(root, "hc.json"));
        var oldMask = Path.Combine(root, mods.First(m => m.Path == "Hair/Old Hair").Dir, "files/f2_--c0801h0102_hir_s.tex");
        var newMask = Path.Combine(root, mods.First(m => m.Path == "Hair/Converted Hair").Dir, "files/f2_--c0801h0102_hir_s.tex");
        Check(File.Exists(oldMask) && File.Exists(newMask), "hair files exist");

        var snap = new Snapshot { Penumbra = p };
        var cfg = new Configuration();
        var r = Analyzer.Run(snap, cfg);
        var hairF = r.Findings.Where(f => f.Rule == "mod.legacyhair").ToList();
        Check(hairF.Count == 2 && hairF.All(f => f.Severity == Severity.Info && f.Hair == null), "unchecked hair: info 'checking…', no fix yet");
        HairChecks.Set(oldMask, 0.08);
        HairChecks.Set(newMask, 0.97);
        r = Analyzer.Run(snap, cfg);
        hairF = r.Findings.Where(f => f.Rule == "mod.legacyhair").ToList();
        Check(hairF.Count == 1 && hairF[0].Mod!.Path == "Hair/Old Hair" && hairF[0].Severity == Severity.Warning && hairF[0].Hair is { Count: 1 } hp && hp[0].NormalLocal != null,
              "checked: only the Endwalker hair is reported, with its mask+normal pair");
        Console.WriteLine("   " + hairF.FirstOrDefault()?.Detail);

        var dup = r.Findings.Where(f => f.Rule == "mod.duplicate").Select(f => f.Mod!.Path).OrderBy(x => x).ToList();
        Check(dup.SequenceEqual(new[] { "Bodies/Tattoos/Copy", "Bodies/Tattoos/V1" }), "duplicates: only the byte-identical copy, not same-size recolours: " + string.Join(", ", dup));

        // The mod cache saved to disk gives the same mods (and the same analysis) in the next session, without
        // reading the mods or hashing their files again; a mod changed meanwhile is read again.
        var cachePath = Path.Combine(root, "mod-cache.json.gz");
        disk.LoadCache(cachePath, root);
        disk.MarkDirty();
        disk.SaveCache(root);
        Check(File.Exists(cachePath), "mod cache saved");
        var next = new DiskReader();
        next.LoadCache(cachePath, root);
        Check(next.LoadedFromCache == mods.Count, $"mod cache loaded: {next.LoadedFromCache}/{mods.Count}");
        var again = mods.Select(m => new ModEntry { Dir = m.Dir, Name = m.Name, Path = m.Path, Files = next.ReadMod(root, m.Dir) }).ToList();
        Check(mods.Zip(again).All(x => x.First.Files.Kind == x.Second.Files.Kind && x.First.Files.Fingerprint == x.Second.Files.Fingerprint
                                       && x.First.Files.ContentHash == x.Second.Files.ContentHash && x.First.Files.Bytes == x.Second.Files.Bytes
                                       && x.First.Files.AllPaths.SetEquals(x.Second.Files.AllPaths) && x.First.Files.FileMap.SequenceEqual(x.Second.Files.FileMap)
                                       && x.First.Files.Kinds.SequenceEqual(x.Second.Files.Kinds) && x.First.Files.LegacyHair == x.Second.Files.LegacyHair),
              "cached mods match the mods read from disk");
        foreach (var m in again.Where(m => m.Files.Fingerprint.Length > 0).GroupBy(m => m.Files.Fingerprint).Where(g => g.Count() > 1).SelectMany(g => g))
            Check(!DiskReader.ComputeContentHash(root, m.Dir, m.Files), $"cached content hash reused: {m.Path}");
        var pCached = new PenumbraState { ModDirectory = root, Mods = again, Version = (5, 19) };
        pCached.Collections.Add(c);
        var rCached = Analyzer.Run(new Snapshot { Penumbra = pCached }, cfg);
        static string Keys(Report rep) => string.Join("\n", rep.Findings.Select(f => $"{f.Rule}|{f.Mod?.Path}").OrderBy(x => x, StringComparer.Ordinal));
        Check(Keys(r) == Keys(rCached), "same findings from the cached mods");
        var otherRoot = new DiskReader();
        otherRoot.LoadCache(cachePath, root + "-elsewhere");
        Check(otherRoot.LoadedFromCache == 0, "cache of another mod folder is ignored");
        var changed = mods.First(m => m.Path == "Bodies/Tattoos/V2");
        File.SetLastWriteTimeUtc(Path.Combine(root, changed.Dir, "default_mod.json"), DateTime.UtcNow.AddMinutes(1));
        Check(!ReferenceEquals(next.ReadMod(root, changed.Dir), again.First(m => m.Dir == changed.Dir).Files), "a mod changed since the cache was saved is read again");

        var moves = r.Plan!.Moves.ToDictionary(x => x.Mod.Path, x => x.To);
        foreach (var (k, v) in moves) Console.WriteLine($"   move {k} → {v}");
        Check(!moves.ContainsKey("Animations/Emotes/Dote circle"), "emote VFX stays in Animations/Emotes");
        Check(!moves.ContainsKey("Animations/Emotes/Skill VFX here"), "VFX in an animations folder stays (same family)");
        Check(!moves.ContainsKey("Animations/Meme/Heart Pose") && !moves.ContainsKey("Animations/Meme/Stayin alive"), "anim+vfx+sound memes stay (not packs)");
        Check(moves.TryGetValue("Animations/Emotes/Lost Coat", out var lc) && lc.StartsWith("Gear"), "gear in animations folder moves to gear: " + lc);
        Check(moves.TryGetValue("Root Emote VFX", out var re) && re == "Animations/Emotes", "root emote VFX → Animations/Emotes: " + re);
        Check(mods.First(m => m.Path == "Animations/Meme/Heart Pose").Files is var hpF && FolderScheme.Key(hpF) == "Emote", "Heart Pose key = Emote");

        var big = r.Findings.FirstOrDefault(f => f.Rule == "folder.big");
        Check(big?.Split != null, "big folder has a split plan");
        foreach (var g in big!.Split!.GroupBy(x => x.To)) Console.WriteLine($"   {g.Key}: {g.Count()}");
        Check(big.Split.Select(x => x.To).Distinct().OrderBy(x => x).SequenceEqual(new[] { "Gear/Gear - Female/Body", "Gear/Gear - Female/Feet", "Gear/Gear - Female/Hands", "Gear/Gear - Female/Head", "Gear/Gear - Female/Legs", "Gear/Gear - Female/Outfits" }),
              "split by slot + outfits; the lone accessory stays");

        var names = r.Findings.Where(f => f.Rule == "mod.name").ToList();
        Check(names.All(f => f.RenameTo == null || f.RenameTo.StartsWith(f.Mod!.Folder)), "rename keeps the folder");

        // ---------------------------------------------------------------- gear pieces
        string Eq(int e, string race, string slot, string kind) => kind switch
        {
            "mdl" => $"chara/equipment/e{e:0000}/model/{race}e{e:0000}_{slot}.mdl",
            "mtrl" => $"chara/equipment/e{e:0000}/material/v0001/mt_{race}e{e:0000}_{slot}_a.mtrl",
            _ => $"chara/equipment/e{e:0000}/texture/v01_{race}e{e:0000}_{slot}_norm.tex",
        };
        var races = new[] { "c0101", "c0201", "c0401", "c0601", "c0801", "c1001", "c1201", "c1401", "c1601", "c1801" };
        // Gunslinger: coat + bottoms (one model each) + boots with a model per race and lots of textures
        var gun = new Dictionary<string, string> { [Eq(538, "c0201", "top", "mdl")] = "t", [Eq(538, "c0201", "dwn", "mdl")] = "d" };
        foreach (var rc in races) gun[Eq(538, rc, "sho", "mdl")] = "s" + rc;
        foreach (var t in new[] { "a", "b", "c" }) gun[$"chara/equipment/e0538/texture/v01_c0201e0538_sho_{t}.tex"] = t;
        gun["chara/equipment/e0538/texture/shared_set.tex"] = "shared";
        var nocturne = D((Eq(49, "c0201", "top", "mdl"), "h"), (Eq(49, "c0201", "top", "mtrl"), "hm"), (Eq(49, "c0201", "dwn", "mdl"), "t"),
                         (Eq(49, "c0201", "dwn", "tex"), "tt"), (Eq(49, "c0201", "dwn", "mtrl"), "tm"), (Eq(49, "c0201", "dwn", "tex").Replace("norm", "mask"), "tk"));
        var shoes = new Dictionary<string, string>();
        foreach (var rc in races) shoes[Eq(600, rc, "sho", "mdl")] = "x" + rc;
        shoes["chara/equipment/e0600/texture/shared.tex"] = "sh"; shoes["chara/equipment/e0600/texture/shared2.tex"] = "sh2";
        var mods2 = new List<ModEntry>
        {
            Mk("Gear/Gear - Female/Feet/[FP] Gunslinger's Attire - Bibo+", gun),          // wrongly in Feet
            Mk("Gear/Gear - Female/Body/Nocturne - Val RUE", nocturne),                   // wrongly in Body
            Mk("Gear/Gear - Female/Feet/Just Shoes", shoes),                              // right
            Mk("Gear/Gear - Female/Body/Just Top", D((Eq(700, "c0201", "top", "mdl"), "jt"))),
            Mk("Gear/Gear - Female/Legs/Just Legs", D((Eq(701, "c0201", "dwn", "mdl"), "jl"))),
            Mk("Gear/Gear - Female/Outfits/Full Set", D((Eq(702, "c0201", "top", "mdl"), "1"), (Eq(702, "c0201", "dwn", "mdl"), "2"), (Eq(702, "c0201", "glv", "mdl"), "3"))),
            Mk("Gear/Gear - Female/Body/Top + Necklace", D((Eq(703, "c0201", "top", "mdl"), "1"), ("chara/accessory/a0703/model/c0201a0703_nek.mdl", "2"))),
            Mk("Gear/Gear - Female/Loose Shoes", D((Eq(704, "c0201", "sho", "mdl"), "ls"))),           // loose next to Feet/
            Mk("Gear/Gear - Female/Loose Coat", D((Eq(705, "c0201", "top", "mdl"), "lc"))),            // loose next to Body/
        };
        var mixedMods = new List<ModEntry>();
        for (var i = 0; i < 9; i++)
            mixedMods.Add(Mk($"Gear/Small/Piece {i}", D((Eq(720 + i, "c0201", i < 4 ? "top" : i < 8 ? "sho" : "dwn", "mdl"), "sm" + i))));
        var tidy = new List<ModEntry>();
        for (var i = 0; i < 9; i++)
            tidy.Add(Mk($"Gear/Tidy/Shoe {i}", D((Eq(740 + i, "c0201", "sho", "mdl"), "td" + i))));
        var acc = new List<ModEntry>();
        for (var i = 0; i < 64; i++)
        {
            var slot = new[] { "ear", "nek", "wrs", "rir" }[i % 4];
            acc.Add(Mk($"Gear/Accessories/Acc {i}", D(($"chara/accessory/a{800 + i:0000}/model/c0201a{800 + i:0000}_{slot}.mdl", "a" + i), ($"chara/accessory/a{800 + i:0000}/texture/v01_c0201a{800 + i:0000}_{slot}_norm.tex", "t" + i))));
        }
        acc.Add(Mk("Gear/Accessories/Ear + Neck", D(("chara/accessory/a0900/model/c0201a0900_ear.mdl", "e"), ("chara/accessory/a0900/model/c0201a0900_nek.mdl", "n"))));
        acc.Add(Mk("Gear/Accessories/Ear + Neck 2", D(("chara/accessory/a0901/model/c0201a0901_ear.mdl", "e"), ("chara/accessory/a0901/model/c0201a0901_nek.mdl", "n"))));
        foreach (var m in mods2.Concat(acc).Concat(mixedMods).Concat(tidy)) m.Files = disk.ReadMod(root, m.Dir);
        ModFiles F(string name) => mods2.First(m => m.Path.EndsWith(name)).Files;
        Console.WriteLine("   Gunslinger: " + GamePaths.Describe(F("Bibo+")) + " → key " + FolderScheme.Key(F("Bibo+")));
        Console.WriteLine("   Nocturne: " + GamePaths.Describe(F("Val RUE")) + " → key " + FolderScheme.Key(F("Val RUE")));
        Check(FolderScheme.Key(F("Bibo+")) == "Outfit", "Gunslinger (coat + bottoms + boots with a model per race) is an outfit");
        Check(FolderScheme.Key(F("Val RUE")) == "Outfit", "Nocturne (halter + tanga) is an outfit");
        Check(FolderScheme.Key(F("Just Shoes")) == "GearFeet" && F("Just Shoes").Kind == ContentKind.GearFeet, "shoes with shared textures stay Feet");
        Check(FolderScheme.Key(F("Top + Necklace")) == "Outfit", "top + necklace is a set");
        var p2 = new PenumbraState { ModDirectory = root, Mods = mods2.Concat(acc).Concat(mixedMods).Concat(tidy).ToList(), Version = (5, 19) };
        var plan2 = Organizer.Plan(p2, cfg, OrganizeScope.Misplaced, true);
        foreach (var mv in plan2.Moves) Console.WriteLine($"   move {mv.Mod.Path} → {mv.To} ({mv.Reason})");
        var mv2 = plan2.Moves.ToDictionary(x => x.Mod.Leaf, x => x.To);
        Check(mv2.GetValueOrDefault("[FP] Gunslinger's Attire - Bibo+") == "Gear/Gear - Female/Outfits", "Gunslinger: Feet → Outfits");
        Check(mv2.GetValueOrDefault("Nocturne - Val RUE") == "Gear/Gear - Female/Outfits", "Nocturne: Body → Outfits");
        Check(mv2.GetValueOrDefault("Top + Necklace") == "Gear/Gear - Female/Outfits", "Top + Necklace: Body → Outfits");
        Check(!mv2.ContainsKey("Just Shoes") && !mv2.ContainsKey("Just Top") && !mv2.ContainsKey("Just Legs") && !mv2.ContainsKey("Full Set"), "single pieces and real outfits stay");
        Check(mv2.GetValueOrDefault("Loose Shoes") == "Gear/Gear - Female/Feet", "loose shoes go into the Feet subfolder next to them");
        Check(mv2.GetValueOrDefault("Loose Coat") == "Gear/Gear - Female/Body", "loose coat goes into the Body subfolder next to them");
        var r2 = Analyzer.Run(new Snapshot { Penumbra = p2 }, cfg);
        var mixed = r2.Findings.Where(f => f.Rule == "folder.mixed").ToList();
        foreach (var f in mixed) Console.WriteLine($"   mixed: {f.Item} — {f.Detail}");
        Check(mixed.Any(f => f.Item == "Gear/Small" && f.Split is { Count: > 0 } sp && sp.Select(x => x.To).Distinct().Count() >= 2), "mixedMods mixed folder (9 mods) gets a split suggestion");
        Check(!mixed.Any(f => f.Item == "Gear/Tidy"), "mixedMods tidy folder (all shoes) is left alone");
        Check(!mixed.Any(f => f.Item.StartsWith("Gear/Gear - Female/")), "piece subfolders are not flagged as mixed");
        var accSplit = Splitter.Plan(p2, "Gear/Accessories", cfg);
        foreach (var g in accSplit.GroupBy(x => x.To)) Console.WriteLine($"   {g.Key}: {g.Count()}");
        Check(accSplit.Select(x => x.To).Distinct().OrderBy(x => x).SequenceEqual(new[] { "Gear/Accessories/Accessory sets", "Gear/Accessories/Bracelets", "Gear/Accessories/Earrings", "Gear/Accessories/Necklaces", "Gear/Accessories/Rings" }),
              "accessories folder splits by piece");

        // ---------------------------------------------------------------- sizes, folder stats, thresholds
        Check(F("Just Shoes").Bytes == 10 * 6 + 2 + 3, "mod size = its files, each once: " + F("Just Shoes").Bytes);
        var stats = FolderStats.Build(p2, r2, new HashSet<string>()).ToDictionary(s => s.Path);
        var female = stats["Gear/Gear - Female"];
        Check(female.Direct == 2 && female.Total == 9 && female.Subfolders == 4, $"stats of Gear - Female: {female.Direct} here, {female.Total} total, {female.Subfolders} subfolders");
        Check(stats["Gear/Small"].Types.Count == 3 && stats["Gear/Small"].Types[0].Count == 4, "stats list the types of a folder, most common first");
        Check(stats["Gear/Small"].Issues >= 1, "stats count the open findings of a folder");
        Check(stats[""].Total == p2.Mods.Count && stats[""].Bytes == p2.Mods.Sum(m => m.Files.Bytes), "root totals every mod and byte");
        Check(stats.Keys.ToList().IndexOf("Gear/Gear - Female/Body") == stats.Keys.ToList().IndexOf("Gear/Gear - Female") + 1, "folders come in tree order");
        var strict = new Configuration { MixedFolderSize = 12 };
        Check(!Analyzer.Run(new Snapshot { Penumbra = p2 }, strict).Findings.Any(f => f.Rule == "folder.mixed" && f.Item == "Gear/Small"),
              "a higher “mixed folder” size leaves the 9-mod folder alone");
        var shoesOnly = new Configuration { SameTypeShare = 40 };
        Check(Splitter.Plan(p2, "Gear/Small", shoesOnly).Select(x => x.To).Distinct().OrderBy(x => x)
                  .SequenceEqual(Splitter.Plan(p2, "Gear/Small", cfg).Select(x => x.To).Distinct().OrderBy(x => x)),
              "a low “same type” share tries race first, and falls back to type when race tells nothing apart");
        Check(FolderStats.Size(1536) == "2 KB" && FolderStats.Size(3L << 30) == "3.0 GB", "sizes are readable");

        Directory.Delete(root, true);
    }
}
