using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using static ModCurator.Text;

namespace ModCurator.Data;

/// <summary>
/// Reads Penumbra's and Glamourer's files without ever writing to them. Runs off the framework thread.
/// Mods are cached by the write time of their json files, so a new scan only re-reads what changed; the cache is
/// saved to disk (see DiskReader.Cache.cs), so this also holds after restarting the game or updating the plugin.
/// </summary>
public sealed partial class DiskReader
{
    private readonly ConcurrentDictionary<string, (long Stamp, ModFiles Files)> modCache = new(StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ mods

    public ModFiles ReadMod(string modDirectory, string dir)
    {
        var path = Path.Combine(modDirectory, dir);
        long stamp;
        string[] groupFiles;
        string[] bakFiles = Array.Empty<string>();
        try
        {
            if (!Directory.Exists(path))
                return new ModFiles();
            groupFiles = Directory.GetFiles(path, "group_*.json");
            if (groupFiles.Length == 0 && !File.Exists(Path.Combine(path, "default_mod.json")))
                bakFiles = Directory.GetFiles(path, "*.json.bak");
            Array.Sort(groupFiles, StringComparer.OrdinalIgnoreCase);
            stamp = groupFiles.Length * 7919 + bakFiles.Length;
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
        var notes = files.ReadNotes;
        try
        {
            var meta = Load(Path.Combine(path, "meta.json"), notes);
            if (meta != null)
            {
                files.MetaFound = true;
                files.Name = Str(meta, "Name");
                files.Author = Str(meta, "Author");
                files.Version = Str(meta, "Version");
            }
            else
            {
                notes.Add(T("meta.json missing or unreadable", "meta.json no existe o no se puede leer"));
            }
            if (Load(Path.Combine(path, "default_mod.json"), notes) is { } def)
                ReadOption(def, files.Default, path, content);
            else if (groupFiles.Length == 0 && meta != null)
                ReadSingleFile(meta, files, path, content, notes);
            if (files.Default.Paths.Count == 0 && files.Default.Manipulations.Count == 0 && files.Groups.Count == 0 && groupFiles.Length == 0 && bakFiles.Length > 0)
            {
                // Last resort: the copies Penumbra kept when it changed its file layout. They can be outdated.
                notes.Add(T("read from the .bak copies (may be outdated)", "leído de las copias .bak (pueden estar desactualizadas)"));
                if (bakFiles.FirstOrDefault(f => Path.GetFileName(f).Equals("default_mod.json.bak", StringComparison.OrdinalIgnoreCase)) is { } db
                    && Load(db, notes) is { } bdef)
                    ReadOption(bdef, files.Default, path, content);
                groupFiles = bakFiles.Where(f => Path.GetFileName(f).StartsWith("group_", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            foreach (var gf in groupFiles)
            {
                if (Load(gf, notes) is not { } g)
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
                if (group.Options.Count == 0 && group.Containers.Count == 0 && !group.Type.Equals("Imc", StringComparison.OrdinalIgnoreCase))
                {
                    // Unknown layout: read the whole group as one option so its files still count.
                    var opt = new ModOption { Name = group.Name };
                    ReadOption(g, opt, path, content);
                    if (opt.Paths.Count > 0 || opt.Manipulations.Count > 0)
                    {
                        group.Options.Add(opt);
                        notes.Add($"{Path.GetFileName(gf)}: {T("no Options list, read as a whole", "sin lista Options, leído entero")}");
                    }
                }
                files.Groups.Add(group);
            }
            files.GroupFiles = Math.Max(files.GroupFiles, groupFiles.Length);
        }
        catch (Exception ex)
        {
            notes.Add($"{ex.GetType().Name}: {ex.Message}");
            Plugin.Log.Warning(ex, $"Mod Curator could not read mod {dir}");
        }

        Summarize(files, content);
        modCache[dir] = (stamp, files);
        cacheDirty = true;
        return files;
    }

    public void ForgetMissing(IEnumerable<string> installed)
    {
        var keep = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
        foreach (var key in modCache.Keys)
            if (!keep.Contains(key) && modCache.TryRemove(key, out _))
                cacheDirty = true;
    }

    private static bool IsGroupList(JArray arr) =>
        arr.Count > 0 && arr.All(t => t is JObject o && (o["Options"] is JArray || o["Containers"] is JArray
                                                        || o.GetValue("Type", StringComparison.OrdinalIgnoreCase)?.ToString() is "Single" or "Multi" or "Imc" or "Combining"));

    private static ModGroup ReadGroup(JObject g, string path, List<string> content)
    {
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
        return group;
    }

    /// <summary>
    /// Newer Penumbra versions keep everything in meta.json (the old default_mod.json and group files are left as .bak).
    /// Finds the option groups (any list of objects with Options/Containers or a group Type) and the default option
    /// (a "Default…" object, or else every file listed outside the groups), whatever the exact names.
    /// </summary>
    private static void ReadSingleFile(JObject meta, ModFiles files, string path, List<string> content, List<string> notes)
    {
        var groupLists = meta.Descendants().OfType<JArray>().Where(IsGroupList).ToList();
        foreach (var list in groupLists)
            foreach (var g in list.OfType<JObject>())
                files.Groups.Add(ReadGroup(g, path, content));
        files.GroupFiles = files.Groups.Count;

        var def = meta.Properties().FirstOrDefault(p => p.Name.StartsWith("Default", StringComparison.OrdinalIgnoreCase) && p.Value is JObject)?.Value as JObject;
        if (def != null)
        {
            ReadOption(def, files.Default, path, content);
        }
        else
        {
            // Everything that is not inside a group list belongs to the default option.
            var copy = (JObject)meta.DeepClone();
            foreach (var list in copy.Descendants().OfType<JArray>().Where(IsGroupList).ToList())
                list.Parent?.Remove();
            ReadOption(copy, files.Default, path, content);
        }
        notes.Add(TF("new layout: everything in meta.json ({0} option groups)", "formato nuevo: todo en meta.json ({0} grupos de opciones)", files.Groups.Count));
    }

    /// <summary>Reads one option. <paramref name="content"/> collects "game path = file size" lines for the fingerprint.</summary>
    private static void ReadOption(JObject o, ModOption opt, string modPath, List<string> content)
    {
        if (Get(o, "Files") is JObject f)
            foreach (var p in f.Properties())
                AddFile(opt, p.Name, p.Value, modPath, content);
        if (Get(o, "FileSwaps") is JObject s)
            foreach (var p in s.Properties())
                AddSwap(opt, p.Name, p.Value.ToString(), content);
        if (Get(o, "Manipulations") is JArray m)
            foreach (var x in m.OfType<JObject>())
                if (Str(x, "Type") is { Length: > 0 } t)
                    opt.Manipulations.Add(t);
        if (opt.Paths.Count == 0 && opt.Manipulations.Count == 0)
            ScanGeneric(o, opt, modPath, content);
    }

    /// <summary>
    /// Fallback for layouts this version doesn't know: any property whose name is a game path is a replaced file,
    /// any object with "Type" and "Manipulation" is a metadata change. Nested option lists are skipped (they belong
    /// to their own option).
    /// </summary>
    private static void ScanGeneric(JToken token, ModOption opt, string modPath, List<string> content)
    {
        switch (token)
        {
            case JObject obj:
                if (obj["Manipulation"] != null && obj.GetValue("Type", StringComparison.OrdinalIgnoreCase) is { Type: JTokenType.String } type)
                    opt.Manipulations.Add(type.ToString());
                if (obj.GetValue("GamePath", StringComparison.OrdinalIgnoreCase) is { Type: JTokenType.String } gp && GamePaths.LooksLikeGamePath(gp.ToString()))
                    AddFile(opt, gp.ToString(), obj.GetValue("Path", StringComparison.OrdinalIgnoreCase) ?? JValue.CreateNull(), modPath, content);
                foreach (var p in obj.Properties())
                {
                    if (GamePaths.LooksLikeGamePath(p.Name))
                    {
                        if (p.Value.Type == JTokenType.String && GamePaths.LooksLikeGamePath(p.Value.ToString()))
                            AddSwap(opt, p.Name, p.Value.ToString(), content);
                        else
                            AddFile(opt, p.Name, p.Value, modPath, content);
                    }
                    else if (!p.Name.Equals("Options", StringComparison.OrdinalIgnoreCase) && !p.Name.Equals("Containers", StringComparison.OrdinalIgnoreCase))
                    {
                        ScanGeneric(p.Value, opt, modPath, content);
                    }
                }
                break;
            case JArray arr:
                foreach (var t in arr)
                    ScanGeneric(t, opt, modPath, content);
                break;
        }
    }

    private static void AddFile(ModOption opt, string gamePath, JToken source, string modPath, List<string> content)
    {
        var game = GamePaths.Normalize(gamePath);
        opt.Paths.Add(game);
        long size = -1;
        var local = string.Empty;
        if (source.Type == JTokenType.String)
        {
            local = source.ToString().Replace('\\', '/');
            try
            {
                // Only inside the mod: its json is somebody else's, and asking Windows about "\\server\file" would
                // already send the user's credentials there.
                if (SafePath.Resolve(modPath, local) is { } full && new FileInfo(full) is { Exists: true } file)
                    size = file.Length;
            }
            catch (Exception)
            {
                // invalid path in the json: leave the size unknown
            }
        }
        content.Add($"{game}={size}");
        if (local.Length > 0)
            content.Add($"\u0001{game}\u0002{local}");
        if (local.Length > 0 && size >= 0)
            content.Add($"\u0003{local}\u0002{size}");
    }

    private static void AddSwap(ModOption opt, string gamePath, string target, List<string> content)
    {
        var game = GamePaths.Normalize(gamePath);
        opt.Paths.Add(game);
        content.Add($"{game}>{GamePaths.Normalize(target)}");
    }

    /// <summary>What is on disk for one mod, for the diagnostics: file names and the start of its json files.</summary>
    public static string Describe(string modDirectory, string dir)
    {
        var path = Path.Combine(modDirectory, dir);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Mod folder: {dir}");
        try
        {
            if (!Directory.Exists(path))
                return sb.AppendLine("(folder does not exist)").ToString();
            var entries = Directory.GetFileSystemEntries(path).Select(Path.GetFileName).OrderBy(x => x).ToList();
            sb.AppendLine($"Entries ({entries.Count}): {string.Join(", ", entries.Take(30))}{(entries.Count > 30 ? ", …" : "")}");
            foreach (var name in new[] { "meta.json", "default_mod.json" }.Concat(Directory.GetFiles(path, "group_*.json").Select(Path.GetFileName).OrderBy(x => x).Take(2)))
            {
                var f = Path.Combine(path, name!);
                if (!File.Exists(f))
                    continue;
                var text = File.ReadAllText(f);
                sb.AppendLine($"--- {name} ({text.Length} chars)");
                sb.AppendLine(text.Length > 1500 ? text[..1500] + " …" : text);
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"{ex.GetType().Name}: {ex.Message}");
        }
        return sb.ToString();
    }

    private static void Summarize(ModFiles f, List<string> content)
    {
        // File map entries travel in the content list (marked with \u0001), so every option is covered without a second pass.
        foreach (var line in content.Where(l => l.StartsWith('\u0001')).Distinct())
        {
            var cut = line.IndexOf('\u0002');
            f.FileMap.Add((line[1..cut], line[(cut + 1)..]));
        }
        content.RemoveAll(l => l.StartsWith('\u0001'));

        // Sizes of the files the mod uses (marked with \u0003), each file counted once even if several options use it.
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in content.Where(l => l.StartsWith('\u0003')))
        {
            var cut = line.IndexOf('\u0002');
            if (long.TryParse(line.AsSpan(cut + 1), out var size))
                sizes[line[1..cut]] = size;
        }
        f.Bytes = sizes.Values.Sum();
        content.RemoveAll(l => l.StartsWith('\u0003'));

        Classify(f);

        // Same game paths AND same file sizes: two mods that merely replace the same item have different files.
        var sorted = string.Join('\n', content.Distinct().OrderBy(p => p, StringComparer.Ordinal));
        f.Fingerprint = sorted.Length == 0 ? string.Empty : Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(sorted)));
    }

    /// <summary>
    /// What the mod is (kind, pieces, races, legacy hair…), from its options, name and file map. Kept apart from the
    /// reading so a mod loaded from the saved cache is classified with this version's rules.
    /// </summary>
    internal static void Classify(ModFiles f)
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
        bool hairTex = false, hairNew = false, gearOld = false, gearId = false;
        foreach (var p in f.AllPaths)
        {
            var k = GamePaths.Classify(p);
            counts[k] = counts.GetValueOrDefault(k) + 1;
            if (GamePaths.HumanRaceCode(p) is { } race && GamePaths.IsRaceSpecific(k))
                f.Races.Add(race);
            if (GamePaths.GearSlotOf(p) is { } slot)
                f.GearSlots.Add(slot);
            if (k == ContentKind.Hair && GamePaths.HairstyleOf(p) is { } style)
                f.Hairstyles.Add(style);
            if (GamePaths.AccessorySlotOf(p) is { } acc)
                f.AccessorySlots.Add(acc);
            hairTex |= GamePaths.IsLegacyHairTexture(p);
            hairNew |= GamePaths.IsDawntrailHairTexture(p);
            gearOld |= GamePaths.IsLegacyGearTexture(p);
            gearId |= GamePaths.IsGearIdTexture(p);
        }
        // A mod that also ships Dawntrail-named hair textures (_norm/_mask) is already updated.
        f.LegacyHair = hairTex && !hairNew;
        if (f.LegacyHair)
            f.LegacyHairFiles.AddRange(f.FileMap.Where(x => GamePaths.HairTextureRole(x.Game) != HairRole.None));
        f.LegacyGear = gearOld && !gearId;

        f.Emote = f.AllPaths.Any(GamePaths.IsEmotePath);
        f.Gender = Genders.FromPaths(f.AllPaths) ?? Genders.FromName(f.Name);
        f.Items = Genders.Items(f.AllPaths);
        f.FaceModels = f.AllPaths.Any(p => p.Contains("/obj/face/", StringComparison.OrdinalIgnoreCase) && p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase));
        var total = counts.Values.Sum();
        if (total > 0)
        {
            var known = counts.Where(c => c.Key != ContentKind.Unknown).OrderByDescending(c => c.Value).ToList();
            f.Kind = known.Count > 0 ? known[0].Key : ContentKind.Unknown;
            f.Kinds.AddRange(known.Where(c => c.Value * 100 >= total * 15).Select(c => c.Key));
            // Gear: the piece comes from which pieces are touched, not from file counts (shoes often ship a model per
            // race, and textures shared by a set name no piece). One piece → that piece.
            if (f.GearSlots.Count == 1 && (GamePaths.IsGear(f.Kind) || f.Kind == ContentKind.Accessory && f.AccessorySlots.Count == 0))
            {
                var only = f.GearSlots.First();
                f.Kind = only;
                f.Kinds.RemoveAll(GamePaths.IsGear);
                f.Kinds.Insert(0, only);
            }
        }
    }

