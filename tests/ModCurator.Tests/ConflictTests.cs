using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Ipc;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Conflicts: "mods that do nothing" must not include mods that still change metadata.</summary>
public static class ConflictTests
{
    public static void Run()
    {
        const string tex = "chara/equipment/e0001/texture/v01_c0201e0001_top_n.tex";
        ModEntry Mod(string dir, bool meta)
        {
            var m = new ModEntry { Dir = dir, Name = dir, Path = $"Gear/{dir}" };
            m.Files = new ModFiles { MetaFound = true };
            m.Files.Default.Paths.Add(tex);
            m.Files.AllPaths.Add(tex);
            if (meta)
            {
                m.Files.Default.Manipulations.Add("Eqp");
                m.Files.AllManipulations.Add("Eqp");
            }
            return m;
        }
        var winner = Mod("winner", false);
        var plain = Mod("plain", false);
        var withMeta = Mod("withmeta", true);
        var none = new Dictionary<string, List<string>>();
        var coll = new CollectionEntry
        {
            Id = Guid.NewGuid(),
            Name = "Mine",
            Settings = new Dictionary<string, ModSetting>(StringComparer.OrdinalIgnoreCase)
            {
                ["winner"] = new(true, 10, none, false),
                ["plain"] = new(true, 0, none, false),
                ["withmeta"] = new(true, 0, none, false),
            },
        };
        var snap = new Snapshot { Penumbra = new PenumbraState { Mods = { winner, plain, withMeta }, Collections = { coll } } };
        var report = Analyzer.Run(snap, new Configuration());
        var overridden = report.Findings.Where(f => f.Rule == "mod.overridden").Select(f => f.Mod!.Dir).ToList();
        Check(overridden.Contains("plain"), "a mod whose only file loses is reported as doing nothing");
        Check(!overridden.Contains("withmeta"), "a mod that also changes metadata (EQP) is not reported as doing nothing");
    }
}
