using DalamudPlugins.Shared.Textures;
using System;
using System.Numerics;
using Newtonsoft.Json;

namespace SkinStudio.Core;

/// <summary>
/// What a layer changes: the colour of the skin, its relief (normal map), one channel of its mask texture (shine), or
/// the settings of the skin's material (wet or oily skin: <see cref="SkinFinish"/>), which needs no picture.
/// </summary>
public enum LayerKind
{
    Color,
    Normal,
    Mask,
    Material,
}

/// <summary>The look a material layer gives the whole skin (see <see cref="SkinFinish"/>).</summary>
public enum FinishKind
{
    /// <summary>Tiny drops of water all over (the game's own droplet detail), shiny.</summary>
    Wet,
    /// <summary>Smooth and glossy all over, like oil.</summary>
    Oily,
}

/// <summary>The channel of the skin's mask texture a mask layer paints.</summary>
public enum MaskChannel
{
    Red,
    Green,
    Blue,
    Alpha,
}

/// <summary>What a mask (shine) layer paints on the skin's mask texture.</summary>
public enum MaskPaint
{
    /// <summary>One channel (<see cref="Layer.Channel"/>) towards the picture's lightness.</summary>
    Channel,
    /// <summary>
    /// Wet skin: red (shine) up and green (roughness) down (<see cref="WetSkin.TargetFor"/>), as much as the picture
    /// covers (its lightness and alpha). Blue and alpha are kept.
    /// </summary>
    Wet,
}

/// <summary>How a colour layer's tint colours its picture.</summary>
public enum TintMode
{
    /// <summary>The picture's colours times the tint: white takes the tint, black stays black.</summary>
    Multiply,
    /// <summary>The tint replaces the picture's colours; only its shape (alpha) is kept: any colour, black included.</summary>
    Replace,
}

/// <summary>How a colour layer mixes with the skin under it.</summary>
public enum BlendMode
{
    Normal,
    Multiply,
    Screen,
    Overlay,
}

/// <summary>What a colour layer's own relief (<see cref="Layer.InkRelief"/>) is made from.</summary>
public enum ReliefSource
{
    /// <summary>The outline of the ink: raised edges, the flat inside left alone (tattoos).</summary>
    Edges,
    /// <summary>Every line and shade of the picture, by its lightness (linework, stitching, skin texture).</summary>
    Detail,
}

/// <summary>Which skins a layer placed on the body (3D) paints: the body, the face or both.</summary>
public enum SkinReach
{
    /// <summary>The one under its centre: the face when its centre is on the face, otherwise the body.</summary>
    Auto,
    Body,
    Face,
    Both,
}

/// <summary>How a layer is placed: flat on the texture (UV) or projected from a point of view onto the body (3D).</summary>
public enum PlacementMode
{
    Uv,
    Projected,
}

