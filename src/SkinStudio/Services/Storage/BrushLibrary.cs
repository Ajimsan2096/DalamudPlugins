using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;
using SkinStudio.Core;

namespace SkinStudio.Services;

internal sealed class BrushLibrary : IDisposable
{
    private const int ThumbSide = 64;

    private readonly string folder;
    private readonly Dictionary<string, IDalamudTextureWrap> thumbs = new();
    private List<BrushStamp> tips = new();

    public IReadOnlyList<BrushStamp> Tips => tips;

    public bool Importing { get; private set; }

    public BrushLibrary(string folder)
    {
        this.folder = folder;
        Load();
    }

    public void Dispose()
    {
        foreach (var t in thumbs.Values)
            t.Dispose();
        thumbs.Clear();
    }

    public BrushStamp? Find(string id) => id.Length == 0 ? null : tips.FirstOrDefault(t => t.Id == id);

    private string IndexPath => Path.Combine(folder, "index.json");
    private string TipPath(string id) => Path.Combine(folder, id + ".tip");

    private void Load()
    {
        try
        {
            if (!File.Exists(IndexPath))
                return;
            var list = JsonConvert.DeserializeObject<List<BrushStamp>>(File.ReadAllText(IndexPath)) ?? new();
            // The id is the name of the brush's own file.
            list.RemoveAll(t => t == null || !SafePath.IsName(t.Id));
            foreach (var t in list)
            {
                ReadTip(t);
                if (t.Pack.Length == 0)
                    t.Pack = BrushImport.PackName(Path.GetFileNameWithoutExtension(t.Source));
                if (t.Hash.Length == 0 && t.Loaded)
                    t.Hash = BrushStamp.HashOf(t.Width, t.Height, t.Alpha);
            }
            tips = list.Where(t => t.Loaded).ToList();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Body Studio: could not read the brush library");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(folder);
            AtomicFile.WriteAllText(IndexPath, JsonConvert.SerializeObject(tips, Formatting.Indented));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Body Studio: could not save the brush library");
        }
    }

    private void WriteTip(BrushStamp t)
    {
        Directory.CreateDirectory(folder);
        using var file = File.Create(TipPath(t.Id));
        using var z = new DeflateStream(file, CompressionLevel.Optimal);
        using var w = new BinaryWriter(z);
        w.Write(t.Width);
        w.Write(t.Height);
        w.Write(t.Alpha);
    }

    private void ReadTip(BrushStamp t)
    {
        var path = TipPath(t.Id);
        if (!File.Exists(path))
            return;
        using var file = File.OpenRead(path);
        using var z = new DeflateStream(file, CompressionMode.Decompress);
        using var r = new BinaryReader(z);
        int w = r.ReadInt32(), h = r.ReadInt32();
        if (w <= 0 || h <= 0 || w > BrushStamp.MaxSide || h > BrushStamp.MaxSide)
            return;
        t.Width = w;
        t.Height = h;
        t.Alpha = r.ReadBytes(w * h);
    }

