using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using K4os.Compression.LZ4.Legacy;
using ModCurator.Data;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>.mcdf files: what goes in, and that they read back the way Mare's successors and Brio read them.</summary>
public static class McdfTests
{
    private static KeyValuePair<string, IEnumerable<string>> Used(string actual, params string[] games) => new(actual, games);

    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "mc-mcdf-" + Guid.NewGuid().ToString("N"));
        try
        {
            var mods = Path.Combine(root, "mods");
            Directory.CreateDirectory(mods);
            string Make(string name, byte[] data)
            {
                var path = Path.Combine(mods, name);
                File.WriteAllBytes(path, data);
                return path;
            }
            var big = new byte[3_500_001];
            new Random(1).NextBytes(big);
            var a = Make("a.mdl", big);
            var b = Make("b.tex", new byte[] { 1, 2, 3 });
            var copy = Make("copy.tex", new byte[] { 1, 2, 3 });
            var empty = Make("empty.tex", Array.Empty<byte>());
            var secret = Path.Combine(root, "secret.tex");
            File.WriteAllBytes(secret, new byte[] { 9 });
            var json = Make("settings.json", new byte[] { 9 });

            var plan = McdfFile.Choose(new[]
            {
                Used(a, "chara/equipment/e0001/model/A.mdl"),
                Used(b, "chara/b1.tex", "chara\\b2.tex"),
                Used(copy, "chara/c.tex", "chara/b1.tex"),
                Used(empty, "chara/empty.tex"),
                Used(Path.Combine(mods, "gone.tex"), "chara/gone.tex"),
                Used(secret, "chara/secret.tex"),
                Used(Path.Combine(mods, "..", "secret.tex"), "chara/secret2.tex"),
                Used(json, "chara/settings.tex"),
                Used("chara/other.mtrl", "chara/swapped.mtrl"),
                Used("chara/same.tex", "chara/same.tex"),
                Used(Path.Combine(mods, "dance.pap"), "chara/human/c0101/animation/dance.pap"),
            }, new[] { mods, string.Empty });
            Check(plan.Files[b].SequenceEqual(new[] { "chara/b1.tex", "chara/b2.tex" }), "game paths are normalised");
            Check(plan.Files[copy].SequenceEqual(new[] { "chara/c.tex" }), "a game path belongs to the first file that claims it");
            Check(plan.Rejected.SetEquals(new[] { secret, Path.Combine(mods, "..", "secret.tex"), json }), "files outside the mods, or of another kind, never go in");
            Check(plan.Swaps.Count == 1 && plan.Swaps["chara/other.mtrl"][0] == "chara/swapped.mtrl", "swaps to other game files are kept, unmodded files are not");
            Check(!plan.Files.Keys.Any(f => f.EndsWith(".pap")), "animations stay out");
            Check(McdfFile.Shares("chara/weapon/w0101/vfx/eff/vw0001.avfx") && !McdfFile.Shares("vfx/common/eff/x.avfx"), "only effects of weapons and gear go in");

            var file = Path.Combine(root, "look.mcdf");
            var progress = 0f;
            var result = McdfFile.Write(file, new McdfFile.Look("Café", "glam", "cplus", "meta"), plan, p => progress = p);
            Check(result is { Files: 2, Missing: 2 } && result.Bytes == new FileInfo(file).Length, "the same content is stored once; missing and empty files are counted");
            Check(progress == 1f, "progress reaches the end");

            // The way Brio and Mare's successors read it.
            using (var lz4 = new LZ4Stream(File.OpenRead(file), LZ4StreamMode.Decompress, LZ4StreamFlags.HighCompression))
            using (var reader = new BinaryReader(lz4))
            {
                Check(new string(reader.ReadChars(4)) == "MCDF" && reader.ReadByte() == 1, "signature and version");
                using var doc = JsonDocument.Parse(reader.ReadBytes(reader.ReadInt32()));
                var h = doc.RootElement;
                Check(h.GetProperty("Description").GetString() == "Café" && h.GetProperty("GlamourerData").GetString() == "glam"
                      && h.GetProperty("CustomizePlusData").GetString() == "cplus" && h.GetProperty("ManipulationData").GetString() == "meta", "the look");
                Check(h.GetProperty("FileSwaps")[0].GetProperty("FileSwapPath").GetString() == "chara/other.mtrl", "the swaps");
                var contents = new Dictionary<string, byte[]>();
                foreach (var f in h.GetProperty("Files").EnumerateArray())
                {
                    var data = reader.ReadBytes(f.GetProperty("Length").GetInt32());
                    Check(f.GetProperty("Hash").GetString() == Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data)), "each content matches its hash");
                    foreach (var g in f.GetProperty("GamePaths").EnumerateArray())
                        contents[g.GetString()!] = data;
                }
                Check(contents["chara/equipment/e0001/model/a.mdl"].SequenceEqual(big) && contents["chara/c.tex"].Length == 3 && contents["chara/b2.tex"].Length == 3,
                      "every game path gets its file");
                Check(reader.ReadBytes(1).Length == 0, "nothing after the last file");
            }

            Check(McdfFile.FreePath(root, "look") == Path.Combine(root, "look (2).mcdf") && McdfFile.FreePath(root, "new") == Path.Combine(root, "new.mcdf"),
                  "saving a folder never overwrites a file");
            Check(McdfFile.NameFor("a/b ") == "a_b" && McdfFile.NameFor("..") == "design", "design names become file names");

            var stopped = Path.Combine(root, "stopped.mcdf");
            var cancel = new CancellationTokenSource();
            try
            {
                McdfFile.Write(stopped, new McdfFile.Look("", "", "", ""), plan, p => { if (p > 0.6f) cancel.Cancel(); }, cancel.Token);
                Check(false, "stopping ends the export");
            }
            catch (OperationCanceledException)
            {
                Check(Directory.GetFiles(root, "stopped*").Length == 0, "stopping leaves no file behind");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
    }
}
