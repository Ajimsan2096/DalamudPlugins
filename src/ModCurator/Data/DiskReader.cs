using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace ModCurator.Data;

/// <summary>
/// Reads Penumbra's and Glamourer's files without ever writing to them. Runs off the framework thread.
/// Mods are cached by the write time of their json files, so a new scan only re-reads what changed.
/// </summary>
public sealed class DiskReader
{
    private readonly ConcurrentDictionary<string, (long Stamp, ModFiles Files)> modCache = new(StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ mods

    public ModFiles ReadMod(string modDirectory, string dir)
    {
        var path = Path.Combine(modDirectory, dir);
        long stamp;
        string[] groupFiles;
        try
        {
            if (!Directory.Exists(path))
                return new ModFiles();
            groupFiles = Directory.GetFiles(path, "group_*.json");
            Array.Sort(groupFiles, StringComparer.OrdinalIgnoreCase);
            stamp = groupFiles.Length;
            foreach (var f in groupFiles.Append(Path.Combine(path, "meta.json")).Append(Path.Combine(path, "default_mod.json")))
                if (File.Exists(f))
                    stamp = unchecked(stamp * 31 + File.GetLastWriteTimeUtc(f).Ticks);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"Could not list mod {dir}");
            return new ModFiles();
        }

        if (modCache.TryGetValue(dir, out var cached) && cached.Stamp == stamp)
            return cached.Files;

        var files = new ModFiles();
        var content = new List<string>();
        try
        {
            var meta = Load(Path.Combine(path, "meta.json"));
            if (meta != null)
            {
                files.MetaFound = true;
                files.Name = Str(meta, "Name");
                files.Author = Str(meta, "Author");
                files.Version = Str(meta, "Version");
            }
            if (Load(Path.Combine(path, "default_mod.json")) is { } def)
                ReadOption(def, files.Default, path, content);
            foreach (var gf in groupFiles)
            {
                if (Load(gf) is not { } g)
                    continue;
                var group = new ModGroup { Name = Str(g, "Name"), Type = Str(g, "Type") is { Length: > 0 } t ? t : "Single" };
                if (Get(g, "Options") is JArray opts)
                    foreach (var o in opts.OfType<JObject>())
                    {
                        var opt = new ModOption { Name = Str(o, "Name") };
                        ReadOption(o, opt, path, content);
                        group.Options.Add(opt);
                    }
                if (Get(g, "Containers") is JArray conts)
                    foreach (var o in conts.OfType<JObject>())
                    {
                        var opt = new ModOption { Name = Str(o, "Name") };
                        ReadOption(o, opt, path, content);
                        group.Containers.Add(opt);
                    }
                files.Groups.Add(group);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"Could not read mod {dir}");
        }

        Summarize(files, content);
        modCache[dir] = (stamp, files);
        return files;
    }

    public void ForgetMissing(IEnumerable<string> installed)
    {
        var keep = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
        foreach (var key in modCache.Keys)
            if (!keep.Contains(key))
                modCache.TryRemove(key, out _);
    }

    /// <summary>Reads one option. <paramref name="content"/> collects "game path = file size" lines for the fingerprint.</summary>
    private static void ReadOption(JObject o, ModOption opt, string modPath, List<string> content)
    {
        if (Get(o, "Files") is JObject f)
            foreach (var p in f.Properties())
            {
                var game = GamePaths.Normalize(p.Name);
                opt.Paths.Add(game);
                long size = -1;
                try
                {
                    var file = new FileInfo(Path.Combine(modPath, p.Value.ToString()));
                    if (file.Exists)
                        size = file.Length;
                }
                catch (Exception)
                {
                    // invalid path in the json: leave the size unknown
                }
                content.Add($"{game}={size}");
            }
        if (Get(o, "FileSwaps") is JObject s)
            foreach (var p in s.Properties())
            {
                var game = GamePaths.Normalize(p.Name);
                opt.Paths.Add(game);
                content.Add($"{game}>{GamePaths.Normalize(p.Value.ToString())}");
            }
        if (Get(o, "Manipulations") is JArray m)
            foreach (var x in m.OfType<JObject>())
                if (Str(x, "Type") is { Length: > 0 } t)
                    opt.Manipulations.Add(t);
    }

