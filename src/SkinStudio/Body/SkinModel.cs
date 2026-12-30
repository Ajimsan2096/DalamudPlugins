using System.Collections.Generic;
using System.Linq;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

public sealed class SkinTexture
{
    public required string GamePath { get; init; }
    public required string Source { get; init; }
    public required TextureRole Role { get; init; }
    public required RgbaImage Image { get; init; }
    public bool Overlay { get; init; }

    public string FileName => System.IO.Path.GetFileName(GamePath);
}

public sealed record SkinMaterial(string GamePath, string Source, byte[] Data);

public sealed class SkinPart
{
    public required BodySlot Slot { get; init; }
    public required string ModelGamePath { get; init; }
    public required string ModelSource { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    public bool FromGear { get; init; }
    public bool GameBodyUnderGear { get; set; }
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
    FacePaint,
}

public sealed class SkinGroup
{
    public required string Key { get; init; }
    public SkinTexture? Diffuse { get; init; }
    public SkinTexture? Normal { get; init; }
    public SkinTexture? Mask { get; init; }
    public required List<SkinPart> Parts { get; init; }
    public List<SkinMaterial> Materials { get; init; } = new();

    public SkinTexture? TextureFor(LayerKind kind) => kind switch
    {
        LayerKind.Color => Diffuse,
        LayerKind.Normal => Normal,
        _ => Mask,
    };

    public IEnumerable<BakeSurface> Surfaces => Parts.SelectMany(p => p.Surfaces);

    private UvLayout? layout;
    public UvLayout Layout => layout ??= UvLayout.Of(Surfaces);

    public IEnumerable<BodySlot> Slots => Parts.Select(p => p.Slot).Distinct().OrderBy(s => s);

    public bool SidesSplit => FaceSplit.IsSplit(Key);

    public bool IsFace => Parts.Count > 0 && Parts.All(p => p.Slot == BodySlot.Face);
}

public enum LookSource
{
    Face,
    Hair,
    Tail,
    Ears,
}

public sealed class LookPart
{
    public required LookSource Source { get; init; }
    public required string ModelGamePath { get; init; }
    public required string MaterialGamePath { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    public required LookMaterial Material { get; init; }
    public EyeSide Side { get; init; }
}

public sealed class BodyScan
{
    public required List<SkinGroup> Groups { get; init; }
    public required List<string> Notes { get; init; }
    public List<string> Details { get; init; } = new();
    public required System.Guid Collection { get; init; }
    public required string CollectionName { get; init; }

    public SkinGroup? Face => Groups.FirstOrDefault(g => g.IsFace);
    public FaceShape FaceShape => Face?.Parts.Select(p => p.Shape).DefaultIfEmpty().Max() ?? FaceShape.AsModelled;
    public List<LookPart> Look { get; init; } = new();
    public CharacterColors? Colors { get; init; }
    public string? MainFaceKey { get; init; }
    public FaceSplit? FaceSplit { get; init; }
    public string? FaceSplitProblem { get; init; }
    public RgbaImage? FacePaint { get; init; }
    public SkinGroup? FacePaintSkin { get; init; }
    public List<SkinGroup> Skins => FacePaintSkin == null ? Groups : Groups.Append(FacePaintSkin).ToList();
    /// <summary>Its model, to bring its layers to another body later.</summary>
    public BodyShape? Shape { get; init; }
    public bool CustomizePlus { get; init; }
    public bool FaceWithCustomizePlus { get; init; }
    /// <summary>A sculpt mod changes the face's model, but the game's own is shown (<see cref="PlainFace"/>).</summary>
    public bool PlainFace { get; init; }
    public string? PlainFaceProblem { get; init; }

    /// <summary>The mods saved with Body Studio that were on, or were saved since.</summary>
    public List<SavedMod> SavedMods { get; init; } = new();
    /// <summary>Those that were off while the skin was read.</summary>
    public HashSet<string> Aside { get; init; } = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the skin was read without this project's own mods, and with every other one.</summary>
    public bool Fits(ProjectIdentity project) => SavedMods.All(m => project.Replaces(m) == Aside.Contains(m.Folder));

    /// <summary>A mod was saved on the skin that was read: it is over that skin, not in it.</summary>
    public void Saved(SavedMod mod)
    {
        SavedMods.RemoveAll(m => string.Equals(m.Folder, mod.Folder, System.StringComparison.OrdinalIgnoreCase));
        SavedMods.Add(mod);
        Aside.Add(mod.Folder);
    }
}
