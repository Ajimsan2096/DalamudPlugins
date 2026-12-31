using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using DalamudPlugins.Shared.Security;
using K4os.Compression.LZ4.Legacy;

namespace ModCurator.Data;

/// <summary>
/// Writes .mcdf files (Mare Character Data File, version 1): one look with its mods, that Lightless, Player Sync and
/// Brio can load. An LZ4 stream with "MCDF", the version byte, the length of a JSON, the JSON (Glamourer state,
/// Customize+ profile, Penumbra's meta changes and the list of files) and then the content of each file, in the
/// order of the list. Pure file work, so it can run in the background and in the tests.
/// </summary>
public static class McdfFile
{
    public const string Extension = ".mcdf";
    public const byte Version = 1;

    /// <summary>What a character can load; anything else is never put in the file.</summary>
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mdl", ".tex", ".mtrl", ".tmb", ".pap", ".avfx", ".atex", ".sklb", ".eid", ".phyb", ".pbd", ".scd", ".skp", ".shpk", ".kdb",
    };

    // The names of these properties are the format's: they are the JSON's keys.
    public sealed record FileData(IReadOnlyList<string> GamePaths, int Length, string Hash);
    public sealed record FileSwap(IReadOnlyList<string> GamePaths, string FileSwapPath);

    public sealed class Header
    {
        public string Description { get; init; } = string.Empty;
        public string GlamourerData { get; init; } = string.Empty;
        public string CustomizePlusData { get; init; } = string.Empty;
        public string ManipulationData { get; init; } = string.Empty;
        public List<FileData> Files { get; init; } = new();
        public List<FileSwap> FileSwaps { get; init; } = new();
    }

    /// <summary>The look, besides its files.</summary>
    public sealed record Look(string Description, string Glamourer, string CustomizePlus, string Manipulations);

    /// <summary>What goes in the file: files on disk and swaps to other game files, each with the game paths it replaces.</summary>
    public sealed class Plan
    {
        public readonly Dictionary<string, List<string>> Files = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, List<string>> Swaps = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Files left out because they are not where mods are.</summary>
        public readonly HashSet<string> Rejected = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed record Result(int Files, long Bytes, int Missing);

    /// <summary>
    /// True for a game path that belongs in the file. As in Mare, animations, sounds and effects that are not from a
    /// weapon or a piece of gear stay out: they are not part of the look.
    /// </summary>
    public static bool Shares(string gamePath)
    {
        var ext = Path.GetExtension(gamePath).ToLowerInvariant();
        return ext switch
        {
            ".pap" or ".tmb" or ".scd" => false,
            ".avfx" or ".atex" => gamePath.Contains("/weapon/", StringComparison.OrdinalIgnoreCase)
                                  || gamePath.Contains("/equipment/", StringComparison.OrdinalIgnoreCase),
            _ => Extensions.Contains(ext),
        };
    }

    /// <summary>
    /// Chooses what to put in the file from the files a character uses (actual file → game paths). When two files
    /// claim a game path the first one wins. A file on disk is only taken from inside <paramref name="roots"/> and if
    /// it is of a kind characters use: a mod must not be able to slip another file of the computer into what is shared.
    /// </summary>
    public static Plan Choose(IEnumerable<KeyValuePair<string, IEnumerable<string>>> used, IReadOnlyList<string> roots)
    {
        var plan = new Plan();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (actual, games) in used)
        {
            var onDisk = Path.IsPathRooted(actual);
            var normal = actual.Replace('\\', '/').ToLowerInvariant();
            foreach (var raw in games)
            {
                var game = raw.Replace('\\', '/').ToLowerInvariant();
                if (!Shares(game) || game == normal)
                    continue;
                if (!Extensions.Contains(Path.GetExtension(actual)) || onDisk && !roots.Any(r => SafePath.IsInside(r, actual)))
                {
                    plan.Rejected.Add(actual);
                    continue;
                }
                if (!taken.Add(game))
                    continue;
                var target = onDisk ? plan.Files : plan.Swaps;
                var key = onDisk ? actual : normal;
                if (!target.TryGetValue(key, out var list))
                    target[key] = list = new List<string>();
                list.Add(game);
            }
        }
        return plan;
    }

    /// <summary>
    /// Writes the file (complete or not at all). <paramref name="progress"/> gets the fraction done. Files that no
    /// longer exist are left out and counted.
    /// </summary>
    public static Result Write(string path, Look look, Plan plan, Action<float>? progress = null, CancellationToken token = default)
    {
        var buffer = new byte[1 << 20];
        var sizes = plan.Files.Keys.ToDictionary(f => f, SizeOf, StringComparer.OrdinalIgnoreCase);
        // Every byte is read twice: for its hash, then to be written.
        var total = Math.Max(1, sizes.Values.Sum() * 2);
        long read = 0;
        void Advance(int count)
        {
            token.ThrowIfCancellationRequested();
            read += count;
            progress?.Invoke(Math.Min(1f, (float)read / total));
        }

        // The same content in several mods is stored once.
        var contents = new Dictionary<string, (string File, long Length, List<string> Games)>(StringComparer.Ordinal);
        var missing = 0;
        foreach (var (file, games) in plan.Files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (sizes[file] is <= 0 or > int.MaxValue)
            {
                missing++;
                continue;
            }
            using var stream = Open(file);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            long length = 0;
            int n;
            while ((n = stream.Read(buffer)) > 0)
            {
                sha.AppendData(buffer, 0, n);
                length += n;
                Advance(n);
            }
            var hash = Convert.ToHexString(sha.GetHashAndReset());
            if (contents.TryGetValue(hash, out var same))
                same.Games.AddRange(games);
            else
                contents[hash] = (file, length, new List<string>(games));
        }

        var header = new Header
        {
            Description = look.Description,
            GlamourerData = look.Glamourer,
            CustomizePlusData = look.CustomizePlus,
            ManipulationData = look.Manipulations,
            Files = contents.Select(c => new FileData(c.Value.Games, checked((int)c.Value.Length), c.Key)).ToList(),
            FileSwaps = plan.Swaps.Select(s => new FileSwap(s.Value, s.Key)).ToList(),
        };
        AtomicFile.Write(path, target =>
        {
            using var lz4 = new LZ4Stream(target, LZ4StreamMode.Compress, LZ4StreamFlags.HighCompression | LZ4StreamFlags.IsolateInnerStream);
            lz4.Write("MCDF"u8);
            lz4.WriteByte(Version);
            var json = JsonSerializer.SerializeToUtf8Bytes(header);
            lz4.Write(BitConverter.GetBytes(json.Length));
            lz4.Write(json);
            foreach (var file in header.Files)
            {
                using var stream = Open(contents[file.Hash].File);
                // Exactly the length in the list: one byte more or less would shift every file after it.
                var left = file.Length;
                while (left > 0)
                {
                    var n = stream.Read(buffer, 0, Math.Min(buffer.Length, left));
                    if (n == 0)
                        throw new IOException("A mod file changed while the look was being saved.");
                    lz4.Write(buffer, 0, n);
                    left -= n;
                    Advance(n);
                }
            }
            lz4.Flush();
        });
        progress?.Invoke(1f);
        return new Result(header.Files.Count, new FileInfo(path).Length, missing);
    }

    /// <summary>A design's name as a file name (without extension).</summary>
    public static string NameFor(string design)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(design.Select(c => invalid.Contains(c) ? '_' : c)).Trim(' ', '.');
        return name.Length == 0 ? "design" : name;
    }

    /// <summary>A path for a design in a folder that is not taken: "Name.mcdf", "Name (2).mcdf"…</summary>
    public static string FreePath(string folder, string design)
    {
        var name = NameFor(design);
        var path = Path.Combine(folder, name + Extension);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}){Extension}");
        return path;
    }

    private static long SizeOf(string file)
    {
        var info = new FileInfo(file);
        return info.Exists ? info.Length : 0;
    }

    private static FileStream Open(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
