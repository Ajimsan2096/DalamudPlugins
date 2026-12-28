using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using Newtonsoft.Json;

namespace SkinStudio.Core;

public enum LayerKind
{
    Color,
    Normal,
    Mask,
    Material,
}

public enum FinishKind
{
    Wet,
    Oily,
}

public enum MaskChannel
{
    Red,
    Green,
    Blue,
    Alpha,
}

public enum MaskPaint
{
    Channel,
    Wet,
}

public enum TintMode
{
    Multiply,
    Replace,
}

public enum BlendMode
{
    Normal,
    Multiply,
    Screen,
    Overlay,
}

public enum ReliefSource
{
    Edges,
    Detail,
}

public enum SkinReach
{
    Auto,
    Body,
    Face,
    Both,
}

public enum GlowSource
{
    Shape,
    LightParts,
}

public enum PlacementMode
{
    Uv,
    Projected,
}

public sealed class Layer
{
    public const float InkReliefMin = 0.01f, InkReliefMax = 6f;
    public const float GlowPowerMin = 0.1f, GlowPowerMax = 20f;
    public const float TileSizeMin = 0.05f, TileSizeMax = 1.5f;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string ImagePath { get; set; } = string.Empty;
    public LayerKind Kind { get; set; } = LayerKind.Color;
    public bool Visible { get; set; } = true;
    public float Opacity { get; set; } = 1f;

    public BlendMode Blend { get; set; } = BlendMode.Normal;
    public Vector4 Tint { get; set; } = Vector4.One;
    public TintMode TintMode { get; set; } = TintMode.Multiply;
    public float Solidity { get; set; } = 1f;

    public static float Solidify(float a, float solidity) =>
        solidity <= 1.001f ? a : 1f - MathF.Pow(1f - Math.Clamp(a, 0f, 1f), solidity);
    public float InkRelief { get; set; }
    public ReliefSource ReliefFrom { get; set; } = ReliefSource.Edges;
    public bool ReliefSinks { get; set; }

    /// <summary>How much light the skin gives off where a colour layer is; 0 is none.</summary>
    public float Glow { get; set; }
    public GlowSource GlowFrom { get; set; } = GlowSource.Shape;
    /// <summary>Only its light is painted, not its colour.</summary>
    public bool GlowOnly { get; set; }
    /// <summary>A skin has one light: that of its topmost layer with light.</summary>
    public Vector3 GlowColour { get; set; } = new(1f, 0.88f, 0.72f);
    public float GlowPower { get; set; } = 1f;
    /// <summary>The part of a colour layer that goes to the light of the skin (the normal map's alpha), only while painting.</summary>
    [JsonIgnore]
    public bool Lights { get; set; }
    /// <summary>How bright the light of such a layer is where it is whole (<see cref="LightFade.Dazzle"/>), only while painting.</summary>
    [JsonIgnore]
    public float Dazzle { get; set; }

    /// <summary>The light as the game's materials hold it: linear, not as colours are chosen.</summary>
    public static Vector3 LightOf(Vector3 colour, float power)
    {
        var c = Vector3.Clamp(colour, Vector3.Zero, Vector3.One);
        return c * c * Math.Clamp(power, GlowPowerMin, GlowPowerMax);
    }

    public float Strength { get; set; } = 1f;
    public bool OpenGlNormal { get; set; }
    public bool FromHeight { get; set; }
    [JsonIgnore]
    public bool FromInk { get; set; }

    public MaskChannel Channel { get; set; } = MaskChannel.Red;
    public bool InvertMask { get; set; }
    public MaskPaint Paint { get; set; } = MaskPaint.Channel;
    public float WetGloss { get; set; } = WetSkin.DefaultGloss;
    public float WetDarken { get; set; }

    public Vector4? PaintValue { get; set; }
    public string LinkId { get; set; } = string.Empty;
    public string LinkName { get; set; } = string.Empty;
    public string GroupId { get; set; } = string.Empty;

    public bool Guide { get; set; }

    [JsonIgnore]
    public bool IsGuide => Guide && Kind == LayerKind.Color && Mode == PlacementMode.Uv && !Tiled && PatternId.Length == 0;

    public FinishKind Finish { get; set; } = FinishKind.Wet;
    public float DetailRepeat { get; set; } = SkinFinish.DefaultRepeat;
    public float FinishStrength { get; set; } = 1f;

