using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>
/// Finds the body your character shows: the top, hands, legs and feet models it uses now (gear or the body of a body
/// mod), the meshes of those models drawn with the skin shader, and the colour and normal textures of those meshes.
/// The whole body comes from the base models (smallclothes and the human body) as your collection resolves them;
/// the skin of the gear you wear is only a last resort. The face is the face model your character loaded (a sculpt
/// mod's, when one replaces it), shaped like your character's when a pose is given (Customize+).
/// </summary>
public static class BodyLoader
{
    private static readonly Regex GearModel = new(@"^chara/equipment/e(\d{4})/model/c(\d{4})e\d{4}_(top|glv|dwn|sho)\.mdl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HumanBodyModel = new(@"^chara/human/c(\d{4})/obj/body/b(\d{4})/model/c\d{4}b\d{4}_(top|glv|dwn|sho)\.mdl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BodyMaterialName = new(@"^/?mt_c(\d{4})b(\d{4})_.+\.mtrl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SkinMaterialFile = new(@"/mt_c\d{4}b\d{4}_[^/]+\.mtrl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SkinMaterialPath = new(@"^chara/human/c(\d{4})/obj/body/b\d{4}/material/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FaceModel = new(@"^chara/human/c(\d{4})/obj/face/f(\d{4})/model/c\d{4}f\d{4}_fac\.mdl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FaceMaterialName = new(@"^/?mt_c(\d{4})f(\d{4})_.+\.mtrl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LookModel = new(@"^chara/human/c\d{4}/obj/(hair|tail|zear)/[htz]\d{4}/model/c\d{4}[htz]\d{4}_(hir|til|zer)\.mdl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex GearMaterialName = new(@"^/?mt_c(\d{4})e(\d{4})_.+\.mtrl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static BodySlot SlotOf(string suffix) => suffix.ToLowerInvariant() switch
    {
        "top" => BodySlot.Body,
        "glv" => BodySlot.Hands,
        "dwn" => BodySlot.Legs,
        "sho" => BodySlot.Feet,
        _ => BodySlot.Other,
    };

    private static string Suffix(BodySlot slot) => slot switch
    {
        BodySlot.Body => "top",
        BodySlot.Hands => "glv",
        BodySlot.Legs => "dwn",
        _ => "sho",
    };

    /// <summary>Reads the body. <paramref name="notes"/> receives what could not be read, in plain words.</summary>
    /// <param name="details">If given, a step by step account of what was read and why each part was kept or left out.</param>
    /// <param name="pose">Your character's skeleton as it is now, to shape the face (null: the face as its model is made).</param>
    /// <param name="look">If given, receives what is drawn around the skin (eyes, lashes, piercings, hair), shaped like the face.</param>
    public static List<SkinGroup> Load(IGameFiles files, List<string> notes, List<string>? details = null, CharacterPose? pose = null, List<LookPart>? look = null)
    {
        details?.Add($"Loaded models: {string.Join(", ", files.Loaded.Keys.Where(k => k.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.Ordinal))}");
        details?.Add($"Loaded skin materials: {string.Join(", ", files.Loaded.Keys.Where(k => SkinMaterialFile.IsMatch(k)).OrderBy(k => k, StringComparer.Ordinal))}");
        // Models you wear now, per slot: smallclothes (e0000), the human body model and gear.
        var smallclothes = new Dictionary<BodySlot, string>();
        var humanBody = new Dictionary<BodySlot, string>();
        var gearModels = new Dictionary<BodySlot, string>();
        // Race codes to look for base bodies in: your skin's race first, then those of the models you wear (gear of
        // some races borrows another race's models).
        var races = SkinRaces(files);
        foreach (var game in files.Loaded.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var m = GearModel.Match(game);
            var h = m.Success ? m : HumanBodyModel.Match(game);
            if (!h.Success)
                continue;
            var slot = SlotOf(h.Groups[3].Value);
            var race = h.Groups[m.Success ? 2 : 1].Value;
            if (!races.Contains(race))
                races.Add(race);
            (!m.Success ? humanBody : m.Groups[1].Value == "0000" ? smallclothes : gearModels).TryAdd(slot, game);
        }

        // The naked body is drawn by two models per slot, as the game does: smallclothes (e0000: most of the skin, what
        // body mods replace) and the human body model (b0001: joins such as the neck and waist). Both are taken as your
        // collection resolves them, even when gear is worn: gear only has the skin it leaves visible (trousers: the
        // waist and ankles). The skin of the gear you wear is only used when neither can be read.
        var parts = new List<(SkinPart Part, string Material, MtrlData Mtrl)>();
        var joins = new List<(SkinPart Part, string Material, MtrlData Mtrl)>();
        var baseParts = new Dictionary<BodySlot, List<SkinPart>>();
        foreach (var slot in new[] { BodySlot.Body, BodySlot.Hands, BodySlot.Legs, BodySlot.Feet })
        {
            var clothes = new List<string>();
            var human = new List<string>();
            if (smallclothes.TryGetValue(slot, out var sc))
                clothes.Add(sc);
            if (humanBody.TryGetValue(slot, out var hb))
                human.Add(hb);
            foreach (var race in races)
            {
                clothes.Add($"chara/equipment/e0000/model/c{race}e0000_{Suffix(slot)}.mdl");
                human.Add($"chara/human/c{race}/obj/body/b0001/model/c{race}b0001_{Suffix(slot)}.mdl");
            }
            details?.Add($"[{slot}]");
            var found = FirstWithSkin(files, slot, clothes, notes, details);
            var joined = FirstWithSkin(files, slot, human, notes, details);
            if (found.Count == 0 && joined.Count == 0 && gearModels.TryGetValue(slot, out var gear))
                found = ReadPart(files, slot, gear, notes, true, details);
            else if (found.Count > 0)
                baseParts[slot] = found.Select(f => f.Item1).ToList();
            parts.AddRange(found);
            joins.AddRange(joined);
        }
        parts.AddRange(DropCoveredJoins(joins, parts, details));
        MarkGameBodyUnderGear(baseParts, gearModels, details);
        var textures = new Dictionary<string, SkinTexture?>(StringComparer.OrdinalIgnoreCase);
        parts.AddRange(ReadFace(files, races, pose, notes, details, look, textures));
        if (look != null)
            look.AddRange(ReadLook(files, races, pose, notes, details, textures));

        // Group the parts by the textures they paint on.
        var groups = new Dictionary<string, (SkinTexture? D, SkinTexture? N, SkinTexture? M, List<SkinPart> Parts, List<SkinMaterial> Materials)>();
        foreach (var (part, material, mtrl) in parts)
        {
            var d = mtrl.Textures.FirstOrDefault(t => t.Role == TextureRole.Diffuse);
            var n = mtrl.Textures.FirstOrDefault(t => t.Role == TextureRole.Normal);
            var mask = mtrl.Textures.FirstOrDefault(t => t.Role == TextureRole.Mask);
            // The key stays colour|normal (saved projects refer to it); the mask comes with the first material.
            var key = $"{d?.GamePath}|{n?.GamePath}".ToLowerInvariant();
            if (!groups.TryGetValue(key, out var g))
                groups[key] = g = (Texture(files, d, textures, notes), Texture(files, n, textures, notes), Texture(files, mask, textures, notes), new List<SkinPart>(), new List<SkinMaterial>());
            g.Parts.Add(part);
            if (mtrl.Raw.Length > 0 && !g.Materials.Any(m => string.Equals(m.GamePath, material, StringComparison.OrdinalIgnoreCase)))
                g.Materials.Add(new SkinMaterial(material, Source(files, material), mtrl.Raw));
        }
        return groups.Select(kv => new SkinGroup { Key = kv.Key, Diffuse = kv.Value.D, Normal = kv.Value.N, Mask = kv.Value.M, Parts = kv.Value.Parts, Materials = kv.Value.Materials })
                     .Where(g => g.Diffuse != null || g.Normal != null)
                     .OrderBy(g => g.Parts.Min(p => p.Slot))
                     .ToList();
    }

    /// <summary>The races of the skin materials your character loaded.</summary>
    private static List<string> SkinRaces(IGameFiles files) =>
        files.Loaded.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => SkinMaterialPath.Match(k)).Where(m => m.Success)
             .Select(m => m.Groups[1].Value).Distinct().ToList();

    /// <summary>The game path of the face model your character loaded (its own race's first), or null.</summary>
    public static string? FaceModelPath(IGameFiles files, List<string>? races = null)
    {
        if (races == null)
        {
            // The same order as Load: the skin's race, then those of the body and gear models worn.
            races = SkinRaces(files);
            foreach (var game in files.Loaded.Keys.OrderBy(k => k, StringComparer.Ordinal))
                if ((GearModel.Match(game) is { Success: true } g ? g.Groups[2].Value : HumanBodyModel.Match(game) is { Success: true } h ? h.Groups[1].Value : null) is { } race && !races.Contains(race))
                    races.Add(race);
        }
        return files.Loaded.Keys.Select(k => FaceModel.Match(k)).Where(m => m.Success)
                    .OrderBy(m => races.IndexOf(m.Groups[1].Value) is var i && i >= 0 ? i : int.MaxValue)
                    .ThenBy(m => m.Value, StringComparer.Ordinal).Select(m => m.Value).FirstOrDefault();
    }

    /// <summary>A face model's teeth or tongue, by the name of its texture.</summary>
    public static bool IsMouth(string texture) =>
        new[] { "teeth", "tooth", "tongue", "mouth" }.Any(w => texture.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The face your character loaded: the face model (as your collection resolves it, so a sculpt mod's) and its skin
    /// materials. With a pose, its meshes are shaped like your character's face (see <see cref="FacePose"/>).
    /// </summary>
    private static List<(SkinPart, string, MtrlData)> ReadFace(IGameFiles files, List<string> races, CharacterPose? pose, List<string> notes, List<string>? details,
                                                               List<LookPart>? look, Dictionary<string, SkinTexture?> textures)
    {
        details?.Add($"[{BodySlot.Face}]");
        if (FaceModelPath(files, races) is not { } faceModel)
        {
            details?.Add("  no face model loaded");
            return new();
        }
        var others = look != null ? new List<(SkinPart, string, MtrlData)>() : null;
        var found = ReadPart(files, BodySlot.Face, faceModel, notes, false, details, others);
        if (found.Count == 0 || pose == null)
        {
            if (others != null)
                look!.AddRange(Looks(files, LookSource.Face, others, null, notes, textures));
            return found;
        }
        var bones = found.Concat(others ?? new()).SelectMany(f => f.Item1.Surfaces).Select(s => s.Skin).OfType<VertexSkin>().SelectMany(s => s.Bones).ToList();
        var (skinning, shape) = FacePose.Solve(pose, bones, details);
        details?.Add($"  face shape: {shape} ({skinning.Count} bone(s) of {bones.Distinct().Count()} moved; skeletons {string.Join(", ", pose.Partials.Select(p => p.Name))})");
        if (bones.Count == 0)
            details?.Add("  the face model has no bone weights: shown as it is made");
        var result = new List<(SkinPart, string, MtrlData)>();
        foreach (var (part, material, mtrl) in found)
        {
            var surfaces = part.Surfaces.Select(s => FacePose.Apply(s, s.Skin, skinning)).ToList();
            result.Add((new SkinPart { Slot = part.Slot, ModelGamePath = part.ModelGamePath, ModelSource = part.ModelSource, Surfaces = surfaces, Shape = shape }, material, mtrl));
        }
        if (others != null)
            look!.AddRange(Looks(files, LookSource.Face, others, skinning, notes, textures));
        return result;
    }

    /// <summary>Hair, tail and ears your character loaded (as your collection resolves them), shaped like your character's when a pose is given.</summary>
    private static List<LookPart> ReadLook(IGameFiles files, List<string> races, CharacterPose? pose, List<string> notes, List<string>? details,
                                           Dictionary<string, SkinTexture?> textures)
    {
        var result = new List<LookPart>();
        var models = files.Loaded.Keys.Where(k => LookModel.IsMatch(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        details?.Add($"[Look] {(models.Count == 0 ? "no hair, tail or ears loaded" : string.Join(", ", models))}");
        foreach (var model in models)
        {
            var source = LookModel.Match(model).Groups[1].Value.ToLowerInvariant() switch
            {
                "hair" => LookSource.Hair,
                "tail" => LookSource.Tail,
                _ => LookSource.Ears,
            };
            // Every material counts here, skin ones too (ears are drawn with the skin shader but are not painted).
            var all = new List<(SkinPart, string, MtrlData)>();
            all.AddRange(ReadPart(files, BodySlot.Other, model, notes, false, details, all));
            Dictionary<string, Matrix4x4>? skinning = null;
            if (pose != null)
            {
                var bones = all.SelectMany(f => f.Item1.Surfaces).Select(s => s.Skin).OfType<VertexSkin>().SelectMany(s => s.Bones).ToList();
                if (bones.Count > 0)
                {
                    var (moved, shape) = FacePose.Solve(pose, bones);
                    skinning = moved;
                    details?.Add($"  {model}: shape {shape} ({moved.Count} bone(s) of {bones.Distinct().Count()} moved)");
                }
            }
            result.AddRange(Looks(files, source, all, skinning, notes, textures));
        }
        return result;
    }

    /// <summary>Parts drawn around the skin, from a model's meshes and materials (shaped by <paramref name="skinning"/> when given).</summary>
    private static IEnumerable<LookPart> Looks(IGameFiles files, LookSource source, List<(SkinPart Part, string Material, MtrlData Mtrl)> parts,
                                               Dictionary<string, Matrix4x4>? skinning, List<string> notes, Dictionary<string, SkinTexture?> textures)
    {
        foreach (var (part, material, mtrl) in parts)
        {
            RgbaImage? Tex(TextureRole role) => Texture(files, mtrl.Textures.FirstOrDefault(t => t.Role == role), textures, notes)?.Image;
            var look = new LookMaterial
            {
                Shader = mtrl.ShaderPackage, Diffuse = Tex(TextureRole.Diffuse), Normal = Tex(TextureRole.Normal), Mask = Tex(TextureRole.Mask),
                Index = Tex(TextureRole.Index), Rows = mtrl.RowColors, OnFace = source == LookSource.Face,
            };
            var surfaces = part.Surfaces.Select(s => skinning != null ? FacePose.Apply(s, s.Skin, skinning) : s).ToList();
            if (look.Kind == "iris")
            {
                // Each eye on its own (their colours can differ): the character's left is +x.
                foreach (var side in new[] { EyeSide.Left, EyeSide.Right })
                {
                    var half = surfaces.Select(s => Side(s, side)).Where(s => s.Indices.Length > 0).ToList();
                    if (half.Count > 0)
                        yield return new LookPart { Source = source, ModelGamePath = part.ModelGamePath, MaterialGamePath = material, Surfaces = half, Material = look, Side = side };
                }
                continue;
            }
            yield return new LookPart { Source = source, ModelGamePath = part.ModelGamePath, MaterialGamePath = material, Surfaces = surfaces, Material = look };
        }
    }

    /// <summary>The triangles of a surface on one side of the face.</summary>
    private static BakeSurface Side(BakeSurface s, EyeSide side)
    {
        var keep = new List<int>();
        for (var t = 0; t + 2 < s.Indices.Length; t += 3)
        {
            var x = s.Positions[s.Indices[t]].X + s.Positions[s.Indices[t + 1]].X + s.Positions[s.Indices[t + 2]].X;
            if (x >= 0 == (side == EyeSide.Left))
                keep.AddRange(new[] { s.Indices[t], s.Indices[t + 1], s.Indices[t + 2] });
        }
        return new BakeSurface { Positions = s.Positions, Normals = s.Normals, Uvs = s.Uvs, Indices = keep.ToArray(), Skin = s.Skin, Uvs2 = s.Uvs2 };
    }

    /// <summary>
    /// With gear on, the base model of a covered part is not loaded and is taken as your collection resolves it. When
    /// that is the game's own model while other parts come from a body mod, the collection may not say what you see
    /// (a body mod enabled elsewhere, gear made for another body): those parts are flagged so the window can say so.
    /// </summary>
    private static void MarkGameBodyUnderGear(Dictionary<BodySlot, List<SkinPart>> baseParts, Dictionary<BodySlot, string> gearModels, List<string>? details)
    {
        static bool Modded(SkinPart p) => !string.Equals(p.ModelSource, p.ModelGamePath, StringComparison.OrdinalIgnoreCase);
        if (!baseParts.Values.SelectMany(p => p).Any(Modded))
            return;
        foreach (var (slot, list) in baseParts)
        {
            if (!gearModels.ContainsKey(slot) || list.Any(Modded))
                continue;
            foreach (var p in list)
                p.GameBodyUnderGear = true;
            details?.Add($"[{slot}] covered by {gearModels[slot]}; its base model is the game's own while other parts use a body mod");
        }
    }

    private static SkinTexture? Texture(IGameFiles files, MtrlTexture? tex, Dictionary<string, SkinTexture?> cache, List<string> notes)
    {
        if (tex == null)
            return null;
        if (cache.TryGetValue(tex.GamePath, out var known))
            return known;
        SkinTexture? result = null;
        var source = Source(files, tex.GamePath);
        try
        {
            var picture = files.Picture(source);
            var bytes = picture == null ? files.Read(source) : null;
            if (picture == null && bytes == null)
                notes.Add($"texture not found: {tex.GamePath}");
            else
                result = new SkinTexture { GamePath = tex.GamePath, Source = source, Role = tex.Role, Image = picture ?? TexReader.Read(bytes!) };
        }
        catch (Exception ex)
        {
            notes.Add($"{Path.GetFileName(tex.GamePath)}: {ex.Message}");
        }
        cache[tex.GamePath] = result;
        return result;
    }

    /// <summary>The file in use for a game path: what your character loaded, else what your collection resolves.</summary>
    public static string Source(IGameFiles files, string gamePath) =>
        files.Loaded.TryGetValue(gamePath.ToLowerInvariant(), out var actual) ? actual : files.Resolve(gamePath);

    /// <summary>How close (metres) a join must lie to the body to be one the body already covers.</summary>
    public const float JoinCover = 0.02f;

    /// <summary>
    /// The human body model's joins (neck, wrists, waist, ankles) the game hides when a body covers them: those lying
    /// on the body read from smallclothes or gear are left out, so they neither show as bands in the 3D view nor paint
    /// texels the body uses for something else (body mods lay their textures out differently from the joins).
    /// </summary>
    private static IEnumerable<(SkinPart, string, MtrlData)> DropCoveredJoins(List<(SkinPart Part, string Material, MtrlData Mtrl)> joins,
        List<(SkinPart Part, string Material, MtrlData Mtrl)> body, List<string>? details)
    {
        var grid = new HashSet<(int, int, int)>();
        foreach (var (part, _, _) in body)
            foreach (var surface in part.Surfaces)
                foreach (var p in surface.Positions)
                    grid.Add(Cell(p));
        foreach (var join in joins)
        {
            if (grid.Count > 0)
            {
                var before = join.Part.Surfaces.Count;
                join.Part.Surfaces.RemoveAll(sf => sf.Positions.Length > 0 && sf.Positions.Count(p => Near(grid, p)) >= sf.Positions.Length * 0.9);
                if (before != join.Part.Surfaces.Count)
                    details?.Add($"  {join.Part.ModelGamePath}: {before - join.Part.Surfaces.Count} of {before} mesh(es) covered by the body, left out");
            }
            if (join.Part.Surfaces.Count > 0)
                yield return join;
        }
    }

    private static (int, int, int) Cell(System.Numerics.Vector3 p) =>
        ((int)MathF.Floor(p.X / JoinCover), (int)MathF.Floor(p.Y / JoinCover), (int)MathF.Floor(p.Z / JoinCover));

    private static bool Near(HashSet<(int, int, int)> grid, System.Numerics.Vector3 p)
    {
        var (x, y, z) = Cell(p);
        for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                for (var dz = -1; dz <= 1; dz++)
                    if (grid.Contains((x + dx, y + dy, z + dz)))
                        return true;
        return false;
    }

    /// <summary>The skin parts of the first of these models that has any.</summary>
    private static List<(SkinPart, string, MtrlData)> FirstWithSkin(IGameFiles files, BodySlot slot, IEnumerable<string> models, List<string> notes, List<string>? details)
    {
        foreach (var path in models.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = ReadPart(files, slot, path, notes, false, details);
            if (found.Count > 0)
                return found;
        }
        return new();
    }

    /// <param name="others">If given, receives the meshes of the materials that are not skin (their part, material path and material).</param>
    private static List<(SkinPart, string, MtrlData)> ReadPart(IGameFiles files, BodySlot slot, string modelGame, List<string>? notes, bool fromGear,
                                                               List<string>? details = null, List<(SkinPart, string, MtrlData)>? others = null)
    {
        var result = new List<(SkinPart, string, MtrlData)>();
        var source = Source(files, modelGame);
        MdlData mdl;
        try
        {
            var bytes = files.Read(source);
            if (bytes == null)
            {
                details?.Add($"  {modelGame} -> {source}: no file");
                return result;
            }
            mdl = MdlReader.Read(bytes);
        }
        catch (Exception ex)
        {
            notes?.Add($"{Path.GetFileName(modelGame)}: {ex.Message}");
            details?.Add($"  {modelGame} -> {source}: {ex.Message}");
            return result;
        }
        details?.Add($"  {modelGame} -> {source}: {mdl.Meshes.Count} mesh(es), materials {string.Join(", ", mdl.MaterialNames)}");

        // Meshes by material, kept only for skin materials.
        foreach (var byMaterial in mdl.Meshes.GroupBy(m => m.MaterialIndex))
        {
            if (byMaterial.Key >= mdl.MaterialNames.Length)
                continue;
            var name = mdl.MaterialNames[byMaterial.Key];
            var materialGame = MaterialPath(files, name, modelGame);
            if (materialGame == null)
            {
                details?.Add($"    {name}: no path for this material");
                continue;
            }
            var materialSource = Source(files, materialGame);
            MtrlData mtrl;
            try
            {
                var bytes = files.Read(materialSource);
                if (bytes == null)
                {
                    details?.Add($"    {name} -> {materialGame} -> {materialSource}: no file");
                    continue;
                }
                mtrl = MtrlReader.Read(bytes);
            }
            catch (Exception ex)
            {
                notes?.Add($"{Path.GetFileName(materialGame)}: {ex.Message}");
                details?.Add($"    {name} -> {materialGame} -> {materialSource}: {ex.Message}");
                continue;
            }
            details?.Add($"    {name} -> {materialGame} -> {materialSource}: {mtrl.ShaderPackage}, {byMaterial.Sum(m => m.Indices.Length / 3)} triangles"
                         + (mtrl.IsSkin ? $", textures {string.Join(", ", mtrl.Textures.Select(t => $"{t.Role}={t.GamePath}"))}" : " (not skin: left out)"));
            if (!mtrl.IsSkin || slot == BodySlot.Other && others != null)
            {
                // Shadows the game draws under the eyes and such have no colour of their own.
                if (others != null && !mtrl.ShaderPackage.Contains("occlusion", StringComparison.OrdinalIgnoreCase))
                    others.Add((new SkinPart { Slot = slot, ModelGamePath = modelGame, ModelSource = source, FromGear = fromGear,
                                               Surfaces = byMaterial.Select(m => new BakeSurface { Positions = m.Positions, Normals = m.Normals, Uvs = m.Uvs, Indices = m.Indices, Skin = m.Skin, Uvs2 = m.Uvs2 }).ToList() },
                                materialGame, mtrl));
                continue;
            }
            var surfaces = byMaterial.Select(m => new BakeSurface { Positions = m.Positions, Normals = m.Normals, Uvs = m.Uvs, Indices = m.Indices, Skin = m.Skin, Uvs2 = m.Uvs2 }).ToList();
            result.Add((new SkinPart { Slot = slot, ModelGamePath = modelGame, ModelSource = source, Surfaces = surfaces, FromGear = fromGear }, materialGame, mtrl));
        }
        return result;
    }

    /// <summary>
    /// The game path of a material a model names. Short names ("/mt_c0201b0001_a.mtrl") are found among the
    /// materials your character loaded, else built the way the game builds them.
    /// </summary>
    public static string? MaterialPath(IGameFiles files, string name, string modelGame)
    {
        if (!name.StartsWith('/'))
            return name.Length > 0 ? name.ToLowerInvariant() : null;
        var file = name[1..].ToLowerInvariant();
        var loaded = files.Loaded.Keys.Where(k => k.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
        if (loaded != null)
            return loaded;
        var b = BodyMaterialName.Match(file);
        if (b.Success)
        {
            // Skin materials named by gear are loaded for your own race and body ("/mt_c0201b0001_a.mtrl" can load
            // mt_c1801b0001_a.mtrl): the loaded skin material with the same ending is the one in use.
            var ending = file[(file.IndexOf('_', 3) + 1)..];
            var sameEnding = files.Loaded.Keys.Where(k => SkinMaterialFile.IsMatch(k) && k.EndsWith("_" + ending, StringComparison.OrdinalIgnoreCase))
                                  .OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
            return sameEnding ?? $"chara/human/c{b.Groups[1].Value}/obj/body/b{b.Groups[2].Value}/material/v0001/{file}";
        }
        // Face materials have no variant folder: chara/human/c1801/obj/face/f0001/material/mt_c1801f0001_fac_a.mtrl.
        var f = FaceMaterialName.Match(file);
        if (f.Success)
            return $"chara/human/c{f.Groups[1].Value}/obj/face/f{f.Groups[2].Value}/material/{file}";
        var e = GearMaterialName.Match(file);
        if (e.Success)
            return $"chara/equipment/e{e.Groups[2].Value}/material/v0001/{file}";
        return null;
    }
}
