using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Security;
using SkinStudio.Body;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

internal static class BodyReader
{
    /// <summary>
    /// Reads the skin of the character. The mods the project is saved in are off meanwhile, so the layers are not painted
    /// again over their own painting.
    /// </summary>
    public static async Task<BodyScan> Read(PenumbraIpc penumbra, LivePreview preview, ModsAside aside, ProjectIdentity project, BodyScan? before,
                                            bool faceWithCustomizePlus, bool faceWithSculpt, bool splitFace)
    {
        var (root, collection, on) = await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            CheckReady(penumbra);
            var c = penumbra.PlayerCollection() ?? (Guid.Empty, "?");
            return (penumbra.ModDirectory(), c, EnabledMods(penumbra, c.Item1));
        });
        var own = await Task.Run(() => OwnMods.Find(root, on.Select(m => m.Folder), project));
        if (own.Folders.Count > 0)
            DiagLog.Info($"Body Studio: reading the skin under {string.Join(", ", own.Folders.Select(f => $"'{f}'"))}");
        try
        {
            return await Read(penumbra, preview, aside, own, on, collection, before, faceWithCustomizePlus, faceWithSculpt, splitFace);
        }
        finally
        {
            try
            {
                await Plugin.Framework.RunOnFrameworkThread(aside.Return);
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, "Body Studio: could not turn the project's mods back on");
            }
        }
    }

    private static void CheckReady(PenumbraIpc penumbra)
    {
        if (!penumbra.Available)
            throw new InvalidOperationException(Text.T("Penumbra is not loaded.", "Penumbra no está cargado."));
        if (Plugin.ObjectTable.LocalPlayer == null)
            throw new InvalidOperationException(Text.T("Your character is not loaded.", "Tu personaje no está cargado."));
    }

    private static IReadOnlyList<(string Folder, bool Temporary)> EnabledMods(PenumbraIpc penumbra, Guid collection)
    {
        try
        {
            return penumbra.EnabledMods(collection);
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: Penumbra did not say which mods are on");
            return Array.Empty<(string, bool)>();
        }
    }

    private static async Task<BodyScan> Read(PenumbraIpc penumbra, LivePreview preview, ModsAside aside, OwnMods own, IReadOnlyList<(string Folder, bool Temporary)> on,
                                             (Guid, string) collection, BodyScan? before, bool faceWithCustomizePlus, bool faceWithSculpt, bool splitFace)
    {
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in before?.Skins ?? new())
            foreach (var t in new[] { g.Diffuse, g.Normal, g.Mask })
                if (t != null)
                    sources.TryAdd(t.GamePath.ToLowerInvariant(), t.Source);
        var poseDetails = new List<string>();
        var root = string.Empty;
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (files, pose, cplus, colors, paintFile, extras) = await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            CheckReady(penumbra);
            var bones = PoseCapture.Capture(poseDetails);
            var pose = faceWithCustomizePlus ? bones : null;
            var (colors, paintFile) = PoseCapture.CaptureLook(poseDetails);
            var extras = PoseCapture.CaptureExtras(poseDetails);
            preview.Suspend();
            aside.Take(collection.Item1, on.Where(m => own.Folders.Contains(m.Folder)));
            root = penumbra.ModDirectory();
            foreach (var partial in bones?.Partials ?? new())
                foreach (var b in partial.Bones.Where(b => b.Parent >= 0 && b.Parent < partial.Bones.Count))
                    parents.TryAdd(b.Name, partial.Bones[b.Parent].Name);
            return (new GameFiles(penumbra.PlayerResources(), p => Plugin.Framework.RunOnFrameworkThread(() => penumbra.ResolvePlayer(p)).Result,
                                  file => preview.Owns(file) || own.Holds(file), sources, root), pose, PoseCapture.CustomizePlusLoaded(), colors, paintFile, extras);
        });
        return await Task.Run(() =>
        {
            var notes = new List<string>();
            var details = new List<string>(poseDetails);
            var look = new List<LookPart>();
            string? splitProblem = null;
            var split = FaceSplit.Prepare(files, details, out splitProblem, splitFace);
            string? plainProblem = null;
            var plain = faceWithSculpt ? null : PlainFace.Over(files, split, details, out plainProblem);
            var groups = BodyLoader.Load(plain ?? split?.Over(files) ?? files, notes, details, pose, look, extras);
            if (split != null && plain != null && groups.All(g => g.Key != split.Key))
            {
                plainProblem = "the game's face was not read back";
                details.Add($"Face shape: {plainProblem}");
                plain = null;
                look.Clear();
                groups = BodyLoader.Load(split.Over(files), notes, details, pose, look, extras);
            }
            if (split != null && groups.All(g => g.Key != split.Key))
            {
                details.Add($"Face sides: the split face was not read back ({split.Key})");
                splitProblem = "the split face could not be read";
                split = null;
                plain = null;
                look.Clear();
                groups = BodyLoader.Load(files, notes, details, pose, look, extras);
            }
            details.AddRange(look.Select(l => $"Look {l.Source} {l.MaterialGamePath} ({l.Material.Shader}{(l.Side != Core.EyeSide.Both ? $", {l.Side}" : "")}): {l.Surfaces.Sum(s => s.Indices.Length / 3)} triangles"));
            var paintGame = FacePaintSkin.GamePath(paintFile, files.Loaded, colors?.FacePaintId);
            var facePaint = ReadFacePaint(files, paintGame != null ? files.Resolve(paintGame) : paintFile, details, out var paintRaw, out var paintSource);
            var faceKey = MainFace(groups)?.Key;
            colors = CheckLips(groups, colors, details);
            var paintSkin = FacePaintSkinOf(MainFace(groups), paintGame, paintRaw, paintSource, colors, details);
            if (files.Covering is { } covering && own.Owner(covering) is { } still && own.Folders.Contains(still))
                throw new InvalidOperationException(Text.TF("The mod “{0}” already has these layers painted and could not be set aside to read the skin under it. Turn it off in Penumbra and read your body again.",
                                                            "El mod “{0}” ya lleva pintadas estas capas y no se pudo apartar para leer la piel que hay debajo. Desactívalo en Penumbra y vuelve a leer tu cuerpo.", still));
            if (own.Folders.Count > 0)
                details.Insert(0, $"Read without this project's own mods: {string.Join(", ", own.Folders)}");
            details.AddRange(groups.Select(g => $"Skin {g.Key}: {string.Join(", ", g.Parts.Select(p => $"{p.Slot} {p.ModelGamePath}"))}"));
            var shape = ShapeOf(files, groups, root, parents, details);
            return new BodyScan { Groups = groups, Shape = shape, Notes = notes, Details = details, Collection = collection.Item1, CollectionName = collection.Item2,
                                 CustomizePlus = cplus, FaceWithCustomizePlus = faceWithCustomizePlus, Look = look, Colors = colors, FacePaint = facePaint,
                                 MainFaceKey = faceKey, FacePaintSkin = paintSkin, FaceSplit = split, FaceSplitProblem = splitProblem,
                                 PlainFace = plain != null, PlainFaceProblem = plainProblem,
                                 SavedMods = own.Saved.ToList(), Aside = own.Folders.ToHashSet(StringComparer.OrdinalIgnoreCase) };
        });
    }

    /// <summary>The body's model, named after the mod most of it comes from. Without it, everything but bringing layers to another body works.</summary>
    private static BodyShape? ShapeOf(IGameFiles files, List<SkinGroup> groups, string root, Dictionary<string, string> parents, List<string> details)
    {
        try
        {
            Formats.PbdData? deforms = null;
            try
            {
                deforms = files.Read(Formats.PbdData.GamePath) is { } bytes ? Formats.PbdData.Read(bytes) : null;
                if (deforms == null)
                    details.Add("Body shape: the game's bone deformers were not found");
            }
            catch (System.IO.InvalidDataException ex)
            {
                details.Add($"Body shape: {ex.Message}");
            }
            var name = groups.SelectMany(g => g.Parts).Where(p => p.Slot is BodySlot.Body or BodySlot.Legs).Select(p => ModName(root, p.ModelSource))
                             .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Count()).ThenByDescending(n => n.Key.Length > 0).FirstOrDefault()?.Key ?? string.Empty;
            return BodyShape.Of(groups, name, deforms, parents, details);
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not keep the shape of the body");
            details.Add($"Body shape: {ex.Message}");
            return null;
        }
    }

    private static string ModName(string root, string source) =>
        root.Length > 0 && SafePath.IsInside(root, source) ? System.IO.Path.GetRelativePath(root, source).Split('/', '\\')[0] : string.Empty;

    private static SkinGroup? MainFace(List<SkinGroup> groups)
    {
        static bool Mouth(SkinGroup g) => BodyLoader.IsMouth(g.Diffuse?.GamePath ?? g.Key);
        var faces = groups.Where(g => g.IsFace).ToList();
        return faces.FirstOrDefault(g => g.SidesSplit) ?? faces.FirstOrDefault(g => !Mouth(g)) ?? faces.FirstOrDefault();
    }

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