    /// <summary>
    /// Hash of the bytes of every file the mod uses (with its game path), to tell real copies from mods that only
    /// replace the same files with files of the same size (recolours, variants). Cached by the files' sizes and dates.
    /// </summary>
    /// <returns>True when the hash was computed now (false: the cached one still holds).</returns>
    public static bool ComputeContentHash(string modDirectory, string dir, ModFiles f)
    {
        var root = Path.Combine(modDirectory, dir);
        // Files the json places outside the mod's own folder are never opened.
        var infos = f.FileMap.Select(x => (x.Game, Full: SafePath.Resolve(root, x.Local))).Where(x => x.Full != null)
            .Select(x => (x.Game, File: new FileInfo(x.Full!)))
            .OrderBy(x => x.Game, StringComparer.Ordinal).ThenBy(x => x.File.FullName, StringComparer.Ordinal).ToList();
        long stamp = infos.Count;
        foreach (var (_, file) in infos)
            stamp = unchecked(stamp * 31 + (file.Exists ? file.Length * 17 + file.LastWriteTimeUtc.Ticks : -1));
        if (f.ContentHash != null && f.ContentStamp == stamp)
            return false;
        using var total = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var buffer = new byte[1 << 16];
        foreach (var (game, file) in infos)
        {
            total.AppendData(Encoding.UTF8.GetBytes(game + "\n"));
            if (!file.Exists)
                continue;
            try
            {
                using var stream = file.OpenRead();
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    total.AppendData(buffer, 0, read);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, $"Could not hash {file.FullName}");
            }
        }
        // Swaps and metadata are already in the fingerprint; add it so they count too.
        total.AppendData(Encoding.UTF8.GetBytes(f.Fingerprint));
        f.ContentHash = Convert.ToHexString(total.GetHashAndReset());
        f.ContentStamp = stamp;
        return true;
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

