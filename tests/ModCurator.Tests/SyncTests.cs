using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Data;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>What you share with sync plugins: texture memory, triangles and the mod each file belongs to.</summary>
public static class SyncTests
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "mc-sync-" + Guid.NewGuid().ToString("N"));
        try
        {
            var mod = Path.Combine(root, "Heavy Mod", "chara");
            Directory.CreateDirectory(mod);
            var tex = Path.Combine(mod, "a.tex");
            File.WriteAllBytes(tex, new byte[80 + 4096]);
            var mdl = Path.Combine(mod, "a.mdl");
            var header = new byte[0x100];
            BitConverter.GetBytes(600u).CopyTo(header, 0x34); // LOD0 index buffer: 600 bytes = 300 indices = 100 triangles
            File.WriteAllBytes(mdl, header);

            Check(SyncFiles.TextureVram(new FileInfo(tex)) == 4096, "texture memory is the data without the 80-byte header");
            Check(SyncFiles.ModelTriangles(mdl) == 100, "triangles come from the LOD0 index buffer size");

            var r = SyncFiles.Measure(new[] { tex, mdl, "chara/human/c0101/obj/body/b0001/model/c0101b0001_top.mdl" }, root,
                                      new Dictionary<string, string> { ["Heavy Mod"] = "Heavy" });
            Check(r.Mods.Count == 1 && r.Mods[0].Name == "Heavy", "files are grouped by the mod folder they live in");
            Check(r.Vram == 4096 && r.Triangles == 100 && r.Files == 2, "totals add up the mod's files");
            Check(r.Vanilla == 1, "game files without mods are counted apart");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (Exception) { }
        }
    }
}
