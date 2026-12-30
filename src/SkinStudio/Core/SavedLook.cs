using System;
using System.Collections.Generic;
using System.Linq;

namespace SkinStudio.Core;

/// <summary>What a saved look can be given to on its own each time a new one is added. They are saved by number: new ones go last.</summary>
public enum LookUse
{
    Scar,
    Glow,
    PaintedColour,
    PaintedRelief,
    Picture,
    PictureRelief,
    PaintedShine,
    PictureShine,
    Wet,
    Glossy,
    Satin,
    Matte,
    Text,
    Sigil,
    SigilScar,
    WetSkin,
    Makeup,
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

/// <summary>All the settings of a layer or a group but where it is, that the user keeps for others.</summary>
public sealed class SavedLook
{
    public string Name { get; set; } = string.Empty;
    /// <summary>One for each layer it was taken from, with nothing but its kind and its look.</summary>
    public List<Layer> Parts { get; set; } = new();
    /// <summary>False in those of 1.3.0, which only had what the Look tab shows.</summary>
    public bool Full { get; set; }
    /// <summary>Only when it was taken from something painted by hand.</summary>
    public SavedBrush? Brush { get; set; }
    /// <summary>What it is given to as soon as it is added, or null.</summary>
    public LookUse? NewOnes { get; set; }

    public static SavedLook Of(string name, IReadOnlyList<Layer> layers, SavedBrush brush) => new()
    {
        Name = name,
        Full = true,
        Parts = layers.Select(l =>
        {
            var part = new Layer { Id = Guid.Empty, Kind = l.Kind };
            Copy(l, part);
            CopyRest(l, part);
            CopyPicture(l, part);
            CopyOnBody(l, part);
            part.PaintValue = l.PaintValue;
            part.Painted = l.Painted;
            part.Makeup = l.Makeup;
            part.Mode = l.Mode;
            part.Tiled = l.Tiled;
            part.TileSize = l.TileSize;
            // How it is written, and not what it says.
            part.Text = l.Text is { } text ? text with { Text = string.Empty } : null;
            return part;
        }).ToList(),
        Brush = layers.Any(l => l.Painted) ? brush : null,
    };

    /// <summary>Whether it has something for every one of the layers.</summary>
    public bool Fits(IReadOnlyList<Layer> layers) => layers.Count > 0 && layers.All(l => Parts.Any(p => p.Kind == l.Kind));

    public bool SameKinds(SavedLook other) => Parts.Select(p => p.Kind).ToHashSet().SetEquals(other.Parts.Select(p => p.Kind));

    /// <summary>Gives each layer the look of the one of its kind: the first to the first, the second to the second…</summary>
    /// <param name="added">They are being added: what was chosen to add them stays, and they also take how to go on the body.</param>
    public void ApplyTo(IReadOnlyList<Layer> layers, bool added = false)
    {
        foreach (var kind in layers.GroupBy(l => (l.Kind, l.Makeup)))
        {
            var parts = Parts.Where(p => p.Kind == kind.Key.Kind).ToList();
            // The eyes take after the eyes, and the lips after the lips.
            if (kind.Key.Makeup != MakeupPart.None && parts.Any(p => p.Makeup != MakeupPart.None))
                parts.RemoveAll(p => p.Makeup != kind.Key.Makeup);
            if (parts.Count == 0)
                continue;
            var n = 0;
            foreach (var l in kind)
            {
                var part = parts[Math.Min(n++, parts.Count - 1)];
                if (added && l.Kind == LayerKind.Material && part.Finish != l.Finish)
                    continue;
                LayerCheck.Repair(part);
                var channel = l.Channel;
                Copy(part, l);
                // Each layer of a make-up's shine is one channel of it.
                if (l.Makeup != MakeupPart.None)
                    l.Channel = channel;
                if (Full)
                {
                    CopyRest(part, l);
                    if (!l.Painted && !part.Painted && l.Text == null && part.Text == null && l.PatternId.Length == 0)
                        CopyPicture(part, l);
                    if (l.Tiled && part.Tiled)
                        l.TileSize = part.TileSize;
                    if (added && l.Mode == PlacementMode.Projected && part.Mode == PlacementMode.Projected)
                        CopyOnBody(part, l);
                    if (l.Text is { } text && part.Text is { } style)
                        l.Text = style with { Text = text.Text };
                }
                // The colour its brush paints: a picture has none.
                if (l.Painted && l.Kind == LayerKind.Color && part.PaintValue is { } colour)
                    l.PaintValue = colour;
            }
        }
    }

    /// <summary>What new ones like these are, or null when they are not something that is added as it is: a folder of several things, or one layer of a scar.</summary>
    public static LookUse? UseOf(IReadOnlyList<Layer> layers)
    {
        if (layers.Count == 0 || layers.Any(l => l.Restores))
            return null;
        if (layers.All(l => l.Makeup != MakeupPart.None))
            return LookUse.Makeup;
        if (layers.All(l => l.PatternId.Length > 0 || l.Kind == LayerKind.Material))
            return LookUse.WetSkin;
        if (layers.Count > 1)
            return LayerGroups.PaintedTogether(layers) && layers.Any(l => l is { Painted: true, Kind: LayerKind.Color }) && layers.Any(l => l is { Painted: true, Kind: LayerKind.Normal })
                ? LookUse.Scar : null;
        var l = layers[0];
        if (l.LinkId.Length > 0)
            return null;
        if (l.Text != null)
            return LookUse.Text;
        return l.Kind switch
        {
            LayerKind.Color when !l.Painted => l.Made is LookUse.Sigil or LookUse.SigilScar ? l.Made : LookUse.Picture,
            LayerKind.Color => l.Glow > 0 ? LookUse.Glow : LookUse.PaintedColour,
            LayerKind.Normal => l.Painted ? LookUse.PaintedRelief : LookUse.PictureRelief,
            LayerKind.Mask when !l.Painted => LookUse.PictureShine,
            LayerKind.Mask => l.Made is LookUse.Wet or LookUse.Glossy or LookUse.Satin or LookUse.Matte ? l.Made : LookUse.PaintedShine,
            _ => null,
        };
    }

    /// <summary>What the Look tab shows.</summary>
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

    /// <summary>The adjustments, which came after 1.3.0.</summary>
    private static void CopyRest(Layer from, Layer to)
    {
        to.Hue = from.Hue;
        to.Saturation = from.Saturation;
        to.Brightness = from.Brightness;
        to.Contrast = from.Contrast;
        to.EdgeFade = from.EdgeFade;
        to.FadeAmount = from.FadeAmount;
        to.FadeAngle = from.FadeAngle;
        to.Age = from.Age;
    }

    /// <summary>How a picture from a file is read.</summary>
    private static void CopyPicture(Layer from, Layer to)
    {
        to.RemoveColor = from.RemoveColor;
        to.KeyColor = from.KeyColor;
        to.KeyTolerance = from.KeyTolerance;
        to.InvertMask = from.InvertMask;
        to.OpenGlNormal = from.OpenGlNormal;
        to.FromHeight = from.FromHeight;
        to.Guide = from.Guide;
    }

    /// <summary>How a layer placed on the body goes on it, wherever that is.</summary>
    private static void CopyOnBody(Layer from, Layer to)
    {
        to.Wrap = from.Wrap;
        to.MaxAngle = from.MaxAngle;
        to.Reach = from.Reach;
        to.OneSide = from.OneSide;
        to.Symmetric = from.Symmetric;
    }
}
