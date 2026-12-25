using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

public static class FacePaintSkin
{
    public const string KeyPrefix = "facepaint:";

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

    /// <summary>
    /// The face paint as the game gets it, its colour multiplied by its alpha. The game also takes the colour channels where the
    /// alpha is 0: the white that <see cref="Canvas"/> has there would tint the whole face with the face paint's colour.
    /// </summary>
    public static RgbaImage ForGame(RgbaImage painted)
    {
        var px = (byte[])painted.Pixels.Clone();
        for (var i = 0; i < px.Length; i += 4)
            for (var k = 0; k < 3; k++)
                px[i + k] = (byte)((px[i + k] * px[i + 3] + 127) / 255);
        return new RgbaImage { Width = painted.Width, Height = painted.Height, Pixels = px };
    }

    public static bool ColourIsWhite(Vector4 facePaint) => facePaint.W > 0.01f && MathF.Min(facePaint.X, MathF.Min(facePaint.Y, facePaint.Z)) > 0.9f;

    public static string GamePathOf(int id) => $"chara/common/texture/decal_face/_decal_{id}.tex";

    public static string? GamePath(string? loadedFile, IReadOnlyDictionary<string, string> loaded, int? id)
    {
        if (!string.IsNullOrEmpty(loadedFile))
        {
            if (!loadedFile.StartsWith('|') && !OnDisk(loadedFile) && loadedFile.Contains("decal_face", StringComparison.OrdinalIgnoreCase))
                return loadedFile.ToLowerInvariant();
            var disk = loadedFile.StartsWith('|') && loadedFile.IndexOf('|', 1) is var end and > 0 ? loadedFile[(end + 1)..] : loadedFile;
            foreach (var (game, file) in loaded)
                if (game.Contains("decal_face", StringComparison.OrdinalIgnoreCase) && string.Equals(file, disk, StringComparison.OrdinalIgnoreCase))
                    return game.ToLowerInvariant();
        }
        return id is > 0 ? GamePathOf(id.Value) : null;
    }

    private static bool OnDisk(string file) => file.Contains(':') || file.StartsWith('/') || file.StartsWith('\\');
}
