using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

public enum TextPreset
{
    Ink, FadedInk, OldTattoo, Red, White, FineLine, Hollow, Double, Sticker, Bold, Scar, RaisedScar, HealedScar, FreshScar, OutlineScar, Brand, Carved, Gold, RoseGold, Silver, Holo, Fire, Ice, Blood, Neon, NeonBlue, Toxic, Sunset, Sakura, Galaxy,
    Candy, Shadowed, Retro, Stamp,
}

/// <summary>Looks ready to use, for any font.</summary>
public static class TextPresets
{
    public static IReadOnlyDictionary<TextPreset, TextLook> All { get; } = new Dictionary<TextPreset, TextLook>
    {
        [TextPreset.Ink] = new(),
        [TextPreset.FadedInk] = new() { Fill = Flat(0x2B3440) with { Opacity = 0.78f }, Glow = Light(0x2B3440, 0.25f, 4) },
        [TextPreset.OldTattoo] = new() { Fill = Flat(0x26352F) with { Opacity = 0.85f }, Glow = Light(0x2F5A50, 0.35f, 5), Wear = Worn(0.35f, 0.25f, 0.35f) },
        [TextPreset.Red] = new() { Fill = Flat(0xA3121F) },
        [TextPreset.White] = new() { Fill = Flat(0xFBF3EC) with { Opacity = 0.9f } },
        [TextPreset.FineLine] = Hollow(0x111114, 1.2f, StrokePlace.Centre),
        [TextPreset.Hollow] = Hollow(0x111114, 3.5f, StrokePlace.Centre),
        [TextPreset.Double] = new() { Fill = Flat(0x111114), Stroke = Line(0xF6EDE4, 2.5f), Stroke2 = Line(0x111114, 5f) },
        [TextPreset.Sticker] = new() { Fill = Flat(0xE8447A), Stroke = Line(0xFFFFFF, 6f), Shadow = Dark(0x000000, 0.45f, 5, 5) },
        [TextPreset.Bold] = new() { Fill = Down(0xF2C230, 0xD9591C), Stroke = Line(0x111114, 5f) },
        [TextPreset.Scar] = new()
        {
            Fill = Flat(0xE8A9A0) with { Opacity = 0.75f }, InnerShadow = Dark(0x9C4A46, 0.45f, 2, 4), Glow = Light(0xC46A62, 0.4f, 6), Bevel = new() { On = true, Size = 4, Soften = 2, LightOpacity = 0.5f, DarkOpacity = 0.35f },
            Wear = Worn(0.4f, 0.05f, 0.4f),
        },
        // Letters as scars: a swollen pale rim, an old faded one, a recent red one, and only the letters' edges, cut.
        [TextPreset.RaisedScar] = new()
        {
            Fill = Flat(0xF2CFC6) with { Opacity = 0.9f }, Glow = Light(0xE9B2A8, 0.5f, 7) with { Spread = 0.1f },
            Bevel = new() { On = true, Size = 5, Soften = 3, LightOpacity = 0.55f, DarkOpacity = 0.25f, Dark = Hex(0x8A4E48) }, Wear = Worn(0.15f, 0f, 0.25f),
        },
        [TextPreset.HealedScar] = new()
        {
            Fill = Flat(0xEFDAD2) with { Opacity = 0.6f }, Glow = Light(0xE6C7BD, 0.25f, 3),
            Bevel = new() { On = true, Size = 2, Soften = 3, LightOpacity = 0.3f, DarkOpacity = 0.12f, Dark = Hex(0x8A5E56) }, Wear = Worn(0.22f, 0.03f, 0.55f),
        },
        [TextPreset.FreshScar] = new()
        {
            Fill = Flat(0xCF6E68) with { Opacity = 0.88f }, InnerShadow = Dark(0x7A2226, 0.5f, 2, 3), Glow = Light(0xD9726B, 0.6f, 10) with { Spread = 0.15f },
            Bevel = new() { On = true, Size = 4, Soften = 1, LightOpacity = 0.45f, DarkOpacity = 0.4f, Dark = Hex(0x5A1418) }, Wear = Worn(0.25f, 0f, 0.3f),
        },
        [TextPreset.OutlineScar] = new()
        {
            Fill = Flat(0xEDB9AE) with { Kind = FillKind.None }, Stroke = Line(0xF0C4BA, 2.5f, StrokePlace.Centre), Glow = Light(0xD99388, 0.4f, 5),
            Bevel = new() { On = true, Size = 2, Soften = 1, LightOpacity = 0.4f, DarkOpacity = 0.25f, Dark = Hex(0x8A4E48) }, Wear = Worn(0.2f, 0f, 0.3f),
        },
        [TextPreset.Brand] = new()
        {
            Fill = Down(0x3A1A14, 0x6E2A1C), InnerShadow = Dark(0x120604, 0.7f, 3, 5), Glow = Light(0xB5382A, 0.55f, 8), Wear = Worn(0.5f, 0.12f, 0.4f),
        },
        [TextPreset.Carved] = new()
        {
            Fill = Flat(0xB98672) with { Opacity = 0.55f }, InnerShadow = Dark(0x2A120C, 0.8f, 4, 5), Bevel = new() { On = true, Kind = BevelKind.Engraved, Size = 4, Soften = 1 },
        },
        [TextPreset.Gold] = Metal(0xFFF3B8, 0xC98A1B, 0xFFE07A, 0x5B3706),
        [TextPreset.RoseGold] = Metal(0xFFE3DA, 0xC9766A, 0xFFC9B8, 0x6B2F2A),
        [TextPreset.Silver] = Metal(0xFFFFFF, 0x8A929C, 0xE8EDF2, 0x3A4048),
        [TextPreset.Holo] = new()
        {
            Fill = Across(0x7DF3FF, 0xC79BFF, 0xFF9FD8), Stroke = Line(0xFFFFFF, 1.5f), Bevel = new() { On = true, Size = 6, Soften = 2, DarkOpacity = 0.2f }, Glow = Light(0xB9A2FF, 0.45f, 9),
        },
        [TextPreset.Fire] = new() { Fill = Down(0xFFE45C, 0xFF7A14, 0xB3120A), Glow = Light(0xFF5A0A, 0.8f, 14), InnerGlow = Light(0xFFF3B0, 0.5f, 4) },
        [TextPreset.Ice] = new()
        {
            Fill = Down(0xF4FCFF, 0x8FD2F5, 0x3C82C4), Stroke = Line(0xEAF9FF, 1.5f), Bevel = new() { On = true, Size = 5, Soften = 1 }, Glow = Light(0x9ADCFF, 0.5f, 10),
        },
        [TextPreset.Blood] = new() { Fill = Down(0xC3141C, 0x4A0206), InnerShadow = Dark(0x200002, 0.7f, 3, 4), Bevel = new() { On = true, Size = 4, Soften = 1, LightOpacity = 0.6f }, Wear = Worn(0.35f, 0f, 0.3f) },
        [TextPreset.Neon] = Tube(0xFFF2FA, 0xFF2E9A),
        [TextPreset.NeonBlue] = Tube(0xF0FCFF, 0x1EA7FF),
        [TextPreset.Toxic] = new() { Fill = Down(0xD8FF4A, 0x2FA31A), Stroke = Line(0x0E2A08, 2.5f), Glow = Light(0x7CFF2B, 0.7f, 14) },
        [TextPreset.Sunset] = new() { Fill = Down(0xFFD36B, 0xFF6F61, 0x7A2A8C) },
        [TextPreset.Sakura] = new() { Fill = Down(0xFFFFFF, 0xFFA9C8, 0xE4588F), Stroke = Line(0xFFFFFF, 2f), Shadow = Dark(0xA02B5C, 0.45f, 3, 5) },
        [TextPreset.Galaxy] = new() { Fill = Across(0x1B1247, 0x7A2BA8, 0x1C7FC4), InnerGlow = Light(0xE9C7FF, 0.6f, 5), Glow = Light(0x8A55FF, 0.6f, 12) },
        [TextPreset.Candy] = new() { Fill = Down(0xFFB3DC, 0xFF4F9E), Stroke = Line(0xFFFFFF, 3f), Stroke2 = Line(0xC21F6B, 6f), Bevel = new() { On = true, Size = 6, Soften = 2, DarkOpacity = 0.25f } },
        [TextPreset.Shadowed] = new() { Fill = Flat(0x111114), Shadow = Dark(0x000000, 0.55f, 9, 7) },
        [TextPreset.Retro] = new() { Fill = Flat(0xF4E3C1), Stroke = Line(0x1F1A17, 3f), Shadow = Dark(0xC2432E, 1f, 9, 0) },
        [TextPreset.Stamp] = new() { Fill = Flat(0x9B1C22) with { Opacity = 0.9f }, Wear = Worn(0.55f, 0.45f, 0.5f) },
    };