    private static void Summarize(ModFiles f, List<string> content)
    {
        IEnumerable<ModOption> all = new[] { f.Default };
        foreach (var g in f.Groups)
            all = all.Concat(g.Options).Concat(g.Containers);
        foreach (var o in all)
        {
            f.AllPaths.UnionWith(o.Paths);
            f.AllManipulations.UnionWith(o.Manipulations);
        }

        var counts = new Dictionary<ContentKind, int>();
        bool hairTex = false, gearOld = false, gearId = false;
        foreach (var p in f.AllPaths)
        {
            var k = GamePaths.Classify(p);
            counts[k] = counts.GetValueOrDefault(k) + 1;
            if (GamePaths.HumanRaceCode(p) is { } race && GamePaths.IsRaceSpecific(k))
                f.Races.Add(race);
            hairTex |= GamePaths.IsLegacyHairTexture(p);
            gearOld |= GamePaths.IsLegacyGearTexture(p);
            gearId |= GamePaths.IsGearIdTexture(p);
        }
        f.LegacyHair = hairTex;
        f.LegacyGear = gearOld && !gearId;

        var total = counts.Values.Sum();
        if (total > 0)
        {
            var known = counts.Where(c => c.Key != ContentKind.Unknown).OrderByDescending(c => c.Value).ToList();
            f.Kind = known.Count > 0 ? known[0].Key : ContentKind.Unknown;
            f.Kinds.AddRange(known.Where(c => c.Value * 100 >= total * 15).Select(c => c.Key));
        }

        // Same game paths AND same file sizes: two mods that merely replace the same item have different files.
        var sorted = string.Join('\n', content.Distinct().OrderBy(p => p, StringComparer.Ordinal));
        f.Fingerprint = sorted.Length == 0 ? string.Empty : Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(sorted)));
    }

    // ------------------------------------------------------------------ Penumbra collections

    /// <summary>Reads inheritance from Penumbra's collection files. Returns false if they could not be found.</summary>
    public bool ReadCollectionFiles(string penumbraConfigDir, PenumbraState state)
    {
        var dir = Path.Combine(penumbraConfigDir, "collections");
        if (!Directory.Exists(dir))
            return false;
        var byId = state.Collections.ToDictionary(c => c.Id);
        var byName = state.Collections.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var any = false;
        var texts = new List<(CollectionEntry? Owner, string Text)>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            string text;
            JObject j;
            try
            {
                text = File.ReadAllText(file);
                j = JObject.Parse(text);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, $"Could not parse {file}");
                continue;
            }
            CollectionEntry? c = null;
            if (Guid.TryParse(Str(j, "Id"), out var id))
                byId.TryGetValue(id, out c);
            if (c == null && Str(j, "Name") is { Length: > 0 } name)
                byName.TryGetValue(name, out c);
            texts.Add((c, text));
            if (c == null)
                continue;
            any = true;
            if (Get(j, "Inheritance") is JArray inh)
                c.Inherits = inh.Select(t => t.ToString()).Where(s => s.Length > 0).ToList();
        }
        // Whatever the exact file format, a collection whose id appears in another collection's file is used by it.
        foreach (var c in state.Collections)
        {
            var id = c.Id.ToString();
            if (texts.Any(t => t.Owner != c && t.Text.Contains(id, StringComparison.OrdinalIgnoreCase)))
                c.ReferencedByOthers = true;
        }
        var active = Path.Combine(penumbraConfigDir, "active_collections.json");
        try
        {
            if (File.Exists(active))
                state.ActiveCollectionsText = File.ReadAllText(active);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not read active_collections.json");
        }
        return any;
    }

    // ------------------------------------------------------------------ Glamourer

    public static string DesignFile(string glamourerConfigDir, Guid id) => Path.Combine(glamourerConfigDir, "designs", $"{id}.json");

    public static JObject? ReadDesignFile(string glamourerConfigDir, Guid id) => Load(DesignFile(glamourerConfigDir, id));

    public static void ParseDesign(JObject j, DesignEntry d)
    {
        d.DataRead = true;
        if (Get(j, "Tags") is JArray tags)
            d.Tags = tags.Select(t => t.ToString()).Where(s => s.Length > 0).ToList();
        if (Get(j, "Mods") is JArray mods)
            foreach (var m in mods.OfType<JObject>())
            {
                var a = new ModAssociation
                {
                    Name = Str(m, "Name"),
                    Directory = Str(m, "Directory"),
                    Remove = Bool(m, "Remove"),
                    Inherit = Bool(m, "Inherit"),
                };
                if (Get(m, "Settings") is JObject s)
                    foreach (var p in s.Properties())
                        a.Settings[p.Name] = p.Value is JArray arr ? arr.Select(x => x.ToString()).ToList() : new List<string> { p.Value.ToString() };
                d.Mods.Add(a);
            }
        if (Get(j, "Parameters") is JObject pars)
            foreach (var p in pars.Properties())
                if (p.Name.Contains("Hair", StringComparison.OrdinalIgnoreCase) && p.Value is JObject v && Bool(v, "Apply"))
                    d.AdvancedHairParameters.Add(p.Name);
    }

    /// <summary>Automation sets from Glamourer's automation.json, or null if it could not be read.</summary>
    public static List<AutomationSet>? ReadAutomation(string glamourerConfigDir)
    {
        if (Load(Path.Combine(glamourerConfigDir, "automation.json")) is not { } j || Get(j, "Data") is not JArray data)
            return null;
        var sets = new List<AutomationSet>();
        foreach (var s in data.OfType<JObject>())
        {
            // Only "disabled" when the file says so explicitly, never because a key is missing.
            var set = new AutomationSet { Name = Str(s, "Name"), Enabled = Get(s, "Enabled") is not { Type: JTokenType.Boolean } e || e.Value<bool>() };
            if (Get(s, "Designs") is JArray designs)
                foreach (var d in designs.OfType<JObject>())
                    if (Guid.TryParse(Str(d, "Design"), out var id) && id != Guid.Empty)
                        set.Designs.Add(id);
            sets.Add(set);
        }
        return sets;
    }

    // ------------------------------------------------------------------ json helpers

    private static JObject? Load(string file)
    {
        try
        {
            return File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"Could not parse {file}");
            return null;
        }
    }

    private static JToken? Get(JObject o, string key) => o.GetValue(key, StringComparison.OrdinalIgnoreCase);

    private static string Str(JObject o, string key) => Get(o, key) is { Type: not JTokenType.Null } t ? t.ToString().Trim() : string.Empty;

    private static bool Bool(JObject o, string key) => Get(o, key) is { Type: JTokenType.Boolean } t && t.Value<bool>();
}