    public bool Tiled { get; set; }
    public float TileSize { get; set; } = 0.33f;
    public string PatternId { get; set; } = string.Empty;

    public float Hue { get; set; }
    public float Saturation { get; set; }
    public float Brightness { get; set; }
    public float Contrast { get; set; }
    public float EdgeFade { get; set; }
    public float FadeAmount { get; set; }
    public float FadeAngle { get; set; }
    public bool RemoveColor { get; set; }
    public Vector3 KeyColor { get; set; } = Vector3.One;
    public float KeyTolerance { get; set; } = 0.15f;
    public float Age { get; set; }

    public bool Mirror { get; set; }

    public PlacementMode Mode { get; set; } = PlacementMode.Uv;

    public string GroupKey { get; set; } = string.Empty;
    /// <summary>The layout (<see cref="UvLayout.Id"/>) it was placed on, while it is not the one of its skin. Empty when it is.</summary>
    public string From { get; set; } = string.Empty;
    public Vector2 Center { get; set; } = new(0.5f, 0.5f);
    public Vector2 Size { get; set; } = new(0.2f, 0.2f);
    public float Rotation { get; set; }

    public float Bend { get; set; }
    public bool? Tall { get; set; }

    [JsonIgnore]
    public bool IsTall => Tall ?? Image is { } img && img.Height > img.Width;

    [JsonIgnore]
    public float FlippedBend => IsTall ? -Bend : Bend;

    [JsonIgnore]
    public Bender Bender
    {
        get
        {
            var size = Mode == PlacementMode.Uv ? Size : WorldSize;
            return new Bender(Fixed ? 0f : Bend, IsTall ? size.Y : size.X, IsTall);
        }
    }

    public Vector3 Origin { get; set; }
    public Vector3 Direction { get; set; } = -Vector3.UnitZ;
    public Vector3 Up { get; set; } = Vector3.UnitY;
    public Vector2 WorldSize { get; set; } = new(0.15f, 0.15f);
    public float Depth { get; set; } = 0.12f;
    public float MaxAngle { get; set; } = 80f;
    public bool Wrap { get; set; }

    public SkinReach Reach { get; set; } = SkinReach.Auto;

    public bool OneSide { get; set; }

    public bool Symmetric { get; set; }

    public bool Painted { get; set; }

    /// <summary>Its picture is the skin without what is to be erased from it: where the layer shows, it takes the place of all the texture had, not only of its colour.</summary>
    public bool Restores { get; set; }

    /// <summary>What a text layer says and how: its picture is drawn from it. Null in the rest.</summary>
    public TextStyle? Text { get; set; }
    /// <summary>The text its picture was drawn from. Another than that of <see cref="Text"/>: it is to be drawn again.</summary>
    public string TextKey { get; set; } = string.Empty;
    /// <summary>What its picture takes, in sizes of the letters.</summary>
    public Vector2 TextSize { get; set; }

    /// <summary>What it was added as, when its kind alone doesn't tell.</summary>
    public LookUse? Made { get; set; }

    /// <summary>What this layer is in an imported make-up.</summary>
    public MakeupPart Makeup { get; set; }

    [JsonIgnore]
    public bool NeedsPicture => Kind != LayerKind.Material;

    [JsonIgnore]
    public bool Fixed => Tiled || PatternId.Length > 0 || Kind == LayerKind.Material || Painted || Restores;

    [JsonIgnore]
    public RgbaImage? Image { get; set; }

    [JsonIgnore]
    public LayerMask? Mask { get; set; }

    [JsonIgnore]
    public string? ImageError { get; set; }

    /// <summary>It was placed on another body, and nobody has looked at it on this one yet.</summary>
    [JsonIgnore]
    public bool CheckPlace { get; set; }

    public Layer Clone()
    {
        var c = (Layer)MemberwiseClone();
        c.Id = Guid.NewGuid();
        c.LinkId = string.Empty;
        c.LinkName = string.Empty;
        c.GroupId = string.Empty;
        return c;
    }

    /// <summary>Leaves the picture as one like any other, that no longer changes with its text.</summary>
    public void FixText() => (Text, TextKey, TextSize) = (null, string.Empty, Vector2.Zero);

    public Layer Snapshot() => (Layer)MemberwiseClone();
}