/// <summary>
/// One picture or normal map placed on the skin. Saved in the project as it is (the picture by path); the decoded
/// picture is loaded at runtime.
/// </summary>
public sealed class Layer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string ImagePath { get; set; } = string.Empty;
    public LayerKind Kind { get; set; } = LayerKind.Color;
    public bool Visible { get; set; } = true;
    public float Opacity { get; set; } = 1f;

    // ---- colour layers
    public BlendMode Blend { get; set; } = BlendMode.Normal;
    /// <summary>Multiplies the picture (white keeps its colours), or replaces its colour (<see cref="TintMode"/>).</summary>
    public Vector4 Tint { get; set; } = Vector4.One;
    /// <summary>How <see cref="Tint"/> colours the picture: multiplied with its colours, or one colour throughout.</summary>
    public TintMode TintMode { get; set; } = TintMode.Multiply;
    /// <summary>
    /// Colour layers: how solid the picture's soft and faint parts become (1 as it is, up to 8: a faint stroke
    /// becomes nearly opaque; what is fully clear stays clear). See <see cref="Solidify"/>.
    /// </summary>
    public float Solidity { get; set; } = 1f;

    /// <summary>A coverage (0–1) made more solid: 1 − (1 − a)^solidity.</summary>
    public static float Solidify(float a, float solidity) =>
        solidity <= 1.001f ? a : 1f - MathF.Pow(1f - Math.Clamp(a, 0f, 1f), solidity);
    /// <summary>
    /// Colour layers: the ink is also raised on the skin's relief (normal map), from the picture's ink (0 = off, then from barely there to a deep brand).
    /// It is painted as a relief layer of its own that follows this one everywhere. See <see cref="FromInk"/>.
    /// </summary>
    public float InkRelief { get; set; }
    /// <summary>The range of <see cref="InkRelief"/> offered in the window.</summary>
    public const float InkReliefMin = 0.01f, InkReliefMax = 6f;
    /// <summary>Colour layers: what <see cref="InkRelief"/> is made from.</summary>
    public ReliefSource ReliefFrom { get; set; } = ReliefSource.Edges;
    /// <summary>Colour layers: the relief goes in instead of out (engraved; "shadow depth" for <see cref="ReliefSource.Detail"/>, the dark parts sink).</summary>
    public bool ReliefSinks { get; set; }

    // ---- normal layers
    /// <summary>0 = flat, 1 = as in the picture, up to 2 = twice as deep.</summary>
    public float Strength { get; set; } = 1f;
    /// <summary>The picture is an OpenGL normal map (green up): its green is flipped to match the game.</summary>
    public bool OpenGlNormal { get; set; }
    /// <summary>The picture is a height map (white = raised, black = sunken), turned into relief while painting.</summary>
    public bool FromHeight { get; set; }
    /// <summary>
    /// The relief painted for a colour layer's <see cref="InkRelief"/>: made from the picture's ink (opacity, and
    /// darkness a little) instead of reading it as a normal map. Only made while painting, never saved.
    /// </summary>
    [JsonIgnore]
    public bool FromInk { get; set; }

    // ---- mask layers
    /// <summary>The channel of the skin's mask texture this layer paints.</summary>
    public MaskChannel Channel { get; set; } = MaskChannel.Red;
    /// <summary>Paints the picture's light parts low and its dark parts high.</summary>
    public bool InvertMask { get; set; }
    /// <summary>What this mask layer paints: one channel, or the look of wet skin.</summary>
    public MaskPaint Paint { get; set; } = MaskPaint.Channel;
    /// <summary>
    /// Wet layers: how glossy the wet parts get (0.5 = "[SB] Wet Skin"'s roughness; 1 = none at all, a mirror).
    /// </summary>
    public float WetGloss { get; set; } = WetSkin.DefaultGloss;
    /// <summary>
    /// Wet layers: how much the wet parts darken (mask blue towards <see cref="WetSkin.DarkBlue"/>, as Drenched does);
    /// 0 leaves blue as it was (layers made before this setting existed).
    /// </summary>
    public float WetDarken { get; set; }

    /// <summary>
    /// Painted layers: what this layer's brush paints (a colour, or white for shine), instead of the brush's own
    /// setting; null uses the brush's. Scars keep their own tint this way.
    /// </summary>
    public System.Numerics.Vector4? PaintValue { get; set; }
    /// <summary>
    /// Painted layers painted together: a stroke on one paints all the visible ones of its skin with the same id (a
    /// scar's relief, colour and shine). Empty: painted alone.
    /// </summary>
    public string LinkId { get; set; } = string.Empty;
    /// <summary>
    /// The name of the group of layers sharing <see cref="LinkId"/> (a scar's relief, colour and shine), shown as one
    /// row in the list; the same on every member. Empty: taken from the members' names (see <see cref="LayerGroups.NameOf"/>).
    /// </summary>
    public string LinkName { get; set; } = string.Empty;
    /// <summary>
    /// The group (folder) of the list this layer is in, chosen by you or made by a ready-made effect (glow, shine, wet
    /// skin…): shown and handled with the others of its group, but painted on its own (only <see cref="LinkId"/>
    /// paints layers together). Empty: in the group of its <see cref="LinkId"/>, if any. See <see cref="LayerGroups"/>.
    /// </summary>
    public string GroupId { get; set; } = string.Empty;

    /// <summary>
    /// Colour layers placed flat on the texture: only a guide to trace over (a photo of a wound, a sketch). It is drawn
    /// over the texture in every view of the window (colour, relief, shine) but never painted on the skin nor saved
    /// in the mod's textures. See <see cref="IsGuide"/>.
    /// </summary>
    public bool Guide { get; set; }

    /// <summary>The layer is a guide (<see cref="Guide"/>) where a guide can be: a colour picture flat on the texture.</summary>
    [JsonIgnore]
    public bool IsGuide => Guide && Kind == LayerKind.Color && Mode == PlacementMode.Uv && !Tiled && PatternId.Length == 0;

    // ---- material layers (opacity is how strong the finish is)
    /// <summary>Material layers: wet or oily.</summary>
    public FinishKind Finish { get; set; } = FinishKind.Wet;
    /// <summary>Material layers: how many times the fine detail (the drops) repeats over the skin; more is smaller drops.</summary>
    public float DetailRepeat { get; set; } = SkinFinish.DefaultRepeat;
    /// <summary>
    /// Material layers: how much of the finish replaces the skin's own material settings (0 = the material as it is,
    /// the layer changes nothing; 1 = the finish's values). <see cref="Opacity"/> is the finish's detail strength.
    /// </summary>
    public float FinishStrength { get; set; } = 1f;

    // ---- repeated over the body
    /// <summary>
    /// The picture is a pattern repeated over the whole skin in 3D (projected from the sides, the front and above and
    /// blended, see <see cref="Triplanar"/>), so it fits any body and UV layout without seams, its "down" always down
    /// the body. The layer stays flat on its skin (<see cref="PlacementMode.Uv"/>, covering the texture): its eraser and
    /// brush work on the texture.
    /// </summary>
    public bool Tiled { get; set; }
    /// <summary>Repeated layers: width of one repeat of the picture on the body, in metres (its height follows the picture).</summary>
    public float TileSize { get; set; } = 0.33f;
    /// <summary>The range of <see cref="TileSize"/> offered in the window.</summary>
    public const float TileSizeMin = 0.05f, TileSizeMax = 1.5f;
    /// <summary>The ready-made pattern this layer was made from (<see cref="WetSkin.Pattern.Id"/>), for its credit; empty for your own pictures.</summary>
    public string PatternId { get; set; } = string.Empty;

    // ---- adjustments (applied while painting; the picture file is never changed)
    /// <summary>Colour layers: hue turn in degrees (−180–180).</summary>
    public float Hue { get; set; }
    /// <summary>Colour layers: −1 grey … 0 as it is … 1 twice as vivid.</summary>
    public float Saturation { get; set; }
    /// <summary>Colour layers: −1 darker … 1 lighter.</summary>
    public float Brightness { get; set; }
    /// <summary>Colour layers: −1 flat … 1 strong.</summary>
    public float Contrast { get; set; }
    /// <summary>Soft edges: how far in from the picture's edges it fades (0–0.5 of its size).</summary>
    public float EdgeFade { get; set; }
    /// <summary>Gradient fade: 0 none … 1 gone at the far side.</summary>
    public float FadeAmount { get; set; }
    /// <summary>Gradient fade: the direction it fades towards, in degrees (0 = towards the bottom of the picture, clockwise).</summary>
    public float FadeAngle { get; set; }
    /// <summary>Make one colour of the picture transparent (a white or black background).</summary>
    public bool RemoveColor { get; set; }
    public Vector3 KeyColor { get; set; } = Vector3.One;
    /// <summary>How close to <see cref="KeyColor"/> a colour must be to go (0–1).</summary>
    public float KeyTolerance { get; set; } = 0.15f;
    /// <summary>Aged ink: 0 fresh … 1 old (softer, greyer, a little blurred).</summary>
    public float Age { get; set; }

    /// <summary>Mirror the picture left-right.</summary>
    public bool Mirror { get; set; }

    // ---- placement
    public PlacementMode Mode { get; set; } = PlacementMode.Uv;

    /// <summary>UV placement: the skin (texture set) it is painted on, see <see cref="SkinGroup.Key"/>.</summary>
    public string GroupKey { get; set; } = string.Empty;
    /// <summary>UV placement: centre of the picture in texture space (0–1, top-left origin).</summary>
    public Vector2 Center { get; set; } = new(0.5f, 0.5f);
    /// <summary>UV placement: width and height in texture space.</summary>
    public Vector2 Size { get; set; } = new(0.2f, 0.2f);
    /// <summary>Rotation in radians (clockwise on screen, for both placements).</summary>
    public float Rotation { get; set; }

    /// <summary>
    /// The picture bent into an arc, for both placements: how far one end is turned from the other, in radians (0 =
    /// straight, positive = the ends down, up to <see cref="Bender.Max"/>). Its middle stays where it was. See <see cref="Bender"/>.
    /// </summary>
    public float Bend { get; set; }
    /// <summary>The picture is long from top to bottom: its height bends (and its width is its thickness). Null: from its proportions.</summary>
    public bool? Tall { get; set; }

    /// <summary><see cref="Tall"/>, from the picture's proportions when it was not chosen.</summary>
    [JsonIgnore]
    public bool IsTall => Tall ?? Image is { } img && img.Height > img.Width;

    /// <summary>The bend of a layer flipped left to right: a height bent to one side goes to the other.</summary>
    [JsonIgnore]
    public float FlippedBend => IsTall ? -Bend : Bend;

    /// <summary>How the picture is bent, on its own size (texture units when flat, body units on the body).</summary>
    [JsonIgnore]
    public Bender Bender
    {
        get
        {
            var size = Mode == PlacementMode.Uv ? Size : WorldSize;
            return new Bender(Fixed ? 0f : Bend, IsTall ? size.Y : size.X, IsTall);
        }
    }

    /// <summary>3D placement: where on the body the picture's centre is.</summary>
    public Vector3 Origin { get; set; }
    /// <summary>3D placement: the direction the picture is projected in (from the viewer into the body).</summary>
    public Vector3 Direction { get; set; } = -Vector3.UnitZ;
    /// <summary>3D placement: the picture's "up" before rotation.</summary>
    public Vector3 Up { get; set; } = Vector3.UnitY;
    /// <summary>3D placement: width and height in model units (metres).</summary>
    public Vector2 WorldSize { get; set; } = new(0.15f, 0.15f);
    /// <summary>3D placement: how far in front of and behind the centre the picture reaches (metres).</summary>
    public float Depth { get; set; } = 0.12f;
    /// <summary>3D placement: surfaces turned further than this from the projection (degrees) get nothing.</summary>
    public float MaxAngle { get; set; } = 80f;
    /// <summary>3D placement: rolled around the limb (or waist) under it like a band, instead of projected from one side.</summary>
    public bool Wrap { get; set; }

    /// <summary>
    /// 3D placement: which skins it paints. A sticker on the chest no longer reaches the chin (the face is its own
    /// skin, and its texture is painted separately).
    /// </summary>
    public SkinReach Reach { get; set; } = SkinReach.Auto;

    /// <summary>
    /// 3D placement on the face: painted on one side only, into the face paint (where each side has its own place)
    /// instead of the face's texture, which holds half the face drawn on both halves. Colour only.
    /// </summary>
    public bool OneSide { get; set; }

    /// <summary>
    /// 3D placement: also painted mirrored on the other side of the body (left ↔ right), sharing its picture, settings
    /// and mask. See <see cref="Symmetry"/>.
    /// </summary>
    public bool Symmetric { get; set; }

    /// <summary>
    /// The picture is painted in Body Studio with the brush (a blank canvas over the whole skin texture), not a file
    /// you chose. It is kept in the plugin's folder (<see cref="ImagePath"/>) and in the saved mod like any picture;
    /// each stroke makes a new copy of it, so strokes can be undone.
    /// </summary>
    public bool Painted { get; set; }

    /// <summary>The layer paints a picture (every kind but <see cref="LayerKind.Material"/>, which has none).</summary>
    [JsonIgnore]
    public bool NeedsPicture => Kind != LayerKind.Material;

    /// <summary>
    /// The layer covers its whole skin and is not moved by hand: a repeated pattern (<see cref="Tiled"/>) or a ready-made
    /// pattern painted on the texture it was made for (<see cref="PatternId"/>), or a canvas painted with the brush
    /// (<see cref="Painted"/>). Its eraser and brush still work. A
    /// material layer is fixed too: it changes the whole skin's material, nothing is placed.
    /// </summary>
    [JsonIgnore]
    public bool Fixed => Tiled || PatternId.Length > 0 || Kind == LayerKind.Material || Painted;

    /// <summary>The decoded picture (RGBA), loaded from <see cref="ImagePath"/>.</summary>
    [JsonIgnore]
    public RgbaImage? Image { get; set; }

    /// <summary>What part of the picture shows (eraser and brush); null = all of it. Saved beside the settings.</summary>
    [JsonIgnore]
    public LayerMask? Mask { get; set; }

    /// <summary>Why the picture could not be opened (null while loading or once loaded).</summary>
    [JsonIgnore]
    public string? ImageError { get; set; }

    /// <summary>A copy as a new layer (new id).</summary>
    public Layer Clone()
    {
        var c = (Layer)MemberwiseClone();
        c.Id = Guid.NewGuid();
        c.LinkId = string.Empty; // a copy is painted on its own
        c.LinkName = string.Empty;
        c.GroupId = string.Empty;
        return c;
    }

    /// <summary>A frozen copy for a bake running in the background (same id and picture).</summary>
    public Layer Snapshot() => (Layer)MemberwiseClone();
}
