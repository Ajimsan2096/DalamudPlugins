using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DalamudPlugins.Shared.Security;
using DalamudPlugins.Shared.Textures;
using ModCurator.Data;
using ModCurator.Fixes;
using Newtonsoft.Json;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Mods are other people's files: nothing in their json may make Mod Curator look outside the mod's folder.</summary>
public static class SecurityTests
{
    public static void Run()
    {
        Paths();
        var root = Path.Combine(Path.GetTempPath(), "mc-security-" + Guid.NewGuid().ToString("N"));
        try
        {
            Files(root);
            HostileMod(root);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
        Dds();
    }

    private static void Paths()
    {
        var root = Path.Combine(Path.GetTempPath(), "mods", "Some Mod");
        foreach (var good in new[] { "files/a.tex", @"files\sub folder\a.tex", "a.tex", "./a.tex", "Überschrift (v1.2)/日本.tex", "..a/b..tex", "auxiliary/console.tex" })
            Check(SafePath.Resolve(root, good) is { } full && SafePath.IsInside(root, full), $"inside the mod: {good}");
        foreach (var bad in new[]
                 {
                     "../a.tex", @"..\..\a.tex", "files/../../a.tex", @"\\server\share\a.tex", "//server/share/a.tex", "/etc/passwd", @"\Windows\a.tex",
                     @"C:\Windows\a.tex", "C:a.tex", "a.tex:stream", @"\\?\C:\a.tex", @"\\.\pipe\x", "file://server/a", "nul", "files/CON.tex", "com1", "a/... /b",
                     ".. /a.tex", "a\0b", "a\nb", "a*b", "", " ", null, new string('a', 2000),
                 })
            Check(SafePath.Resolve(root, bad) == null, $"refused: {bad?.Replace("\0", "\\0").Replace("\n", "\\n")[..Math.Min(40, bad.Length)] ?? "null"}");
        Check(SafePath.Resolve(null, "a.tex") == null && SafePath.Resolve("", "a.tex") == null, "no folder, no path");
        Check(!SafePath.IsInside(root, root) && !SafePath.IsInside(root, root + "2/a") && !SafePath.IsInside(root, Path.Combine(root, "..", "x")), "the folder itself, or a similar name, is not inside");
        Check(SafePath.IsNetworkOrDevice(@"\\server\x") && SafePath.IsNetworkOrDevice("//server/x") && !SafePath.IsNetworkOrDevice("/home/x") && !SafePath.IsNetworkOrDevice(@"C:\x"), "network paths are recognised");
        Check(SafePath.IsName("abc.json") && !SafePath.IsName("a/b") && !SafePath.IsName("..") && !SafePath.IsName("."), "names of one file");
    }

    private static void Files(string root)
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "settings.json");
        AtomicFile.WriteAllText(file, "first");
        AtomicFile.WriteAllText(file, "second ñ");
        Check(File.ReadAllText(file) == "second ñ" && File.ReadAllBytes(file)[0] == (byte)'s', "a file is replaced as a whole, without a byte order mark");
        try
        {
            AtomicFile.Write(file, s =>
            {
                s.WriteByte(1);
                throw new IOException("disk full");
            });
        }
        catch (IOException)
        {
        }
        Check(File.ReadAllText(file) == "second ñ" && Directory.GetFiles(root).Length == 1, "a failure half way leaves the old file and nothing else");
    }

    private static ModFiles Read(string root, Dictionary<string, string> files)
    {
        var mod = Path.Combine(root, "Mod");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "meta.json"), "{\"Name\":\"Mod\"}");
        File.WriteAllText(Path.Combine(mod, "default_mod.json"), JsonConvert.SerializeObject(new { Files = files }));
        return new DiskReader().ReadMod(root, "Mod");
    }

    private static void HostileMod(string root)
    {
        const string game = "chara/human/c0101/obj/hair/h0001/texture/";
        var secret = Path.Combine(root, "secret_s.tex");
        foreach (var outside in new[] { "../secret_s.tex", @"..\secret_s.tex", secret, "x/../../secret_s.tex" })
        {
            string Hash(string? content)
            {
                if (content == null)
                    File.Delete(secret);
                else
                    File.WriteAllText(secret, content);
                var files = Read(root, new() { [game + "c0101h0001_s.tex"] = outside });
                DiskReader.ComputeContentHash(root, "Mod", files);
                Check(HairPairs.Find(root, new ModEntry { Dir = "Mod", Name = "Mod", Files = files }).Count == 0, $"no hair fix outside the mod: {outside}");
                return files.Fingerprint + files.ContentHash;
            }

            Check(Hash("one") == Hash("another, longer") && Hash("one") == Hash(null), $"a file outside the mod is not even looked at: {outside}");
        }

        // The same with a file of its own does work.
        File.WriteAllText(Path.Combine(root, "Mod", "own_s.tex"), "hair");
        var own = Read(root, new() { [game + "c0101h0001_s.tex"] = "own_s.tex" });
        var entry = new ModEntry { Dir = "Mod", Name = "Mod", Files = own };
        Check(HairPairs.Find(root, entry).Count == 1, "the mod's own files are still found");
        Check(HairPairs.Full(root, "../elsewhere", "a.tex") == null, "nor may the mod's name lead outside");
        DiskReader.ComputeContentHash(root, "Mod", own);
        var before = own.ContentHash;
        File.WriteAllText(Path.Combine(root, "Mod", "own_s.tex"), "other");
        var again = Read(root, new() { [game + "c0101h0001_s.tex"] = "own_s.tex" });
        DiskReader.ComputeContentHash(root, "Mod", again);
        Check(before != again.ContentHash, "and their contents still count");
        Check(!DiskReader.Describe(root, "Mod").Contains(root), "the report names the mod's folder, not where it is on the PC");
    }

    private static void Dds()
    {
        byte[] Header(int width, int height, bool dx10, int length)
        {
            var b = new byte[length];
            BitConverter.GetBytes(0x20534444).CopyTo(b, 0);
            BitConverter.GetBytes(height).CopyTo(b, 12);
            BitConverter.GetBytes(width).CopyTo(b, 16);
            if (dx10)
                BitConverter.GetBytes(0x30315844).CopyTo(b, 84);
            BitConverter.GetBytes(32).CopyTo(b, 88);
            return b;
        }

        foreach (var (w, h, dx10, length) in new[] { (-1, 1, false, 200), (0, 0, false, 200), (int.MaxValue, 2, false, 200), (65536, 65536, false, 200), (16384, 16384, false, 200), (1, 1, true, 130) })
        {
            var refused = false;
            try
            {
                HairMath.ReadDds(Header(w, h, dx10, length));
            }
            catch (InvalidDataException)
            {
                refused = true;
            }
            Check(refused, $"impossible .dds refused: {w}x{h}");
        }
        Check(HairMath.ReadDds(Header(2, 2, false, 144)) is RgbaImage { Width: 2, Height: 2 }, "a normal one is read");
    }
}
