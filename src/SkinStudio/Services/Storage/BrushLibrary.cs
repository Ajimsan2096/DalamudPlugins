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

/// <summary>
/// The picture brushes the user imported (<see cref="BrushImport"/>), kept in the plugin's folder: their settings
/// in brushes/index.json and each tip's picture in brushes/&lt;id&gt;.tip (width, height and alpha, deflated). Brush
/// files are never copied into the plugin or its repository: each user brings their own.
/// </summary>
internal sealed class BrushLibrary : IDisposable
{
    private const int ThumbSide = 64;

    private readonly string folder;
    private readonly Dictionary<string, IDalamudTextureWrap> thumbs = new();
    private List<BrushStamp> tips = new();

    /// <summary>The imported tips, in the order they were imported (a new list after each change).</summary>
    public IReadOnlyList<BrushStamp> Tips => tips;

    /// <summary>An import is running.</summary>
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
            foreach (var t in list)
                ReadTip(t);
            tips = list.Where(t => t.Loaded).ToList();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Skin Studio: could not read the brush library");
        }
    }

    /// <summary>Writes the settings of every tip (after a change of settings, a rename or a removal).</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(folder);
            var tmp = IndexPath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(tips, Formatting.Indented));
            File.Move(tmp, IndexPath, true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Skin Studio: could not save the brush library");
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

    /// <summary>
    /// Imports brush files (pictures, .abr, .brushset/.brush, .sut, .zip). The tips found are added and saved;
    /// returns them and what was left out.
    /// </summary>
    public async Task<(List<BrushStamp> Added, List<BrushProblem> Problems)> Import(IReadOnlyList<string> files)
    {
        Importing = true;
        try
        {
            var problems = new List<BrushProblem>();
            var added = await Task.Run(async () =>
            {
                var found = new List<BrushStamp>();
                foreach (var f in files)
                {
                    try
                    {
                        found.AddRange(await BrushImport.FromFile(f, await File.ReadAllBytesAsync(f), Decode, problems));
                    }
                    catch (Exception ex)
                    {
                        problems.Add(new BrushProblem(BrushProblemKind.Unreadable, Path.GetFileName(f), ex.Message));
                    }
                }
                foreach (var t in found)
                    WriteTip(t);
                return found;
            });
            tips = tips.Concat(added).ToList();
            Save();
            return (added, problems);
        }
        finally
        {
            Importing = false;
        }
    }

    private static async Task<RgbaImage> Decode(byte[] bytes)
    {
        using var wrap = await Plugin.TextureProvider.CreateFromImageAsync(bytes, "SkinStudio brush");
        var (spec, raw) = await Plugin.TextureReadback.GetRawImageAsync(wrap, new TextureModificationArgs { DxgiFormat = 28 });
        var px = new byte[spec.Width * spec.Height * 4];
        for (var y = 0; y < spec.Height; y++)
            Buffer.BlockCopy(raw, y * spec.Pitch, px, y * spec.Width * 4, spec.Width * 4);
        return new RgbaImage { Width = spec.Width, Height = spec.Height, Pixels = px };
    }

    public void Remove(BrushStamp t)
    {
        tips = tips.Where(x => x != t).ToList();
        if (thumbs.Remove(t.Id, out var wrap))
            wrap.Dispose();
        try
        {
            File.Delete(TipPath(t.Id));
        }
        catch
        {
            // A file left behind does no harm.
        }
        Save();
    }

    /// <summary>A copy of a tip with its own settings (the same picture, saved again).</summary>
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

    /// <summary>A small white-on-transparent picture of the tip for the window (made once).</summary>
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

    /// <summary>The tip fitted in a square of <paramref name="side"/> pixels (white, its alpha the tip; averaged down).</summary>
    public static byte[] ThumbPixels(BrushStamp t, int side)
    {
        var px = new byte[side * side * 4];
        var scale = MathF.Max(t.Width, t.Height) / (float)side;
        float ox = (side - t.Width / scale) / 2, oy = (side - t.Height / scale) / 2;
        var steps = Math.Clamp((int)MathF.Ceiling(scale), 1, 8);
        for (var y = 0; y < side; y++)
        for (var x = 0; x < side; x++)
        {
            var sum = 0f;
            for (var j = 0; j < steps; j++)
            for (var i = 0; i < steps; i++)
                sum += t.Sample((x - ox + (i + 0.5f) / steps) * scale, (y - oy + (j + 0.5f) / steps) * scale);
            var o = (y * side + x) * 4;
            px[o] = px[o + 1] = px[o + 2] = 255;
            px[o + 3] = (byte)Math.Clamp(sum / (steps * steps) * 255f + 0.5f, 0, 255);
        }
        return px;
    }
}
