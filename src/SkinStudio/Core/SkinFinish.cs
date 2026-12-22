using System;
using System.Collections.Generic;

namespace SkinStudio.Core;

public static class SkinFinish
{
    public const uint TileIndex = 0x4255F2F4;
    public const uint TileScale = 0x2E60B071;
    public const uint TileAlpha = 0x12C6AC9F;

    public const float DropsTile = 63f;
    public const float DefaultRepeat = 200f;
    public const float FaceRepeat = 20f;
    public const float RepeatMin = 10f, RepeatMax = 800f;

    public const string Credit = "[SB] Wet Skin for Bibo+ by skateboards (ko-fi.com/sbxiv)";

    public static float RepeatFor(bool face) => face ? FaceRepeat : DefaultRepeat;
    public static float DefaultStrength(FinishKind finish) => finish == FinishKind.Wet ? 0.5f : 1f;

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
