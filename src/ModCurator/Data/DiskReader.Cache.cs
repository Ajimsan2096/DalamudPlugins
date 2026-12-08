using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;

namespace ModCurator.Data;

/// <summary>
/// The mod cache saved to disk, so the first analysis after starting the game (or updating the plugin) only reads the
/// mods that changed meanwhile instead of every mod again, and does not hash the files of possible copies again.
/// Only what was read from the mod's files is saved (options, file map, sizes, content hash); what the mod is (kind,
/// pieces, races…) is worked out again on load with <see cref="Classify"/>, so new rules in an update apply at once.
/// </summary>
public sealed partial class DiskReader
{
    /// <summary>
    /// Raise when the way mod files are READ changes (ReadMod, ReadOption, AddFile, Summarize's file map, sizes or
    /// fingerprint): older caches are then dropped. Changes to <see cref="Classify"/> or GamePaths need no bump.
    /// </summary>
    private const int CacheFormat = 1;

    private volatile bool cacheDirty;
    private string cacheFile = string.Empty;
    private bool cacheLoaded;

    /// <summary>The saved cache was used: the first analysis only read the mods that changed.</summary>
    public int LoadedFromCache { get; private set; }

    /// <summary>Something in the cache changed since it was last saved (a content hash was computed, for instance).</summary>
    public void MarkDirty() => cacheDirty = true;

    /// <summary>Loads the saved cache once (on the first scan, off the framework thread). Entries for another mod folder are ignored.</summary>
    public void LoadCache(string path, string modDirectory)
    {
        if (cacheLoaded)
            return;
        cacheLoaded = true;
        cacheFile = path;
        try
        {
            if (!File.Exists(path))
                return;
            using var stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            using var reader = new JsonTextReader(new StreamReader(stream));
            var saved = new JsonSerializer().Deserialize<SavedCache>(reader);
            if (saved == null || saved.Format != CacheFormat || !string.Equals(saved.Root, modDirectory, StringComparison.OrdinalIgnoreCase))
                return;
            foreach (var m in saved.Mods)
                if (m.Dir.Length > 0)
                    modCache.TryAdd(m.Dir, (m.Stamp, m.ToFiles()));
            LoadedFromCache = saved.Mods.Count;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Mod Curator: could not read the saved mod cache; reading every mod again");
        }
    }

    /// <summary>Saves the cache if it changed (written to a temporary file first, so a crash never leaves half a file).</summary>
    public void SaveCache(string modDirectory)
    {
        if (!cacheDirty || cacheFile.Length == 0)
            return;
        cacheDirty = false;
        var tmp = cacheFile + ".tmp";
        try
        {
            var saved = new SavedCache
            {
                Format = CacheFormat,
                Root = modDirectory,
                Mods = modCache.Select(kv => SavedMod.From(kv.Key, kv.Value.Stamp, kv.Value.Files)).ToList(),
            };
            using (var stream = new GZipStream(File.Create(tmp), CompressionLevel.Fastest))
            using (var writer = new StreamWriter(stream))
                new JsonSerializer().Serialize(writer, saved);
            File.Move(tmp, cacheFile, true);
        }
        catch (Exception ex)
        {
            cacheDirty = true;
            Plugin.Log.Debug(ex, "Mod Curator: could not save the mod cache");
            try
            {
                File.Delete(tmp);
            }
            catch (Exception)
            {
                // nothing left to do
            }
        }
    }

    private sealed class SavedCache
    {
        public int Format;
        public string Root = string.Empty;
        public List<SavedMod> Mods = new();
    }

    private sealed class SavedOption
    {
        public string N = string.Empty;
        public List<string> P = new();
        public List<string> M = new();

        public static SavedOption From(ModOption o) => new() { N = o.Name, P = o.Paths.ToList(), M = o.Manipulations.ToList() };

        public ModOption ToOption()
        {
            var o = new ModOption { Name = N ?? string.Empty };
            o.Paths.UnionWith(P ?? new());
            o.Manipulations.UnionWith(M ?? new());
            return o;
        }
    }

    private sealed class SavedGroup
    {
        public string N = string.Empty;
        public string T = "Single";
        public List<SavedOption> O = new();
        public List<SavedOption> C = new();
    }

    private sealed class SavedMod
    {
        public string Dir = string.Empty;
        public long Stamp;
        public bool Meta;
        public int GroupFiles;
        public List<string> Notes = new();
        public string Name = string.Empty;
        public string Author = string.Empty;
        public string Version = string.Empty;
        public SavedOption Default = new();
        public List<SavedGroup> Groups = new();
        /// <summary>File map as [game path, local file] pairs.</summary>
        public List<string[]> Files = new();
        public long Bytes;
        public string Fingerprint = string.Empty;
        public string? Hash;
        public long HashStamp;

        public static SavedMod From(string dir, long stamp, ModFiles f) => new()
        {
            Dir = dir,
            Stamp = stamp,
            Meta = f.MetaFound,
            GroupFiles = f.GroupFiles,
            Notes = f.ReadNotes.ToList(),
            Name = f.Name,
            Author = f.Author,
            Version = f.Version,
            Default = SavedOption.From(f.Default),
            Groups = f.Groups.Select(g => new SavedGroup
            {
                N = g.Name,
                T = g.Type,
                O = g.Options.Select(SavedOption.From).ToList(),
                C = g.Containers.Select(SavedOption.From).ToList(),
            }).ToList(),
            Files = f.FileMap.Select(x => new[] { x.Game, x.Local }).ToList(),
            Bytes = f.Bytes,
            Fingerprint = f.Fingerprint,
            Hash = f.ContentHash,
            HashStamp = f.ContentStamp,
        };

        public ModFiles ToFiles()
        {
            var f = new ModFiles
            {
                MetaFound = Meta,
                GroupFiles = GroupFiles,
                Name = Name ?? string.Empty,
                Author = Author ?? string.Empty,
                Version = Version ?? string.Empty,
                Bytes = Bytes,
                Fingerprint = Fingerprint ?? string.Empty,
                ContentHash = Hash,
                ContentStamp = HashStamp,
            };
            f.ReadNotes.AddRange(Notes ?? new());
            var def = (Default ?? new SavedOption()).ToOption();
            f.Default.Paths.UnionWith(def.Paths);
            f.Default.Manipulations.UnionWith(def.Manipulations);
            foreach (var g in Groups ?? new())
            {
                var group = new ModGroup { Name = g.N ?? string.Empty, Type = g.T ?? "Single" };
                group.Options.AddRange((g.O ?? new()).Select(o => o.ToOption()));
                group.Containers.AddRange((g.C ?? new()).Select(o => o.ToOption()));
                f.Groups.Add(group);
            }
            foreach (var pair in Files ?? new())
                if (pair is { Length: 2 })
                    f.FileMap.Add((pair[0], pair[1]));
            Classify(f);
            return f;
        }
    }
}
