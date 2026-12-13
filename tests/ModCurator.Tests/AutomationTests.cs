using System;
using System.IO;
using System.Linq;
using ModCurator.Fixes;
using Newtonsoft.Json.Linq;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Changing the design of a Glamourer automation set (automation.json, as Glamourer writes it).</summary>
public static class AutomationTests
{
    public static void Run()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mc-auto-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var office = Guid.NewGuid();
            var cow = Guid.NewGuid();
            File.WriteAllText(AutomationFile.FileIn(dir), $$$"""
                {"Version":1,"Data":[
                  {"Name":"Alt","Identifier":{"Type":"Player","PlayerName":"Someone Else","HomeWorld":40},"Enabled":true,
                   "Designs":[{"Design":"{{{Guid.NewGuid()}}}","Type":15,"Conditions":{}}]},
                  {"Name":"Old","Identifier":{"Type":"Player","PlayerName":"Xia Xin","HomeWorld":40},
                   "Designs":[{"Design":"","Type":15,"Conditions":{}}]},
                  {"Name":"Little Office lady","Identifier":{"Type":"Player","PlayerName":"Xia Xin","HomeWorld":40},"Enabled":true,
                   "Designs":[{"Design":"{{{office}}}","Type":15,"Conditions":{"JobGroup":1}}]}
                ]}
                """);
            var sets = AutomationFile.SetsFor(dir, "xia xin", 40);
            Check(sets.Count == 2, "only the sets of your character (name without case, same world)");
            Check(sets[0].Name == "Little Office lady" && sets[0].Enabled && !sets[1].Enabled, "the enabled set first; a set without \"Enabled\" is disabled, as Glamourer reads it");
            Check(AutomationFile.SetsFor(dir, "Xia Xin", 41).Count == 0, "another world is another character");

            var backup = Path.Combine(dir, "backup");
            Check(AutomationFile.SetDesign(dir, backup, sets[0].SetIndex, "Renamed", 0, cow) != null, "a set renamed since it was read is not changed");
            Check(AutomationFile.SetDesign(dir, backup, sets[0].SetIndex, sets[0].Name, 0, cow) == null, "the design of the row is changed");
            var after = JObject.Parse(File.ReadAllText(AutomationFile.FileIn(dir)));
            var row = (JObject)after["Data"]![2]!["Designs"]![0]!;
            Check(row["Design"]!.ToString() == cow.ToString() && (int)row["Type"]! == 15 && (int)row["Conditions"]!["JobGroup"]! == 1,
                  "only \"Design\" changes: type and conditions stay");
            Check(File.ReadAllText(Path.Combine(backup, "automation.json")).Contains(office.ToString()), "the file is backed up before");
            Check(AutomationFile.SetsFor(dir, "Xia Xin", 40)[0].Rows.Single().Design == cow.ToString(), "read again, the set has the new design");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
