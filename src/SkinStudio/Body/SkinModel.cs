using DalamudPlugins.Shared.Textures;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>A skin texture: the game path it replaces, where it was read from and its pixels.</summary>
public sealed class SkinTexture
{
    public required string GamePath { get; init; }
    /// <summary>The file it was read from (a disk path for a modded file, otherwise the game path).</summary>
    public required string Source { get; init; }
    public required TextureRole Role { get; init; }
    public required RgbaImage Image { get; init; }
    /// <summary>Its alpha is what shows (the face paint): layers paint it too, and views show it over the skin.</summary>
    public bool Overlay { get; init; }

    public string FileName => System.IO.Path.GetFileName(GamePath);
}

/// <summary>A skin material (.mtrl) in use: its game path and the file as your character loads it.</summary>
public sealed record SkinMaterial(string GamePath, string Source, byte[] Data);

/// <summary>One model of the body (top, hands, legs or feet) and its skin meshes.</summary>
public sealed class SkinPart
{
    public required BodySlot Slot { get; init; }
    public required string ModelGamePath { get; init; }
    public required string ModelSource { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    /// <summary>Taken from gear you wear: only the skin it leaves visible.</summary>
    public bool FromGear { get; init; }
    /// <summary>
    /// Gear covers this part and your collection resolved its base model to the game's own, while other parts use a
    /// body mod: probably not the body you see, so it is better read with the gear taken off.
    /// </summary>
    public bool GameBodyUnderGear { get; set; }
    /// <summary>The face: how it was shaped (as modelled, with Customize+…).</summary>
    public FaceShape Shape { get; init; }
}

public enum BodySlot
{
    Body,
    Hands,
    Legs,
    Feet,
    Other,
    Face,
    /// <summary>The face paint, on the face's second texture coordinates: each side its own (<see cref="FacePaintSkin"/>).</summary>
    FacePaint,
}

/// <summary>
/// A skin: the meshes that share the same colour and normal textures (often the whole body, sometimes one per
/// part), so one layer placed on it is painted on every part that uses it.
/// </summary>
public sealed class SkinGroup
{
    /// <summary>Stable id while the same textures are used (colour and normal game paths).</summary>
    public required string Key { get; init; }
    public SkinTexture? Diffuse { get; init; }
    public SkinTexture? Normal { get; init; }
    /// <summary>The skin's mask texture (shine and other per-texel settings of the skin shader), when it has one.</summary>
    public SkinTexture? Mask { get; init; }
    public required List<SkinPart> Parts { get; init; }
    /// <summary>The materials drawing this skin (one per game path), for wet or oily skin (<see cref="LayerKind.Material"/>).</summary>
    public List<SkinMaterial> Materials { get; init; } = new();

    /// <summary>The texture a layer of <paramref name="kind"/> is painted on.</summary>
    public SkinTexture? TextureFor(LayerKind kind) => kind switch
    {
        LayerKind.Color => Diffuse,
        LayerKind.Normal => Normal,
        _ => Mask,
    };

    public IEnumerable<BakeSurface> Surfaces => Parts.SelectMany(p => p.Surfaces);

    public IEnumerable<BodySlot> Slots => Parts.Select(p => p.Slot).Distinct().OrderBy(s => s);

    /// <summary>A face whose texture holds its two sides side by side (<see cref="FaceSplit"/>): twice as wide as the face it shows.</summary>
    public bool SidesSplit => FaceSplit.IsSplit(Key);

    /// <summary>The face's skin.</summary>
    public bool IsFace => Parts.Count > 0 && Parts.All(p => p.Slot == BodySlot.Face);
}

/// <summary>Where something drawn around the skin comes from.</summary>
public enum LookSource
{
    /// <summary>The face model's other meshes: eyes, lashes, brows, teeth, piercings of a sculpt.</summary>
    Face,
    Hair,
    Tail,
    Ears,
}

/// <summary>
/// Something drawn around the skin (eyes, lashes, piercings, hair) so the 3D view looks like your character: shown,
/// in front of or behind the skin, but never painted on.
/// </summary>
public sealed class LookPart
{
    public required LookSource Source { get; init; }
    public required string ModelGamePath { get; init; }
    public required string MaterialGamePath { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    public required LookMaterial Material { get; init; }
    /// <summary>Which eye, for the eyes (their colours can differ).</summary>
    public EyeSide Side { get; init; }
}

/// <summary>What was found on your character.</summary>
public sealed class BodyScan
{
    public required List<SkinGroup> Groups { get; init; }
    /// <summary>Problems worth telling (a model or texture that could not be read, gear covering the body...).</summary>
    public required List<string> Notes { get; init; }
    /// <summary>A step by step account of the reading, for reports.</summary>
    public List<string> Details { get; init; } = new();
    public required System.Guid Collection { get; init; }
    public required string CollectionName { get; init; }

    /// <summary>The face's skin, when one was read.</summary>
    public SkinGroup? Face => Groups.FirstOrDefault(g => g.IsFace);
    /// <summary>How the face was shaped (as modelled when there is no face).</summary>
    public FaceShape FaceShape => Face?.Parts.Select(p => p.Shape).DefaultIfEmpty().Max() ?? FaceShape.AsModelled;
    /// <summary>What is drawn around the skin: eyes, lashes, piercings, hair, tail, ears.</summary>
    public List<LookPart> Look { get; init; } = new();
    /// <summary>Your character's colours when the body was read (null: not read).</summary>
    public CharacterColors? Colors { get; init; }
    /// <summary>The face's own skin (where lips and face paint go; not the teeth), when one was read.</summary>
    public string? MainFaceKey { get; init; }
    /// <summary>The face with a texture of its own for each side, when it was split (null: it was not asked for or not needed).</summary>
    public FaceSplit? FaceSplit { get; init; }
    /// <summary>Why the face could not be split, when it should have been.</summary>
    public string? FaceSplitProblem { get; init; }
    /// <summary>Your character's face paint, when it has one.</summary>
    public RgbaImage? FacePaint { get; init; }
    /// <summary>
    /// The face paint as a skin to paint on, each side of the face on its own (<see cref="FacePaintSkin"/>), when
    /// your character wears a face paint. Not in <see cref="Groups"/>: it is not drawn or picked, only painted.
    /// </summary>
    public SkinGroup? FacePaintSkin { get; init; }
    /// <summary>The skins layers can be placed on: <see cref="Groups"/> and the face paint.</summary>
    public List<SkinGroup> Skins => FacePaintSkin == null ? Groups : Groups.Append(FacePaintSkin).ToList();
    /// <summary>Customize+ was loaded when the body was read.</summary>
    public bool CustomizePlus { get; init; }
    /// <summary>The face was read with Customize+ asked for (the setting at the time).</summary>
    public bool FaceWithCustomizePlus { get; init; }
}
