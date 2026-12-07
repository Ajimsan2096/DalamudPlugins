using System;
using System.Collections.Generic;
using ModCurator.Data;
using ModCurator.Ipc;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Design folders linked to a collection: the link of a folder, the settings to show another collection, and sorting designs.</summary>
public static class CollectionTests
{
    public static void Run()
    {
        var cat = Guid.NewGuid();
        var rp = Guid.NewGuid();
        var links = new Dictionary<string, Guid> { ["Collections/Cat"] = cat, ["Collections"] = rp };
        Check(CollectionLinks.For("Collections/Cat/Summer", links) is { } a && a.Collection == cat, "a subfolder uses its closest linked parent");
        Check(CollectionLinks.For("collections/other", links) is { } b && b.Collection == rp, "links ignore letter case");
        Check(CollectionLinks.For("Outfits", links) == null && CollectionLinks.For(string.Empty, links) == null, "unlinked folders and the root use your own collection");
        Check(CollectionLinks.IsInside("Collections/Cat", "Collections") && !CollectionLinks.IsInside("CollectionsOld", "Collections"), "inside a folder means below it, not a name that starts the same");
        Check(CollectionLinks.FolderName(" Faith / RP ") == "Faith - RP", "folder names from collection names lose slashes");

        var none = new Dictionary<string, List<string>>();
        var mine = new Dictionary<string, ModSetting>(StringComparer.OrdinalIgnoreCase)
        {
            ["Body"] = new(true, 10, none, false),
            ["Old Dress"] = new(true, 0, none, false),
            ["Hair"] = new(true, 0, new() { ["Style"] = new() { "Long" } }, false),
        };
        var theirs = new Dictionary<string, ModSetting>(StringComparer.OrdinalIgnoreCase)
        {
            ["Body"] = new(true, 10, none, false),
            ["Cat Ears"] = new(true, 5, none, false),
            ["Hair"] = new(true, 0, new() { ["Style"] = new() { "Short" } }, false),
            ["Old Dress"] = new(false, 0, none, false),
        };
        var diff = CollectionDiff.Overrides(mine, theirs);
        Check(diff.Count == 3, "only the differences are set (same mod, same settings: left alone)");
        Check(diff.Exists(o => o.Dir == "Cat Ears" && o.Enabled && o.Priority == 5), "mods enabled there are enabled with their priority");
        Check(diff.Exists(o => o.Dir == "Old Dress" && !o.Enabled), "mods enabled here but not there are turned off");
        Check(diff.Exists(o => o.Dir == "Hair" && o.Options["Style"][0] == "Short"), "options are copied");

        Check(DesignPieces.ItemKey("Body", 0x0001_17AE) == "e6062_top" && DesignPieces.ItemKey("Ears", 123) == "a0123_ear", "item models become model keys");
        var keys = DesignPieces.ModKeys(new[]
        {
            "chara/equipment/e6062/model/c0201e6062_top.mdl",
            "chara/equipment/e6062/texture/v01_c0201e6062_top_n.tex",
            "chara/accessory/a0123/material/v0001/mt_c0101a0123_ear_a.mtrl",
            "chara/equipment/e6062/e6062.imc",
        });
        Check(keys.SetEquals(new[] { "e6062_top", "a0123_ear" }), "mods are read as the models they change");

        var modKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cat Top"] = new(StringComparer.OrdinalIgnoreCase) { "e6062_top" },
            ["Cat Boots"] = new(StringComparer.OrdinalIgnoreCase) { "e6062_sho" },
            ["RP Top"] = new(StringComparer.OrdinalIgnoreCase) { "e6062_top" },
        };
        var colls = new List<(Guid, IReadOnlyCollection<string>)>
        {
            (cat, new[] { "Cat Top", "Cat Boots" }),
            (rp, new[] { "RP Top" }),
        };
        var design = new[] { "e6062_top", "e6062_sho", "e0001_glv" };
        Check(DesignPieces.Suggest(design, modKeys, colls, Array.Empty<string>()) is { } s && s.Collection == cat && s.Pieces == 2, "the collection that explains most pieces wins");
        Check(DesignPieces.Suggest(new[] { "e6062_top" }, modKeys, colls, Array.Empty<string>()) == null, "a tie suggests nothing");
        Check(DesignPieces.Suggest(new[] { "e6062_sho" }, modKeys, colls, new[] { "Cat Boots" }) == null, "pieces the design's own mods change don't count");
    }
}
