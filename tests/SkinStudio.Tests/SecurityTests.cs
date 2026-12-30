using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Projects, mods, brushes and archives come from strangers: none may reach other files, hang the plugin or fill the memory.</summary>
public static class SecurityTests
{
    private static void In(Action<string> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "bodystudio-security-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            test(root);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
    }

    private static bool Refused(Action read)
    {
        try
        {
            read();
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return true;
        }
    }

    /// <summary>Runs something that must be cheap: true when it neither takes long nor sets much memory aside.</summary>
    private static bool Cheap(Action work, long megabytes = 64, double seconds = 5)
    {
        var watch = Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            work();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
        return watch.Elapsed.TotalSeconds < seconds && GC.GetAllocatedBytesForCurrentThread() - before < megabytes << 20;
    }

    public static void RunProjects() => In(root =>
    {
        var mod = Path.Combine(root, "mod");
        var dir = Path.Combine(mod, ProjectFile.Folder);
        Directory.CreateDirectory(dir);
        List<Layer> Load(params object?[] layers)
        {
            File.WriteAllText(Path.Combine(dir, ProjectFile.File), JsonConvert.SerializeObject(new { Version = 1, Layers = layers }));
            return ProjectFile.Load(mod).Layers;
        }

        foreach (var path in new[] { @"\\evil.example\share\a.png", "//evil.example/share/a.png", @"C:\Users\me\a.png", "/etc/a.png", @"..\..\a.png", "../../a.png", @"\\?\C:\a.png", "a.png" })
            Check(Load(new { ImagePath = path })[0].ImagePath == Path.Combine(dir, "a.png"), $"project: a picture is only looked for in the project's folder ({path})");
        foreach (var path in new[] { @"\\evil.example\share\", "..", "../..", "a:b", "x/nul.png" })
            Check(Load(new { ImagePath = path })[0].ImagePath is var p && (p.Length == 0 || p.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.Ordinal)), $"project: nor does an odd one lead out ({path})");

        var id = Guid.NewGuid();
        var layers = Load(null, new { Id = id, Name = (string?)null, ImagePath = (string?)null, Opacity = "NaN", TileSize = 1e30, Origin = new { X = "Infinity", Y = 1, Z = -1e30 }, Kind = 99, PaintValue = new { X = "NaN", Y = 1, Z = 1, W = 1 } }, new { Id = id });
        var l = layers[0];
        Check(layers.Count == 2 && l.Id != layers[1].Id, "project: empty layers go, and no two are the same");
        Check(l.Name == "" && l.ImagePath == "" && l.Kind == LayerKind.Color, "project: missing texts and unknown kinds become normal ones");
        Check(l.Opacity == 1f && l.TileSize <= 10_000f && l.Origin == new Vector3(0, 1, -10_000f) && l.PaintValue is { X: 0f, Y: 1f }, "project: impossible numbers never reach the painting");
        var good = new Layer { Name = "ok", Opacity = 0.4f, Rotation = 270, WorldSize = new Vector2(0.3f, 0.1f), Tint = new Vector4(0.1f, 0.2f, 0.3f, 1), PatternId = "drops", Tall = true };
        var json = JsonConvert.SerializeObject(good);
        LayerCheck.Repair(good);
        Check(JsonConvert.SerializeObject(good) == json, "project: a normal layer is not touched");

        foreach (var game in new[] { "chara/human/c0101/obj/body/b0001/texture/a_base.tex", "chara/bunny/x.mtrl", "chara/a.mdl" })
            Check(ModFolder.FileFor(mod, game) == Path.Combine(mod, game.Replace('/', Path.DirectorySeparatorChar)), $"save: a texture goes to its place in the mod ({game})");
        foreach (var game in new[] { "../../other mod/a.tex", @"..\a.tex", "/etc/a.tex", @"C:\Windows\a.tex", @"\\evil.example\share\a.tex", "chara/run.exe", "skinstudio/project.json", "a.tex:b.tex", "" })
            Check(Refused(() => ModFolder.FileFor(mod, game)), $"save: nothing is written anywhere else ({game})");
        Check(ModFolder.CleanName("NUL") == "_NUL" && ModFolder.CleanName("..") == ModFolder.DefaultName, "save: names Windows keeps for devices are changed");
    });

    public static void RunReaders()
    {
        var pos = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
        var uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1) };
        var nrm = Enumerable.Repeat(Vector3.UnitZ, 3).ToArray();
        byte[] Mdl(Vector3[] p, Vector2[] u) => Builders.Mdl(p, nrm, u, new ushort[] { 0, 1, 2 }, "/mt_a.mtrl");
        var mdl = Mdl(pos, uv);
        var odd = MdlReader.Read(Mdl(new[] { new Vector3(float.NaN, 1e30f, 0), pos[1], pos[2] }, new[] { new Vector2(1e6f, 0), uv[1], uv[2] })).Meshes[0];
        Check(odd.Positions[0] is { X: 0f, Y: <= 1000f } && odd.Uvs[0].X <= 64f && odd.Positions[1] == pos[1], "model: positions that are not a number, or too far away, are brought back");

