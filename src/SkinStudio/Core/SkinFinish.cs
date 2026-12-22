using System;
using System.Collections.Generic;

namespace SkinStudio.Core;

/// <summary>
/// Wet or oily skin through the skin's material (.mtrl), not its textures: the Dawntrail skin shader lays a fine detail
/// normal ("tile") over the whole skin, chosen and scaled by constants of the material. Set to the game's own droplet
/// detail it gives tiny drops of water all over; left on the default detail at full strength it gives a smooth oily
/// gloss. These are the values of "[SB] Wet Skin for Bibo+" by skateboards (used with permission and credit); only
/// these constants change, everything else in your material (textures, colour, other settings) is kept, so it works on
/// any body.
/// </summary>
public static class SkinFinish
{
    /// <summary>g_TileIndex: which of the game's detail normals the skin uses.</summary>
    public const uint TileIndex = 0x4255F2F4;
    /// <summary>g_TileScale: how many times the detail repeats over the texture (u, v).</summary>
    public const uint TileScale = 0x2E60B071;
    /// <summary>g_TileAlpha: how strongly the detail shows.</summary>
    public const uint TileAlpha = 0x12C6AC9F;

    /// <summary>The game's detail normal of water drops.</summary>
    public const float DropsTile = 63f;
    /// <summary>The body's repeat in the mod (the face's is 20: its texture covers a much smaller surface).</summary>
    public const float DefaultRepeat = 200f;
    /// <summary>The face's repeat in the mod.</summary>
    public const float FaceRepeat = 20f;

    /// <summary>The mod's repeat for a skin: the face's texture covers a much smaller surface than the body's.</summary>
    public static float RepeatFor(bool face) => face ? FaceRepeat : DefaultRepeat;
    /// <summary>The range of <see cref="Layer.DetailRepeat"/> offered in the window.</summary>
    public const float RepeatMin = 10f, RepeatMax = 800f;
    /// <summary>The strength (<see cref="Layer.Opacity"/>) a new layer of each finish starts with: the mod's.</summary>
    public static float DefaultStrength(FinishKind finish) => finish == FinishKind.Wet ? 0.5f : 1f;

    public const string Credit = "[SB] Wet Skin for Bibo+ by skateboards (ko-fi.com/sbxiv)";

    /// <summary>
    /// The constants a material layer sets (a value) or removes (null). Wet picks the drops' detail; oily removes the
    /// choice, so the shader's default detail is used, as the mod does.
    /// <para>
    /// The detail's strength (<see cref="Layer.Opacity"/>) goes from the material's own (<paramref name="originalAlpha"/>,
    /// 1 when it has none) towards the finish's by <see cref="Layer.FinishStrength"/>; at 0 nothing changes at all.
    /// (The detail is what keeps skin from looking polished: with none, the skin is at its glossiest.)
    /// </para>
    /// </summary>
    /// <param name="sideBySide">The texture holds both sides of the face side by side: the detail repeats twice as often across it.</param>
    public static IReadOnlyDictionary<uint, float[]?> Constants(Layer l, float? originalAlpha = null, bool sideBySide = false)
    {
        var amount = Math.Clamp(l.FinishStrength, 0f, 1f);
        if (amount <= 0f)
            return new Dictionary<uint, float[]?>();
        var repeat = Math.Clamp(l.DetailRepeat, RepeatMin, RepeatMax);
        var alpha = Math.Clamp(l.Opacity, 0f, 1f);
        if (amount < 1f)
            alpha = (originalAlpha ?? 1f) + (alpha - (originalAlpha ?? 1f)) * amount;
        return new Dictionary<uint, float[]?>
        {
            [TileIndex] = l.Finish == FinishKind.Wet ? new[] { DropsTile } : null,
            [TileScale] = new[] { sideBySide ? repeat * 2 : repeat, repeat },
            [TileAlpha] = new[] { alpha },
        };
    }
}
