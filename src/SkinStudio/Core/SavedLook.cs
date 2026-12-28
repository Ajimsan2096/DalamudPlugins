using System;
using System.Collections.Generic;
using System.Linq;

namespace SkinStudio.Core;

/// <summary>What a saved look can be given to on its own each time a new one is added.</summary>
public enum LookUse
{
    Scar,
    Glow,
    PaintedColour,
    PaintedRelief,
    Picture,
    PictureRelief,
}

/// <summary>The brush that went with a look. What is mirrored, smudged or blurred is not part of it.</summary>
public sealed record SavedBrush
{
    public BrushTip Tip { get; init; } = BrushTip.Round;
    public string StampId { get; init; } = string.Empty;
    public float Size { get; init; } = 24f;
    public float Softness { get; init; } = 0.5f;
    public float Strength { get; init; } = 1f;
    public float Flow { get; init; } = 0.15f;
    public float Taper { get; init; }
    public bool Raises { get; init; } = true;
    public float Shine { get; init; } = 1f;
    public System.Numerics.Vector4 Colour { get; init; } = new(0.12f, 0.1f, 0.1f, 1f);
}

/// <summary>The settings of a layer or a group (opacity, strength, colour…) that the user keeps for others.</summary>
public sealed class SavedLook
{
    public string Name { get; set; } = string.Empty;
    /// <summary>One for each layer it was taken from, with nothing but its kind and its look.</summary>
    public List<Layer> Parts { get; set; } = new();
    /// <summary>Only when it was taken from something painted by hand.</summary>
    public SavedBrush? Brush { get; set; }
    /// <summary>What it is given to as soon as it is added, or null.</summary>
    public LookUse? NewOnes { get; set; }

    public static SavedLook Of(string name, IReadOnlyList<Layer> layers, SavedBrush brush) => new()
    {
        Name = name,
        Parts = layers.Select(l =>
        {
            var part = new Layer { Id = Guid.Empty, Kind = l.Kind };
            Copy(l, part);
            part.PaintValue = l.PaintValue;
            return part;
        }).ToList(),
        Brush = layers.Any(l => l.Painted) ? brush : null,
    };

    /// <summary>Whether it has something for every one of the layers.</summary>
    public bool Fits(IReadOnlyList<Layer> layers) => layers.Count > 0 && layers.All(l => Parts.Any(p => p.Kind == l.Kind));

    public bool SameKinds(SavedLook other) => Parts.Select(p => p.Kind).ToHashSet().SetEquals(other.Parts.Select(p => p.Kind));

    /// <summary>Gives each layer the look of the one of its kind: the first to the first, the second to the second…</summary>
    public void ApplyTo(IReadOnlyList<Layer> layers)
    {
        foreach (var kind in layers.GroupBy(l => l.Kind))
        {
            var parts = Parts.Where(p => p.Kind == kind.Key).ToList();
            if (parts.Count == 0)
                continue;
            var n = 0;
            foreach (var l in kind)
            {
                var part = parts[Math.Min(n++, parts.Count - 1)];
                LayerCheck.Repair(part);
                Copy(part, l);
                // The colour its brush paints: a picture has none.
                if (l.Painted && l.Kind == LayerKind.Color && part.PaintValue is { } colour)
                    l.PaintValue = colour;
            }
        }
    }

    /// <summary>What new ones like these are, or null when they come with settings of their own (text, shine, patterns).</summary>
    public static LookUse? UseOf(IReadOnlyList<Layer> layers)
    {
        if (layers.Count > 1)
            return LayerGroups.PaintedTogether(layers) && layers.Any(l => l is { Painted: true, Kind: LayerKind.Color }) && layers.Any(l => l is { Painted: true, Kind: LayerKind.Normal })
                ? LookUse.Scar : null;
        if (layers.Count == 0 || layers[0] is not { Text: null, Tiled: false, PatternId.Length: 0, LinkId.Length: 0 } l)
            return null;
        return l.Kind switch
        {
            LayerKind.Color => !l.Painted ? LookUse.Picture : l.Glow > 0 ? LookUse.Glow : LookUse.PaintedColour,
            LayerKind.Normal => l.Painted ? LookUse.PaintedRelief : LookUse.PictureRelief,
            _ => null,
        };
    }

    /// <summary>How it looks, and nothing about where it is, what its picture is or how that picture has to be read.</summary>
    private static void Copy(Layer from, Layer to)
    {
        to.Opacity = from.Opacity;
        to.Blend = from.Blend;
        to.Tint = from.Tint;
        to.TintMode = from.TintMode;
        to.Solidity = from.Solidity;
        to.InkRelief = from.InkRelief;
        to.ReliefFrom = from.ReliefFrom;
        to.ReliefSinks = from.ReliefSinks;
        to.Glow = from.Glow;
        to.GlowFrom = from.GlowFrom;
        to.GlowOnly = from.GlowOnly;
        to.GlowColour = from.GlowColour;
        to.GlowPower = from.GlowPower;
        to.Strength = from.Strength;
        to.Paint = from.Paint;
        to.Channel = from.Channel;
        to.WetGloss = from.WetGloss;
        to.WetDarken = from.WetDarken;
        to.Finish = from.Finish;
        to.DetailRepeat = from.DetailRepeat;
        to.FinishStrength = from.FinishStrength;
    }
}