    private static Vector3 Hex(int rgb) => new((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

    private static TextFill Flat(int colour) => new() { Colour = Hex(colour) };

    private static TextFill Down(int top, int bottom) => new() { Kind = FillKind.Linear, Colour = Hex(top), End = Hex(bottom) };

    private static TextFill Down(int top, int middle, int bottom) => Down(top, bottom) with { HasMiddle = true, Middle = Hex(middle) };

    private static TextFill Across(int left, int middle, int right) => Down(left, middle, right) with { Angle = 0 };

    private static TextStroke Line(int colour, float size, StrokePlace place = StrokePlace.Outside) => new() { On = true, Colour = Hex(colour), Size = size, Place = place };

    private static TextGlow Light(int colour, float opacity, float size) => new() { On = true, Colour = Hex(colour), Opacity = opacity, Size = size };

    private static TextShadow Dark(int colour, float opacity, float distance, float size) => new() { On = true, Colour = Hex(colour), Opacity = opacity, Distance = distance, Size = size };

    private static TextWear Worn(float rough, float missing, float grain) => new() { On = true, Rough = rough, Missing = missing, Grain = grain };

    private static TextLook Hollow(int colour, float size, StrokePlace place) => new() { Fill = Flat(colour) with { Kind = FillKind.None }, Stroke = Line(colour, size, place) };

    private static TextLook Metal(int light, int middle, int end, int dark) => new()
    {
        Fill = Down(light, middle, end) with { PerLine = true }, Stroke = Line(dark, 1.5f), Bevel = new() { On = true, Size = 5, Depth = 1.2f, Soften = 0.5f, Dark = Hex(dark) },
    };

    private static TextLook Tube(int core, int light) => new() { Fill = Flat(core), InnerGlow = Light(light, 0.7f, 3), Glow = Light(light, 0.95f, 16) with { Spread = 0.15f } };
}
