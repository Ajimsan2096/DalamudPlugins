using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static ModCurator.Text;

namespace ModCurator.Fixes;

/// <summary>A design row of a Glamourer automation set: its position and the design it applies (id, or a special name).</summary>
public sealed record AutomationRow(int Index, string Design);

/// <summary>A Glamourer automation set for your character: its position in automation.json, name, state and rows.</summary>
public sealed record AutomationTarget(int SetIndex, string Name, bool Enabled, List<AutomationRow> Rows);

/// <summary>
/// Glamourer's automation.json (version 1): { "Version": 1, "Data": [ { "Name", "Identifier", "Enabled", "Designs":
/// [ { "Design": id, "Type", "Conditions" } ], "SecondaryIdentifiers" } ] }. Glamourer writes "Enabled" only when it
/// is true. Only the "Design" of one row is changed here, with Glamourer closed, and the file is backed up first.
/// </summary>
public static class AutomationFile
{
    public static string FileIn(string glamourerDir) => Path.Combine(glamourerDir, "automation.json");

    /// <summary>The sets whose character (or one of its secondary characters) is <paramref name="player"/> of <paramref name="world"/>.</summary>
    public static List<AutomationTarget> SetsFor(string glamourerDir, string player, uint world)
    {
        var result = new List<AutomationTarget>();
        if (Load(glamourerDir) is not { } root || root["Data"] is not JArray data)
            return result;
        for (var i = 0; i < data.Count; i++)
        {
            if (data[i] is not JObject set)
                continue;
            var mine = IsPlayer(set["Identifier"] as JObject, player, world)
                       || (set["SecondaryIdentifiers"] as JArray)?.OfType<JObject>().Any(o => IsPlayer(o, player, world)) == true;
            if (!mine)
                continue;
            var rows = new List<AutomationRow>();
            if (set["Designs"] is JArray designs)
                for (var r = 0; r < designs.Count; r++)
                    if (designs[r] is JObject row)
                        rows.Add(new AutomationRow(r, row["Design"]?.ToString() ?? string.Empty));
            result.Add(new AutomationTarget(i, set["Name"]?.ToString() ?? string.Empty, set["Enabled"]?.Type == JTokenType.Boolean && set["Enabled"]!.Value<bool>(), rows));
        }
        // The enabled set first: it is the one Glamourer applies.
        return result.OrderByDescending(s => s.Enabled).ToList();
    }

    /// <summary>
    /// Makes row <paramref name="row"/> of set <paramref name="setIndex"/> apply <paramref name="design"/>, after copying
    /// the file to <paramref name="backupDir"/>. <paramref name="setName"/> guards against a file that changed since it was
    /// read. Returns an error, or null.
    /// </summary>
    public static string? SetDesign(string glamourerDir, string backupDir, int setIndex, string setName, int row, Guid design)
    {
        var file = FileIn(glamourerDir);
        if (Load(glamourerDir) is not { } root || root["Data"] is not JArray data)
            return T("Glamourer's automation file could not be read.", "No se pudo leer el archivo de automatización de Glamourer.");
        if (setIndex < 0 || setIndex >= data.Count || data[setIndex] is not JObject set || (set["Name"]?.ToString() ?? string.Empty) != setName
            || set["Designs"] is not JArray designs || row < 0 || row >= designs.Count || designs[row] is not JObject entry)
            return T("The automation set changed in Glamourer: try again.", "El set de automatización cambió en Glamourer: vuelve a intentarlo.");
        Directory.CreateDirectory(backupDir);
        File.Copy(file, Path.Combine(backupDir, "automation.json"), true);
        entry["Design"] = design.ToString();
        AtomicFile.WriteAllText(file, root.ToString(Formatting.Indented));
        return null;
    }

    private static bool IsPlayer(JObject? id, string player, uint world) =>
        id != null
        && string.Equals(id["Type"]?.ToString(), "Player", StringComparison.OrdinalIgnoreCase)
        && string.Equals(id["PlayerName"]?.ToString(), player, StringComparison.OrdinalIgnoreCase)
        && (id["HomeWorld"]?.Type is not (JTokenType.Integer or JTokenType.String) || id["HomeWorld"]!.ToString() == world.ToString());

    private static JObject? Load(string glamourerDir)
    {
        try
        {
            var file = FileIn(glamourerDir);
            return File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not read Glamourer's automation.json");
            return null;
        }
    }
}
