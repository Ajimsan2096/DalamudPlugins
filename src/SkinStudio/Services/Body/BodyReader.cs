using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkinStudio.Body;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

/// <summary>Reads your character's body: the files it uses are listed on the framework thread, then loaded in the background.</summary>
internal static class BodyReader
{
    /// <param name="preview">
    /// The live preview: taken out of the collection while reading (put back by the next painting), and its files are
    /// never read as the skin's own.
    /// </param>
    /// <param name="before">The previous reading, if any: where its textures came from.</param>
    /// <param name="faceWithCustomizePlus">Shape the face like your character's (Customize+), from the skeleton as it is now.</param>
    /// <param name="splitFace">Give each side of the face its own texture, when they share one (<see cref="FaceSplit"/>).</param>
    public static async Task<BodyScan> Read(PenumbraIpc penumbra, LivePreview preview, BodyScan? before, bool faceWithCustomizePlus, bool splitFace)
    {
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in before?.Skins ?? new())
            foreach (var t in new[] { g.Diffuse, g.Normal, g.Mask })
                if (t != null)
                    sources.TryAdd(t.GamePath.ToLowerInvariant(), t.Source);
        var poseDetails = new List<string>();
        var (files, collection, pose, cplus, colors, paintFile) = await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            if (!penumbra.Available)
                throw new InvalidOperationException(Text.T("Penumbra is not loaded.", "Penumbra no está cargado."));
            if (Plugin.ObjectTable.LocalPlayer == null)
                throw new InvalidOperationException(Text.T("Your character is not loaded.", "Tu personaje no está cargado."));
            // The skeleton is read before taking the preview out of the collection, which may redraw your character.
            var pose = faceWithCustomizePlus ? PoseCapture.Capture(poseDetails) : null;
            var (colors, paintFile) = PoseCapture.CaptureLook(poseDetails);
            preview.Suspend();
            var c = penumbra.PlayerCollection() ?? (Guid.Empty, "?");
            return (new GameFiles(penumbra.PlayerResources(), p => Plugin.Framework.RunOnFrameworkThread(() => penumbra.ResolvePlayer(p)).Result,
                                  preview.Owns, sources), c, pose, PoseCapture.CustomizePlusLoaded(), colors, paintFile);
        });
        return await Task.Run(() =>
        {
            var notes = new List<string>();
            var details = new List<string>(poseDetails);
            var look = new List<LookPart>();
            string? splitProblem = null;
            // A saved mod's split face is always known, or saving over it would leave its model out.
            var split = FaceSplit.Prepare(files, details, out splitProblem, splitFace);
            var groups = BodyLoader.Load(split?.Over(files) ?? files, notes, details, pose, look);
            if (split != null && groups.All(g => g.Key != split.Key))
            {
                details.Add($"Face sides: the split face was not read back ({split.Key})");
                splitProblem = "the split face could not be read";
                split = null;
                look.Clear();
                groups = BodyLoader.Load(files, notes, details, pose, look);
            }
            details.AddRange(look.Select(l => $"Look {l.Source} {l.MaterialGamePath} ({l.Material.Shader}{(l.Side != Core.EyeSide.Both ? $", {l.Side}" : "")}): {l.Surfaces.Sum(s => s.Indices.Length / 3)} triangles"));
            // The face paint by its game path, as your collection resolves it without the live preview (which may
            // have replaced it with a painted one); else the file the game named.
            var paintGame = FacePaintSkin.GamePath(paintFile, files.Loaded, colors?.FacePaintId);
            var facePaint = ReadFacePaint(files, paintGame != null ? files.Resolve(paintGame) : paintFile, details, out var paintRaw, out var paintSource);
            var faceKey = MainFace(groups)?.Key;
            colors = CheckLips(groups, colors, details);
            var paintSkin = FacePaintSkinOf(MainFace(groups), paintGame, paintRaw, paintSource, colors, details);
            details.AddRange(groups.Select(g => $"Skin {g.Key}: {string.Join(", ", g.Parts.Select(p => $"{p.Slot} {p.ModelGamePath}"))}"));
            return new BodyScan { Groups = groups, Notes = notes, Details = details, Collection = collection.Item1, CollectionName = collection.Item2,
                                 CustomizePlus = cplus, FaceWithCustomizePlus = faceWithCustomizePlus, Look = look, Colors = colors, FacePaint = facePaint,
                                 MainFaceKey = faceKey, FacePaintSkin = paintSkin, FaceSplit = split, FaceSplitProblem = splitProblem };
        });
    }

    /// <summary>The face's own skin (not the teeth and tongue a face model can also have).</summary>
    private static SkinGroup? MainFace(List<SkinGroup> groups)
    {
        static bool Mouth(SkinGroup g) => BodyLoader.IsMouth(g.Diffuse?.GamePath ?? g.Key);
        var faces = groups.Where(g => g.IsFace).ToList();
        return faces.FirstOrDefault(g => g.SidesSplit) ?? faces.FirstOrDefault(g => !Mouth(g)) ?? faces.FirstOrDefault();
    }

    /// <summary>
    /// The face's lips are where its normal map's alpha says (Dawntrail faces); a face whose normal alpha covers much
    /// of it (older or modded textures) has no lip mask there: no lip colour then.
    /// </summary>
    private static Core.CharacterColors? CheckLips(List<SkinGroup> groups, Core.CharacterColors? colors, List<string> details)
    {
        var face = MainFace(groups);
        if (colors == null || face?.Normal == null)
            return colors;
        var cover = Core.CharacterLook.LipCoverage(face.Normal!.Image, face.Surfaces);
        details.Add($"Lips: the face normal's alpha covers {cover:P0} of the face");
        if (cover <= Core.CharacterLook.MaxLipCoverage)
            return colors;
        details.Add("  too much for lips: no lip colour shown");
        return colors with { LipOpacity = 0 };
    }

    /// <summary>The face paint texture, from the file the game loaded (a mod's file is named "|…|disk path").</summary>
    private static DalamudPlugins.Shared.Textures.RgbaImage? ReadFacePaint(IGameFiles files, string? file, List<string> details,
                                                                         out DalamudPlugins.Shared.Textures.RgbaImage? raw, out string? source)
    {
        raw = null;
        source = null;
        if (string.IsNullOrEmpty(file))
            return null;
        try
        {
            var path = file.StartsWith('|') && file.IndexOf('|', 1) is var end and > 0 ? file[(end + 1)..] : file;
            var bytes = files.Read(path);
            source = path;
            if (bytes == null)
            {
                source = files.Resolve(path);
                bytes = files.Read(source);
            }
            if (bytes == null)
            {
                details.Add($"Face paint {file}: no file");
                return null;
            }
            raw = DalamudPlugins.Shared.Textures.TexReader.Read(bytes);
            var (paint, fromRed) = Core.CharacterLook.FacePaintShape(raw);
            details.Add($"Face paint {file}: {paint.Width}×{paint.Height}, shape in its {(fromRed ? "red channel (no alpha)" : "alpha")}");
            return paint;
        }
        catch (Exception ex)
        {
            details.Add($"Face paint {file}: {ex.Message}");
            return null;
        }
    }

    /// <summary>The face paint as a skin to paint one side of the face on (<see cref="FacePaintSkin"/>), when there is one.</summary>
    private static SkinGroup? FacePaintSkinOf(SkinGroup? face, string? game, DalamudPlugins.Shared.Textures.RgbaImage? paint, string? source,
                                              Core.CharacterColors? colors, List<string> details)
    {
        if (paint == null || face == null)
            return null;
        if (game == null)
        {
            details.Add("Face paint skin: no game path for the face paint");
            return null;
        }
        var skin = FacePaintSkin.Build(face, game, source ?? game, paint, colors);
        details.Add(skin == null ? "Face paint skin: the face has no second texture coordinates"
                                 : $"Face paint skin: {game} ({paint.Width}×{paint.Height}), {skin.Surfaces.Sum(s => s.Indices.Length / 3)} triangles");
        return skin;
    }
}