        var tex = TexWriter.ToBytes(Builders.Solid(8, 8, 1, 2, 3));
        var big = tex.ToArray();
        BitConverter.GetBytes((ushort)16384).CopyTo(big, 8);
        BitConverter.GetBytes((ushort)16384).CopyTo(big, 10);
        Check(Refused(() => TexReader.Read(big)) && Cheap(() => TexReader.Read(big), 1), "texture: a size without data behind it takes no memory");

        // One declared as 10000×10000 in a few bytes, thousands of times.
        var samples = new MemoryStream();
        for (var i = 0; i < 20_000; i++)
        {
            samples.Write(new byte[] { 0, 0, 0, 68 });
            samples.Write(new byte[47]);
            samples.Write(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x27, 0x10, 0, 0, 0x27, 0x10, 0, 8, 1, 0, 0 });
        }
        byte[] Section(int length) => new byte[] { 0, 6, 0, 1 }.Concat("8BIMsamp"u8.ToArray()).Concat(BitConverter.GetBytes(length).Reverse()).ToArray();
        var abr = Section((int)samples.Length).Concat(samples.ToArray()).ToArray();
        Check(Cheap(() => BrushImport.Abr(abr, "x")), "brushes: sizes the file can't hold take no time or memory");
        foreach (var length in new[] { -1, -12, -16, int.MinValue, int.MaxValue })
            Check(Cheap(() => BrushImport.Abr(Section(length).Concat(new byte[64]).ToArray(), "x")), $"brushes: a section of {length} bytes ends");
        Check(Cheap(() => BrushImport.Abr(new byte[] { 0, 1, 0xFF, 0xFF, 0, 2, 0xFF, 0xFF, 0xFF, 0xFA }.Concat(new byte[64]).ToArray(), "x")), "brushes: so does an old file that points to itself");

        // Thirty lists, each with sixteen times the next one: 16^30 values in under a kilobyte.
        var plist = new MemoryStream();
        plist.Write("bplist00"u8);
        var offsets = new List<int>();
        for (var i = 0; i < 30; i++)
        {
            offsets.Add((int)plist.Position);
            plist.Write(new byte[] { 0xAF, 0x10, 16 });
            plist.Write(Enumerable.Repeat((byte)(i + 1), 16).ToArray());
        }
        offsets.Add((int)plist.Position);
        plist.WriteByte(0x09);
        var table = (int)plist.Position;
        foreach (var o in offsets)
            plist.Write(new[] { (byte)(o >> 8), (byte)o });
        plist.Write(new byte[] { 0, 0, 0, 0, 0, 0, 2, 1, 0, 0, 0, 0, 0, 0, 0, 31, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)(table >> 8), (byte)table });
        Check(Refused(() => BinaryPlist.Read(plist.ToArray())) && Cheap(() => BinaryPlist.Read(plist.ToArray()), 2048, 10), "brushes: settings that refer to themselves without end are given up");

        // Damaged copies of good files: an error is fine, hanging or asking for all the memory is not.
        var random = new Random(20250101);
        var set = Convert.FromBase64String(BrushTests.ProcreateArchive);
        var good = new (string Name, byte[] Data, Action<byte[]> Read)[]
        {
            ("model", mdl, d => MdlReader.Read(d)),
            ("texture", tex, d => TexReader.Read(d)),
            ("material", Builders.Mtrl("skin.shpk", ("chara/a.tex", 0x115306BE, false)), d => { MtrlReader.Read(d); MtrlEditor.Keys(d); MtrlEditor.Constants(d); }),
            ("Photoshop brushes", BrushTests.Abr6(new[] { (30, 20, false), (40, 30, true) }), d => BrushImport.Abr(d, "x")),
            ("Procreate settings", set, d => BinaryPlist.KeyedRoot(d)),
            ("mask", LayerMask.For(64, 64).ToBytes(), d => LayerMask.FromBytes(d)),
        };
        foreach (var (name, data, read) in good)
        {
            var slow = 0;
            var watch = Stopwatch.StartNew();
            var tries = 0;
            for (; tries < 3000 && watch.Elapsed.TotalSeconds < 5; tries++)
            {
                var d = data.ToArray();
                for (var n = random.Next(1, 6); n > 0; n--)
                    d[random.Next(d.Length)] = random.Next(3) switch { 0 => 0xFF, 1 => 0x7F, _ => (byte)random.Next(256) };
                if (random.Next(4) == 0)
                    d = d[..random.Next(d.Length)];
                if (!Cheap(() => read(d), 512, 3))
                    slow++;
            }
            Check(slow == 0, $"damaged files: {name}, {tries} of them in {watch.Elapsed.TotalSeconds:F1} s");
        }
    }

    public static void RunArchives() => In(root =>
    {
        var budget = new UnpackBudget(100);
        Check(budget.ReadAll(new MemoryStream(new byte[60]), 80).Length == 60 && Refused(() => budget.ReadAll(new MemoryStream(new byte[60]), 80)), "archives: all the files count together");
        Check(Refused(() => new UnpackBudget(1000).ReadAll(new MemoryStream(new byte[90]), 80)), "archives: and each has its own limit");

        // 40 MB of zeros take 40 KB; a few of them, one inside the other, would be anything.
        byte[] Zip(params (string Name, byte[] Data)[] files)
        {
            var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var (name, data) in files)
                    using (var s = zip.CreateEntry(name).Open())
                        s.Write(data);
            return ms.ToArray();
        }
        var bomb = Zip(Enumerable.Range(0, 4).Select(i => ($"{i}.png", new byte[40 << 20])).ToArray());
        var problems = new List<BrushProblem>();
        var tips = BrushImport.FromFile("bomb.zip", bomb, _ => Task.FromResult(Builders.Solid(1, 1, 0, 0, 0)), problems, budget: new UnpackBudget(100 << 20)).Result;
        Check(tips.Count == 0 && problems is [{ Kind: BrushProblemKind.Archive }], "archives: one that unpacks to far more than its size is given up, and told");

        // The offset in the list leads out of the pack, or to a file that says it takes 4 GB.
        var file = Path.Combine(root, "t.ttmp2");
        var data = new byte[256];
        BitConverter.GetBytes(24u).CopyTo(data, 0);
        BitConverter.GetBytes(2u).CopyTo(data, 4);
        BitConverter.GetBytes(uint.MaxValue).CopyTo(data, 8);
        string Mod(long at) => $"{{\"FullPath\":\"chara/human/c0101/a.tex\",\"ModOffset\":{at},\"ModSize\":1}}";
        File.WriteAllBytes(file, Zip(("TTMPL.mpl", Encoding.UTF8.GetBytes($"{{\"SimpleModsList\":[{Mod(0)},{Mod(9999999)},{Mod(long.MaxValue)}]}}")), ("TTMPD.mpd", data)));
        using var pack = ModPack.Open(new[] { file });
        Check(pack.Files.Count == 3 && pack.Files.All(f => Refused(() => f.Read()) && Cheap(() => f.Read(), 8)), "archives: a TexTools pack can't ask for memory it has no data for");
    });
}