    private static readonly string[] DesignGearSlots = { "MainHand", "OffHand", "Head", "Body", "Hands", "Legs", "Feet", "Ears", "Neck", "Wrists", "RFinger", "LFinger" };
    private static readonly HashSet<string> DesignHairValues = new(StringComparer.Ordinal) { "Hairstyle", "HairColor", "Highlights", "HighlightsColor" };

    public static void ParseDesign(JObject j, DesignEntry d)
    {
        d.DataRead = true;
        if (Get(j, "Tags") is JArray tags)
            d.Tags = tags.Select(t => t.ToString()).Where(s => s.Length > 0).ToList();
        if (Get(j, "Mods") is JArray mods)
            foreach (var m in mods.OfType<JObject>())
            {
                // Older files say "Remove"/"Inherit": true; newer ones (preset Version 3) a "State" word instead.
                var state = Str(m, "State");
                var a = new ModAssociation
                {
                    Name = Str(m, "Name"),
                    Directory = Str(m, "Directory"),
                    Remove = Bool(m, "Remove") || state.Equals("RemoveTemporary", StringComparison.OrdinalIgnoreCase),
                    Inherit = Bool(m, "Inherit") || state.Equals("Inherited", StringComparison.OrdinalIgnoreCase),
                };
                if (a.Name.Length == 0 && a.Directory.Length == 0)
                    continue;
                if (Get(m, "Settings") is JObject s)
                    foreach (var p in s.Properties())
                        a.Settings[p.Name] = p.Value is JArray arr ? arr.Select(x => x.ToString()).ToList() : new List<string> { p.Value.ToString() };
                d.Mods.Add(a);
            }
        if (Get(j, "Equipment") is JObject equip)
            foreach (var slot in DesignGearSlots)
                if (Get(equip, slot) is JObject s && Bool(s, "Apply"))
                    d.GearSlots++;
        if (Get(j, "Customize") is JObject cust)
        {
            var applied = cust.Properties().Where(p => p.Value is JObject v && Bool(v, "Apply")).Select(p => p.Name).ToList();
            d.CustomizeValues = applied.Count;
            d.HairOnly = applied.Count > 0 && applied.All(DesignHairValues.Contains);
            static byte Val(JObject c, string key) => Get(c, key) is JObject o && Get(o, "Value") is { } v && byte.TryParse(v.ToString(), out var b) ? b : (byte)0;
            // The race the design was made on, even when it does not apply race and gender: it tells whose design it is.
            d.RaceApplied = applied.Contains("Race") && applied.Contains("Gender");
            if (Val(cust, "Race") > 0)
                d.RaceCode = GamePaths.RaceCode(Val(cust, "Race"), Val(cust, "Clan") is var clan && clan % 2 == 0 && clan > 0 ? (byte)2 : (byte)1, Val(cust, "Gender"));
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
            // Glamourer writes "Enabled" only when the set is enabled (and reads a missing key as disabled).
            var set = new AutomationSet { Name = Str(s, "Name"), Enabled = Get(s, "Enabled") is { Type: JTokenType.Boolean } e && e.Value<bool>() };
            if (Get(s, "Designs") is JArray designs)
                foreach (var d in designs.OfType<JObject>())
                    if (Guid.TryParse(Str(d, "Design"), out var id) && id != Guid.Empty)
                        set.Designs.Add(id);
            sets.Add(set);
        }
        return sets;
    }

