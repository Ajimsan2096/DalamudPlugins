using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

public sealed class FaceSplit
{
    public const string TextureRoot = "chara/bodystudio/face/";

    private static readonly Regex FaceId = new(@"/(c\d{4}f\d{4})_fac\.mdl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public required string ModelGamePath { get; init; }
    public required string ModelSource { get; init; }
    public required byte[] Model { get; init; }
    public required Dictionary<string, SkinMaterial> Materials { get; init; }
    public required Dictionary<string, RgbaImage> Textures { get; init; }
    public required string Key { get; init; }
    public string? SharedKey { get; init; }

    public static bool IsSplit(string groupKey) => groupKey.Contains(TextureRoot, StringComparison.OrdinalIgnoreCase);

    public static FaceSplit? Prepare(IGameFiles files, List<string>? details, out string? problem, bool make = true)
    {
        problem = null;
        if (BodyLoader.FaceModelPath(files) is not { } modelGame)
            return null;
        try
        {
            var split = Prepare(files, modelGame, make);
            details?.Add(split == null ? "Face sides: nothing to split"
                         : split.SharedKey == null ? "Face sides: already split by Body Studio"
                         : $"Face sides: split ({string.Join(", ", split.Textures.Select(t => $"{t.Key} {t.Value.Width}×{t.Value.Height}"))})");
            return split;
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            details?.Add($"Face sides: {ex.Message}");
            return null;
        }
    }

    private static FaceSplit? Prepare(IGameFiles files, string modelGame, bool make)
    {
        var modelSource = BodyLoader.Source(files, modelGame);
        if (files.Read(modelSource) is not { } bytes)
            return null;
        var mdl = MdlReader.Read(bytes);

        var found = new List<(int Index, string Path, string Source, MtrlData Data, string Key)>();
        for (var i = 0; i < mdl.MaterialNames.Length; i++)
        {
            if (BodyLoader.MaterialPath(files, mdl.MaterialNames[i]) is not { } path)
                continue;
            var source = BodyLoader.Source(files, path);
            if (files.Read(source) is not { } data || MtrlReader.Read(data) is not { IsSkin: true } mtrl)
                continue;
            found.Add((i, path, source, mtrl, KeyOf(mtrl, t => t)));
        }
        var main = found.Where(f => !BodyLoader.IsMouth(f.Key)).GroupBy(f => f.Key)
                        .OrderByDescending(g => g.Sum(f => mdl.Meshes.Where(m => m.MaterialIndex == f.Index).Sum(m => m.Indices.Length)))
                        .FirstOrDefault()?.ToList();
        if (main == null)
            return null;

        RgbaImage Texture(string path) =>
            TexReader.Read(files.Read(BodyLoader.Source(files, path)) ?? throw new InvalidDataException($"texture not found: {path}"));

        var sharedKey = main[0].Key;
        var used = main.SelectMany(f => f.Data.Textures).Select(t => t.GamePath).Distinct(StringComparer.OrdinalIgnoreCase)
                       .Where(p => !p.StartsWith("chara/common/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (IsSplit(sharedKey))
            return new FaceSplit
            {
                ModelGamePath = modelGame, ModelSource = modelSource, Model = bytes, Key = sharedKey,
                Materials = main.ToDictionary(f => f.Path, f => new SkinMaterial(f.Path, f.Source, f.Data.Raw), StringComparer.OrdinalIgnoreCase),
                Textures = used.ToDictionary(p => p, Texture, StringComparer.OrdinalIgnoreCase),
            };

        if (!make)
            return null;
        var materials = main.Select(f => f.Index).ToHashSet();
        var surfaces = mdl.Meshes.Where(m => materials.Contains(m.MaterialIndex))
                          .Select(m => new BakeSurface { Positions = m.Positions, Normals = m.Normals, Uvs = m.Uvs, Indices = m.Indices }).ToList();
        if (MirrorMap.Build(surfaces) is not { SidesShareTexture: true })
            return null;

        var model = MdlSideSplitter.Split(bytes, materials);
        Verify(mdl, MdlReader.Read(model), materials);
        var face = FaceId.Match(modelGame).Groups[1].Value.ToLowerInvariant();
        var paths = used.ToDictionary(p => p, p => PathFor(face, p), StringComparer.OrdinalIgnoreCase);
        return new FaceSplit
        {
            ModelGamePath = modelGame, ModelSource = modelSource, Model = model, SharedKey = sharedKey,
            Key = KeyOf(main[0].Data, p => paths.GetValueOrDefault(p, p)),
            Materials = main.ToDictionary(f => f.Path, f => new SkinMaterial(f.Path, f.Source, MaterialFor(f.Data.Raw, paths)), StringComparer.OrdinalIgnoreCase),
            Textures = paths.ToDictionary(p => p.Value, p => FaceSides.TwiceSideBySide(Texture(p.Key)), StringComparer.OrdinalIgnoreCase),
        };
    }

    private static string KeyOf(MtrlData m, Func<string, string> path)
    {
        string Of(TextureRole role) => m.Textures.FirstOrDefault(t => t.Role == role) is { } t ? path(t.GamePath) : string.Empty;
        return $"{Of(TextureRole.Diffuse)}|{Of(TextureRole.Normal)}".ToLowerInvariant();
    }

    private static string PathFor(string face, string path)
    {
        var hash = 2166136261u;
        foreach (var c in path.ToLowerInvariant())
            hash = (hash ^ c) * 16777619u;
        var name = Regex.Replace(Path.GetFileNameWithoutExtension(path).ToLowerInvariant(), "[^a-z0-9_-]", "_").Trim('-');
        return $"{TextureRoot}{face}/{name[..Math.Min(name.Length, 40)]}_{hash:x8}.tex";
    }

    private static byte[] MaterialFor(byte[] data, IReadOnlyDictionary<string, string> paths)
    {
        var scale = MtrlEditor.Constants(data).FirstOrDefault(c => c.Id == SkinFinish.TileScale).Values;
        if (scale is { Length: 2 })
            data = MtrlEditor.WithConstants(data, new Dictionary<uint, float[]?> { [SkinFinish.TileScale] = new[] { scale[0] * 2, scale[1] } });
        return MtrlEditor.WithTextures(data, paths);
    }

    private static void Verify(MdlData before, MdlData after, IReadOnlySet<int> materials)
    {
        var ok = before.Meshes.Count == after.Meshes.Count;
        for (var m = 0; ok && m < before.Meshes.Count; m++)
        {
            MdlMesh a = before.Meshes[m], b = after.Meshes[m];
            ok = a.Indices.Length == b.Indices.Length;
            for (var i = 0; ok && i < a.Indices.Length; i++)
            {
                int x = a.Indices[i], y = b.Indices[i];
                ok = a.Positions[x] == b.Positions[y] && a.Normals[x] == b.Normals[y] && a.Uvs[x].Y == b.Uvs[y].Y;
                if (!materials.Contains(a.MaterialIndex))
                    ok &= a.Uvs[x] == b.Uvs[y];
            }
        }
        if (!ok)
            throw new InvalidDataException("this face model can't be split: the result does not match the original");
    }

    public IGameFiles Over(IGameFiles files) => SharedKey == null ? files : new SplitFiles(files, this);

    private sealed class SplitFiles : IGameFiles
    {
        private readonly IGameFiles inner;
        private readonly FaceSplit split;
        private readonly Dictionary<string, byte[]> replaced = new(StringComparer.OrdinalIgnoreCase);

        public SplitFiles(IGameFiles inner, FaceSplit split)
        {
            this.inner = inner;
            this.split = split;
            replaced[split.ModelSource] = split.Model;
            foreach (var m in split.Materials.Values)
                replaced[m.Source] = m.Data;
        }

        public IReadOnlyDictionary<string, string> Loaded => inner.Loaded;
        public string Resolve(string gamePath) => split.Textures.ContainsKey(gamePath) ? gamePath : inner.Resolve(gamePath);
        public byte[]? Read(string source) => replaced.TryGetValue(source, out var data) ? data : inner.Read(source);
        public RgbaImage? Picture(string source) => split.Textures.GetValueOrDefault(source) ?? inner.Picture(source);
    }

    public FaceFiles? Complete(IEnumerable<string> paintedTextures, IEnumerable<string> paintedMaterials)
    {
        var textures = paintedTextures.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var materials = paintedMaterials.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!textures.Overlaps(Textures.Keys) && !materials.Overlaps(Materials.Keys))
            return null;
        return new FaceFiles(ModelGamePath, Model,
                             Materials.Where(m => !materials.Contains(m.Key)).ToDictionary(m => m.Key, m => m.Value.Data),
                             Textures.Where(t => !textures.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value));
    }
}

public sealed record FaceFiles(string ModelGamePath, byte[] Model, Dictionary<string, byte[]> Materials, Dictionary<string, RgbaImage> Textures);
