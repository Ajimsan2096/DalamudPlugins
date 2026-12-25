using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModCurator.Data;

/// <summary>
/// Measures the files a character uses, as sync plugins see them: size, texture memory and model triangles of every
/// modded file, grouped by mod. Pure file reading, so it can run in the background and in the tests.
/// </summary>
public static class SyncFiles
{
    /// <summary>One mod's part of what you share.</summary>
    public sealed class ModWeight
    {
        public string Dir = string.Empty;
        public string Name = string.Empty;
        public int Files;
        public long Bytes;
        public long Vram;
        public long Triangles;
        /// <summary>The heaviest textures (file name, VRAM) and models (file name, triangles), for the tooltip.</summary>
        public List<(string File, long Value)> BigTextures = new();
        public List<(string File, long Value)> BigModels = new();
    }

    public sealed class Result
    {
        public DateTime When;
        public List<ModWeight> Mods = new();
        public int Files;
        public long Bytes;
        public long Vram;
        public long Triangles;
        /// <summary>Files from outside the mod folder (file swaps to other game files count nothing here).</summary>
        public int Vanilla;
        public string? Error;
    }

    /// <summary>Measures the files (pure file reading; also used by the tests).</summary>
    public static Result Measure(IEnumerable<string> files, string modDir, IReadOnlyDictionary<string, string> modNames)
    {
        var result = new Result { When = DateTime.Now };
        var root = modDir.Length > 0 ? Path.GetFullPath(modDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar : null;
        var byMod = new Dictionary<string, ModWeight>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Path.IsPathRooted(raw) || root == null)
            {
                result.Vanilla++;
                continue;
            }
            string full;
            try
            {
                full = Path.GetFullPath(raw);
            }
            catch (Exception)
            {
                continue;
            }
            if (!SafePath.IsInside(root, full))
            {
                result.Vanilla++;
                continue;
            }
            var rest = full[root.Length..];
            var cut = rest.IndexOfAny(new[] { '\\', '/' });
            var dir = cut > 0 ? rest[..cut] : rest;
            if (!byMod.TryGetValue(dir, out var w))
                byMod[dir] = w = new ModWeight { Dir = dir, Name = modNames.GetValueOrDefault(dir) ?? dir };
            var info = new FileInfo(full);
            if (!info.Exists)
                continue;
            w.Files++;
            w.Bytes += info.Length;
            var ext = info.Extension.ToLowerInvariant();
            if (ext == ".tex")
            {
                var vram = TextureVram(info);
                w.Vram += vram;
                w.BigTextures.Add((info.Name, vram));
            }
            else if (ext == ".mdl")
            {
                var tris = ModelTriangles(full);
                w.Triangles += tris;
                w.BigModels.Add((info.Name, tris));
            }
        }
        foreach (var w in byMod.Values)
        {
            w.BigTextures = w.BigTextures.OrderByDescending(x => x.Value).Take(3).ToList();
            w.BigModels = w.BigModels.OrderByDescending(x => x.Value).Take(3).ToList();
        }
        result.Mods = byMod.Values.OrderByDescending(m => m.Vram).ThenByDescending(m => m.Triangles).ToList();
        result.Files = result.Mods.Sum(m => m.Files);
        result.Bytes = result.Mods.Sum(m => m.Bytes);
        result.Vram = result.Mods.Sum(m => m.Vram);
        result.Triangles = result.Mods.Sum(m => m.Triangles);
        return result;
    }

    /// <summary>Texture memory of a .tex: its data without the 80-byte header (the data is what goes to the GPU).</summary>
    public static long TextureVram(FileInfo tex) => Math.Max(0, tex.Length - 80);

    /// <summary>
    /// Triangles of the most detailed level of a model: its index buffer (16-bit indices, three per triangle). The size
    /// is in the file header: version, stack size, runtime size, two ushorts, then vertex offsets[3], index offsets[3],
    /// vertex buffer sizes[3] and index buffer sizes[3] (all uint).
    /// </summary>
    public static long ModelTriangles(string mdl)
    {
        try
        {
            using var f = File.OpenRead(mdl);
            Span<byte> header = stackalloc byte[0x40];
            if (f.Read(header) < 0x38)
                return 0;
            var indexBytes = BitConverter.ToUInt32(header[0x34..0x38]);
            return indexBytes / 6;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
