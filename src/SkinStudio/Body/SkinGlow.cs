using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

public enum GlowBlock
{
    None,
    NoRelief,
    NoMaterial,
    /// <summary>A Hrothgar's skin: the game keeps the fur where the others can have light.</summary>
    Fur,
}

/// <summary>
/// Skin that gives off light. The game's skin shader has a kind of skin for it: the normal map's alpha says where and how
/// much, and one value of the material says the colour, so a skin has a single one.
/// </summary>
public static class SkinGlow
{
    public const uint ColourId = 0x38A64362;

    /// <summary>The colour as it is chosen and how bright it is; <see cref="Value"/> is what the material holds.</summary>
    public readonly record struct Light(Vector3 Colour, float Power)
    {
        public Vector3 Value => Layer.LightOf(Colour, Power);

        public static Light From(Vector3 value)
        {
            var power = MathF.Max(1f, MathF.Max(value.X, MathF.Max(value.Y, value.Z)));
            return new Light(Vector3.SquareRoot(Vector3.Max(value, Vector3.Zero) / power), Math.Clamp(power, Layer.GlowPowerMin, Layer.GlowPowerMax));
        }
    }

    private static readonly string[] Hrothgar = { "/c1501/", "/c1601/" };

    private sealed record Known(GlowBlock Block, Light? Own);

    private static readonly ConditionalWeakTable<SkinGroup, Known> Skins = new();

    public static GlowBlock Block(SkinGroup skin) => Skins.GetValue(skin, Read).Block;

    /// <summary>The light the skin already has, from the mod it comes from.</summary>
    public static Light? Own(SkinGroup skin) => Skins.GetValue(skin, Read).Own;

    private static Known Read(SkinGroup skin)
    {
        if (skin.Normal == null)
            return new Known(GlowBlock.NoRelief, null);
        if (skin.Materials.Count == 0)
            return new Known(GlowBlock.NoMaterial, null);
        var lights = new List<Vector3?>();
        try
        {
            foreach (var m in skin.Materials)
            {
                var type = MtrlEditor.Keys(m.Data).Where(k => k.Key == MtrlEditor.SkinTypeKey).Select(k => k.Value).FirstOrDefault(MtrlEditor.FaceSkin);
                // Some bodies for other races (TBSE) have the Hrothgar's kind of skin and no fur.
                if (type == MtrlEditor.HrothgarSkin && Hrothgar.Any(race => m.GamePath.Contains(race, StringComparison.OrdinalIgnoreCase)))
                    return new Known(GlowBlock.Fur, null);
                var colour = MtrlEditor.Constants(m.Data).FirstOrDefault(c => c.Id == ColourId).Values;
                lights.Add(type == MtrlEditor.EmissiveSkin && colour is { Length: >= 3 } && new Vector3(colour[0], colour[1], colour[2]) is var v
                           && float.IsFinite(v.X + v.Y + v.Z) && MathF.Max(v.X, MathF.Max(v.Y, v.Z)) > 0f ? v : null);
            }
        }
        catch (Exception)
        {
            return new Known(GlowBlock.NoMaterial, null);
        }
        return new Known(GlowBlock.None, lights.All(l => l != null) ? Light.From(lights[0]!.Value) : null);
    }
}
