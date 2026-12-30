using System;
using System.Collections.Generic;
using System.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>
/// The game's own face shape in place of the one a sculpt mod gives, only to look at and paint on. Everything else keeps
/// the character's files: <see cref="FaceSplit"/> is made from the mod's model, so what is shown in game and saved has the sculpt.
/// </summary>
public static class PlainFace
{
    /// <summary>The files with the game's face model in them, or null: no mod changes the model, or (with a problem) it can't be shown.</summary>
    public static IGameFiles? Over(IGameFiles files, FaceSplit? split, List<string>? details, out string? problem)
    {
        problem = null;
        if (BodyLoader.FaceModelPath(files) is not { } modelGame)
            return null;
        var source = BodyLoader.Source(files, modelGame);
        if (string.Equals(source, modelGame, StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            if (files.Read(modelGame) is not { } bytes || files.Read(source) is not { } modded)
                throw new InvalidOperationException("a face model could not be read");
            var game = MdlReader.Read(bytes);
            var own = SkinMaterials(files, game);
            var missing = SkinMaterials(files, MdlReader.Read(modded)).Values.Except(own.Values, StringComparer.OrdinalIgnoreCase).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException($"the game's face does not use {string.Join(", ", missing.Select(m => System.IO.Path.GetFileName(m)))}");
            if (split != null)
            {
                var sides = own.Where(m => split.Materials.ContainsKey(m.Value)).Select(m => m.Key).ToHashSet();
                var surfaces = game.Meshes.Where(m => sides.Contains(m.MaterialIndex))
                                   .Select(m => new BakeSurface { Positions = m.Positions, Normals = m.Normals, Uvs = m.Uvs, Indices = m.Indices }).ToList();
                if (MirrorMap.Build(surfaces) is not { SidesShareTexture: true })
                    throw new InvalidOperationException("the sides of the game's face can't be separated");
                bytes = MdlSideSplitter.Split(bytes, sides);
            }
            details?.Add($"Face shape: the game's own instead of {source}");
            return new Files(split?.Over(files) ?? files, source, bytes);
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            details?.Add($"Face shape: the game's own can't be shown: {ex.Message}");
            return null;
        }
    }

    private static Dictionary<int, string> SkinMaterials(IGameFiles files, MdlData mdl)
    {
        var found = new Dictionary<int, string>();
        foreach (var i in mdl.Meshes.Select(m => m.MaterialIndex).Distinct().Where(i => i < mdl.MaterialNames.Length))
            if (BodyLoader.MaterialPath(files, mdl.MaterialNames[i]) is { } path && files.Read(BodyLoader.Source(files, path)) is { } data && MtrlReader.Read(data).IsSkin)
                found[i] = path;
        return found;
    }

    private sealed class Files : IGameFiles
    {
        private readonly IGameFiles inner;
        private readonly string source;
        private readonly byte[] model;

        public Files(IGameFiles inner, string source, byte[] model) => (this.inner, this.source, this.model) = (inner, source, model);

        public IReadOnlyDictionary<string, string> Loaded => inner.Loaded;
        public string Resolve(string gamePath) => inner.Resolve(gamePath);
        public byte[]? Read(string file) => string.Equals(file, source, StringComparison.OrdinalIgnoreCase) ? model : inner.Read(file);
        public RgbaImage? Picture(string file) => inner.Picture(file);
    }
}