    public List<(string Pack, List<BrushStamp> Tips)> Packs() =>
        tips.GroupBy(t => t.Pack).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).Select(g => (g.Key, g.ToList())).ToList();

    public sealed record ImportResult(List<BrushStamp> Added, int AlreadyThere, List<BrushProblem> Problems);

    public Task<ImportResult> Import(IReadOnlyList<string> files) => Run(files.Select(f => (f, (string?)null)).ToList());

    public Task<ImportResult> ImportFolder(string root)
    {
        var rootName = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
        var files = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 12 })
                             .Where(f => BrushImport.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()) &&
                                         !f.Contains("__MACOSX", StringComparison.Ordinal) && !Path.GetFileName(f).StartsWith("._", StringComparison.Ordinal))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                             .Select(f =>
                             {
                                 var rel = Path.GetRelativePath(root, f);
                                 var first = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                                 if (first != rel)
                                     return (f, (string?)first);
                                 var ext = Path.GetExtension(f).ToLowerInvariant();
                                 return (f, ext is ".abr" or ".brushset" || BrushImport.ArchiveExtensions.Contains(ext) ? null : (string?)rootName);
                             })
                             .ToList();
        return Run(files);
    }

    private async Task<ImportResult> Run(List<(string File, string? Pack)> files)
    {
        Importing = true;
        try
        {
            var problems = new List<BrushProblem>();
            var known = tips.Select(t => (t.Pack, t.Hash)).ToHashSet();
            var already = 0;
            var added = await Task.Run(async () =>
            {
                var found = new List<BrushStamp>();
                foreach (var (f, pack) in files)
                {
                    try
                    {
                        foreach (var t in await BrushImport.FromFile(f, await File.ReadAllBytesAsync(f), b => ImageLoader.Decode(b, "SkinStudio brush"), problems, 0, pack))
                        {
                            if (!known.Add((t.Pack, t.Hash)))
                            {
                                already++;
                                continue;
                            }
                            WriteTip(t);
                            found.Add(t);
                        }
                    }
                    catch (Exception ex)
                    {
                        problems.Add(new BrushProblem(BrushProblemKind.Unreadable, Path.GetFileName(f), ex.Message));
                    }
                }
                return found;
            });
            tips = tips.Concat(added).ToList();
            Save();
            return new ImportResult(added, already, problems);
        }
        finally
        {
            Importing = false;
        }
    }

    public void Remove(IEnumerable<BrushStamp> gone)
    {
        var set = gone.ToHashSet();
        if (set.Count == 0)
            return;
        tips = tips.Where(x => !set.Contains(x)).ToList();
        foreach (var t in set)
        {
            if (thumbs.Remove(t.Id, out var wrap))
                wrap.Dispose();
            try
            {
                File.Delete(TipPath(t.Id));
            }
            catch
            {
            }
        }
        Save();
    }

    public void RenamePack(string from, string to)
    {
        to = to.Trim();
        if (to.Length == 0 || to == from)
            return;
        foreach (var t in tips.Where(t => t.Pack == from))
            t.Pack = to;
        tips = tips.ToList();
        Save();
    }

    public BrushStamp Duplicate(BrushStamp t, string name)
    {
        var copy = t.CopySettings();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = name;
        WriteTip(copy);
        var list = tips.ToList();
        list.Insert(Math.Max(0, list.IndexOf(t)) + 1, copy);
        tips = list;
        Save();
        return copy;
    }

    public IDalamudTextureWrap? Thumb(BrushStamp t)
    {
        if (thumbs.TryGetValue(t.Id, out var wrap))
            return wrap;
        if (!t.Loaded)
            return null;
        var px = ThumbPixels(t, ThumbSide);
        wrap = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(ThumbSide, ThumbSide), px, "SkinStudio brush");
        thumbs[t.Id] = wrap;
        return wrap;
    }

    public static byte[] ThumbPixels(BrushStamp t, int side)
    {
        var px = new byte[side * side * 4];
        var scale = MathF.Max(t.Width, t.Height) / (float)side;
        float ox = (side - t.Width / scale) / 2, oy = (side - t.Height / scale) / 2;
        var steps = Math.Clamp((int)MathF.Ceiling(scale), 1, 8);
        var values = new float[side * side];
        var peak = 0f;
        for (var y = 0; y < side; y++)
        for (var x = 0; x < side; x++)
        {
            var sum = 0f;
            for (var j = 0; j < steps; j++)
            for (var i = 0; i < steps; i++)
                sum += t.Sample((x - ox + (i + 0.5f) / steps) * scale, (y - oy + (j + 0.5f) / steps) * scale);
            values[y * side + x] = sum / (steps * steps);
            peak = MathF.Max(peak, values[y * side + x]);
        }
        var gain = peak > 0 ? 1f / peak : 1f;
        for (var i = 0; i < values.Length; i++)
        {
            var v = MathF.Pow(Math.Clamp(values[i] * gain, 0f, 1f), 0.7f);
            px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = 255;
            px[i * 4 + 3] = (byte)(v * 255f + 0.5f);
        }
        return px;
    }
}