    // ------------------------------------------------------------------ json helpers

    private static JObject? Load(string file) => Load(file, null);

    private static int loggedErrors;

    /// <summary>Parses a json file. Problems go to <paramref name="notes"/> (shown in the diagnostics) and the first ones to the log.</summary>
    private static JObject? Load(string file, List<string>? notes)
    {
        try
        {
            if (!File.Exists(file))
                return null;
            var token = JToken.Parse(File.ReadAllText(file));
            if (token is JObject o)
                return o;
            notes?.Add($"{Path.GetFileName(file)}: {T("not a json object", "no es un objeto json")} ({token.Type})");
            return null;
        }
        catch (Exception ex)
        {
            notes?.Add($"{Path.GetFileName(file)}: {ex.GetType().Name}: {ex.Message}");
            if (Interlocked.Increment(ref loggedErrors) <= 5)
                Plugin.Log.Warning(ex, $"Mod Curator could not read {file}");
            return null;
        }
    }

    private static JToken? Get(JObject o, string key) => o.GetValue(key, StringComparison.OrdinalIgnoreCase);

    private static string Str(JObject o, string key) => Get(o, key) is { Type: not JTokenType.Null } t ? t.ToString().Trim() : string.Empty;

    private static bool Bool(JObject o, string key) => Get(o, key) is { Type: JTokenType.Boolean } t && t.Value<bool>();
}
