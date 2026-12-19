using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>
/// The face paint as a skin of its own. A face's colour texture holds half the face, drawn on both halves, so what is
/// painted there shows on both sides. The face paint is drawn on the face's second texture coordinates, where each side
/// has its own place: layers painted on this skin go into your face paint's texture, on one side only. The game tints
/// it with the face paint colour, so it shows as painted with that colour white.
/// </summary>
public static class FacePaintSkin
{
    public const string KeyPrefix = "facepaint:";

    /// <summary>
    /// The skin for a face paint texture, on the face's surfaces moved to their face paint coordinates (as the game
    /// moves them for flipped paint). Null when the face has no second coordinates.
    /// </summary>
    public static SkinGroup? Build(SkinGroup? face, string gamePath, string source, RgbaImage paint, CharacterColors? colors)
    {
        if (face == null)
            return null;
        float scale = colors?.FacePaintScaleU ?? 1f, offset = colors?.FacePaintOffsetU ?? 0f;
        var surfaces = face.Surfaces.Where(s => s.Uvs2 != null && s.Uvs2.Length == s.Positions.Length)
                           .Select(s => new BakeSurface
                           {
                               Positions = s.Positions, Normals = s.Normals, Indices = s.Indices, Skin = s.Skin,
                               Uvs = s.Uvs2!.Select(u => new Vector2(u.X * scale + offset, u.Y)).ToArray(),
                           }).ToList();
        if (surfaces.Count == 0)
            return null;
        var part = new SkinPart
        {
            Slot = BodySlot.FacePaint, ModelGamePath = face.Parts[0].ModelGamePath, ModelSource = face.Parts[0].ModelSource,
            Surfaces = surfaces, Shape = face.Parts[0].Shape,
        };
        var tex = new SkinTexture { GamePath = gamePath, Source = source, Role = TextureRole.Diffuse, Image = Canvas(paint), Overlay = true };
        return new SkinGroup { Key = KeyPrefix + gamePath.ToLowerInvariant(), Diffuse = tex, Parts = new List<SkinPart> { part } };
    }

    /// <summary>
    /// The face paint to paint over: its shape in the alpha (<see cref="CharacterLook.FacePaintShape"/>), and white where
    /// it has no colour (paints whose colour channels are empty, such as one-channel alpha textures), so the paint you
    /// already wear keeps its look under the face paint colour.
    /// </summary>
    public static RgbaImage Canvas(RgbaImage paint)
    {
        var (shape, _) = CharacterLook.FacePaintShape(paint);
        var px = (byte[])shape.Pixels.Clone();
        var dark = true;
        for (var i = 0; i < px.Length && dark; i += 4)
            if (px[i + 3] > 8 && (px[i] > 8 || px[i + 1] > 8 || px[i + 2] > 8))
                dark = false;
        if (dark)
            for (var i = 0; i < px.Length; i += 4)
                px[i] = px[i + 1] = px[i + 2] = 255;
        return new RgbaImage { Width = shape.Width, Height = shape.Height, Pixels = px };
    }

    /// <summary>True when a face paint colour shows painted colours as they are (white or nearly, and not hidden).</summary>
    public static bool ColourIsWhite(Vector4 facePaint) => facePaint.W > 0.01f && MathF.Min(facePaint.X, MathF.Min(facePaint.Y, facePaint.Z)) > 0.9f;

    /// <summary>The game path of the face paint texture number <paramref name="id"/>.</summary>
    public static string GamePathOf(int id) => $"chara/common/texture/decal_face/_decal_{id}.tex";

    /// <summary>
    /// The game path of the face paint your character loaded: <paramref name="loadedFile"/> is the game's name for it, a
    /// game path, or Penumbra's "|…|disk path" for a mod's file, found back in <paramref name="loaded"/> (game path →
    /// file used); else the path of the face paint number from the character's looks.
    /// </summary>
    public static string? GamePath(string? loadedFile, IReadOnlyDictionary<string, string> loaded, int? id)
    {
        if (!string.IsNullOrEmpty(loadedFile))
        {
            if (!loadedFile.StartsWith('|') && loadedFile.Contains("decal_face", StringComparison.OrdinalIgnoreCase))
                return loadedFile.ToLowerInvariant();
            var disk = loadedFile.StartsWith('|') && loadedFile.IndexOf('|', 1) is var end and > 0 ? loadedFile[(end + 1)..] : loadedFile;
            foreach (var (game, file) in loaded)
                if (game.Contains("decal_face", StringComparison.OrdinalIgnoreCase) && string.Equals(file, disk, StringComparison.OrdinalIgnoreCase))
                    return game.ToLowerInvariant();
        }
        return id is > 0 ? GamePathOf(id.Value) : null;
    }
}
