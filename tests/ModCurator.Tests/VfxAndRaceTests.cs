using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Analysis;
using ModCurator.Data;
using Newtonsoft.Json.Linq;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Effects split into job skills / teleports / class swaps / general, and character mods sorted by race folder.</summary>
public static class VfxAndRaceTests
{
    public static void Run()
    {
        // ---------------------------------------------------------------- job names
        foreach (var (name, jobs) in new[]
        {
            ("Classic AST skill remake[SHB+EW]=占星职业包", "AST"),
            ("[DT]Classic Paladin skill remake=经典骑士职业包", "PLD"),
            ("[SAM]-深红囚影-Crimson Weave", "SAM"),
            ("[WAR7.3]The Watcher of the End Times1.04", "WAR"),
            ("[7.1Temp]Classic Viper skill enhancement=蝰蛇职业包", "VPR"),
            ("暗黑骑士 pack", "DRK"),
            ("[The Twelve - Halone] Summon Pack", "SMN"),
            ("Last Stand of the Sages", ""),
            ("Peace Out - Teleport v1.1", ""),
            ("Mastery: BLM + RDM", "BLM,RDM"),
        })
            Check(string.Join(",", Jobs.Find(name)) == jobs, $"jobs of “{name}” = {string.Join(",", Jobs.Find(name))} (expected {jobs})");

        // ---------------------------------------------------------------- mods on disk
        var root = Path.Combine(Path.GetTempPath(), "mc_vfx_" + Guid.NewGuid().ToString("N"));
        void W(string path, object o) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JToken.FromObject(o).ToString()); }
        var n = 0;
        var disk = new DiskReader();
        ModEntry Mk(string path, params string[] gamePaths)
        {
            var dir = "v" + (++n);
            var files = new Dictionary<string, string>();
            foreach (var g in gamePaths)
            {
                var local = $"files/{files.Count}_{Path.GetFileName(g)}";
                files[g] = local;
                Directory.CreateDirectory(Path.Combine(root, dir, "files"));
                File.WriteAllText(Path.Combine(root, dir, local), dir + g);
            }
            var name = path.Split('/').Last();
            W(Path.Combine(root, dir, "meta.json"), new { Name = name });
            W(Path.Combine(root, dir, "default_mod.json"), new { Files = files });
            var m = new ModEntry { Dir = dir, Name = name, Path = path };
            m.Files = disk.ReadMod(root, dir);
            return m;
        }
        string Vfx(int i) => $"vfx/common/eff/fx_{n}_{i}.avfx";
        ModEntry V(string path) => Mk(path, Vfx(0), Vfx(1));
        string Hair(string race, int style) => $"chara/human/{race}/obj/hair/h{style:0000}/model/{race}h{style:0000}_hir.mdl";

        var mods = new List<ModEntry>
        {
            V("VFX/Skills/Classic AST skill remake[SHB+EW]=占星职业包"),
            V("VFX/Skills/Classic BLM skill remake[SHB+EW]=黑魔职业包"),
            V("VFX/Skills/Classic DRG skill remake[DT]=龙骑职业包"),
            V("VFX/Skills/Eren  class swap"),
            V("VFX/Skills/Hythlo Teleport [Kai]"),
            V("VFX/Skills/Peace Out - Teleport v1.1"),
            V("VFX/Skills/SofterElpisTeleport"),
            V("VFX/Skills/WoL_Teleport_Return"),
            V("VFX/Skills/[DT]Classic Paladin skill remake=经典骑士职业包"),
            V("VFX/Skills/[Myth] Crystal Wings"),
            V("VFX/Skills/[Osha] Snow"),
            V("VFX/Skills/[SAM]-深红囚影-Crimson Weave"),
            V("VFX/Skills/[The Twelve - Halone] Summon Pack"),
            V("VFX/Skills/[WAR7.3]The Watcher of the End Times1.04"),
            V("VFX/[BM] Spectral Steps Plus+"),
            V("Root Ninja skill pack"),

            Mk("Hair/Aura/Horns Bob", Hair("c1401", 201)), Mk("Hair/Aura/Scale Braid", Hair("c1401", 202)),
            Mk("Hair/Lalafell/Puffs", Hair("c1201", 101)), Mk("Hair/Lalafell/Buns", Hair("c1101", 102)),
            Mk("Hair/Miqote/Cat Bob", Hair("c0801", 101)), Mk("Hair/Miqote/Tom Cut", Hair("c0701", 103)),
            Mk("Hair/OmniRace/Long Waves", Hair("c0201", 120), Hair("c0801", 120), Hair("c1801", 120)),
            Mk("Hair/OmniRace/Short Fluff", Hair("c0101", 121), Hair("c1301", 121)),
            Mk("Hair/Viera/Bunny Braid", Hair("c1801", 101)), Mk("Hair/Viera/Rabbit Tail", Hair("c1801", 102)),
            Mk("Hair/Loose Miqo Hair", Hair("c0801", 110)),                      // loose next to the race folders
            Mk("Hair/Viera/Actually Miqo", Hair("c0801", 111)),                   // in another race's folder
            Mk("Hair/Viera/Multi Race Pony", Hair("c0801", 112), Hair("c1801", 112)),
            Mk("Root Au Ra Hair", Hair("c1301", 130)),                             // root: straight to its race folder
            Mk("Hair/Viera/Viera M Hair", Hair("c1701", 131)),                     // Viera ♂ is still Viera
        };

        Check(FolderScheme.Key(mods[0].Files) == "VfxSkill" && FolderScheme.Key(mods[3].Files) == "VfxSwap"
              && FolderScheme.Key(mods[4].Files) == "VfxTeleport" && FolderScheme.Key(mods[9].Files) == "Vfx",
              "keys: skills, class swap, teleport and general effects");
        Check(GamePaths.Describe(mods[0].Files).Contains("AST"), "description names the job: " + GamePaths.Describe(mods[0].Files));
        Check(GamePaths.Describe(mods[22].Files).Contains("h0120") && GamePaths.Describe(mods[22].Files).Contains("Viera"),
              "description of hair names races and hairstyles: " + GamePaths.Describe(mods[22].Files));

        var p = new PenumbraState { ModDirectory = root, Mods = mods, Version = (5, 19) };
        var cfg = new Configuration();
        var plan = Organizer.Plan(p, cfg, OrganizeScope.Misplaced, true);
        foreach (var mv in plan.Moves)
            Console.WriteLine($"   move {mv.Mod.Path} → {mv.To} ({mv.Reason})");
        var to = plan.Moves.ToDictionary(x => x.Mod.Leaf, x => x.To);

        foreach (var tp in new[] { "Hythlo Teleport [Kai]", "Peace Out - Teleport v1.1", "SofterElpisTeleport", "WoL_Teleport_Return" })
            Check(to.GetValueOrDefault(tp) == "VFX/Teleport", $"{tp} → VFX/Teleport (got {to.GetValueOrDefault(tp)})");
        Check(to.GetValueOrDefault("Eren  class swap") == "VFX/Class swaps", "class swap → VFX/Class swaps");
        Check(to.GetValueOrDefault("[Myth] Crystal Wings") == "VFX" && to.GetValueOrDefault("[Osha] Snow") == "VFX", "general effects leave Skills for VFX");
        Check(new[] { "Classic AST skill remake[SHB+EW]=占星职业包", "[SAM]-深红囚影-Crimson Weave", "[WAR7.3]The Watcher of the End Times1.04",
                      "[The Twelve - Halone] Summon Pack", "[DT]Classic Paladin skill remake=经典骑士职业包" }.All(x => !to.ContainsKey(x)),
              "job skill packs stay in Skills");
        Check(!to.ContainsKey("[BM] Spectral Steps Plus+"), "a general effect in VFX stays");
        Check(to.GetValueOrDefault("Root Ninja skill pack") == "VFX/Skills", "a skill pack in the root goes to Skills: " + to.GetValueOrDefault("Root Ninja skill pack"));

        Check(to.GetValueOrDefault("Loose Miqo Hair") == "Hair/Miqote", "loose Miqo'te hair → Hair/Miqote");
        Check(to.GetValueOrDefault("Actually Miqo") == "Hair/Miqote", "Miqo'te hair in the Viera folder → Hair/Miqote");
        Check(to.GetValueOrDefault("Multi Race Pony") == "Hair/OmniRace", "hair for several races → Hair/OmniRace");
        Check(to.GetValueOrDefault("Root Au Ra Hair") == "Hair/Aura", "root Au Ra hair → Hair/Aura (read as Au Ra): " + to.GetValueOrDefault("Root Au Ra Hair"));
        Check(!to.ContainsKey("Viera M Hair") && !to.ContainsKey("Bunny Braid") && !to.ContainsKey("Long Waves") && !to.ContainsKey("Puffs"),
              "hair already in its race folder stays (both genders)");

        // ---------------------------------------------------------------- race folder names
        Check(RaceFamilies.Parse("Aura") == ("Au Ra", null) && RaceFamilies.Parse("Miqo'te ♀") == ("Miqo'te", 'F')
              && RaceFamilies.Parse("Viera M") == ("Viera", 'M') && RaceFamilies.Parse("OmniRace") == (RaceFamilies.Multi, null)
              && RaceFamilies.Parse("Short") == null && RaceFamilies.Parse("Hairs") == null,
              "race folder names are read however they are written");
        var split = Splitter.Plan(p, "Hair/Viera", cfg);
        Check(split.Any(x => x.To == "Hair/Viera/Viera") || split.Count == 0 || split.All(x => !x.To.EndsWith("Viera F")),
              "splitting by race uses race families, not “Viera F”");

        Directory.Delete(root, true);
    }
}
