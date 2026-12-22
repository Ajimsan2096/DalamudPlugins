using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using SkinStudio.Core;

namespace SkinStudio;

/// <summary>Saved settings and the current project (its layers).</summary>
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>"en", "es", "de", "fr" or "ja"; empty = follow Dalamud's language.</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>No spinning or pulsing: busy signs and the tour's highlight stay still.</summary>
    public bool ReduceMotion { get; set; }

    /// <summary>
    /// The plugin version whose changes were last shown (see <c>Shared/Changelog</c>); empty for a new install or
    /// someone who used the plugin before the changelog existed.
    /// </summary>
    public string LastChangelogVersion { get; set; } = string.Empty;

    public List<Layer> Layers { get; set; } = new();

    public const float DefaultLeftPanelWidth = 360f;
    /// <summary>Width of the left panel (skins, layers, settings), in unscaled pixels; dragged with the bar beside it.</summary>
    public float LeftPanelWidth { get; set; } = DefaultLeftPanelWidth;

    /// <summary>Show the result on your character while you edit (a temporary Penumbra mod).</summary>
    public bool LivePreview { get; set; } = true;
    /// <summary>1 = full size, 2 = half, 4 = quarter: smaller preview textures update faster.</summary>
    public int PreviewDivisor { get; set; } = 2;

    public bool ShowWireframe { get; set; } = true;
    /// <summary>How strongly the UV layout shows over the texture (0.1–1).</summary>
    public float WireOpacity { get; set; } = 1f;
    /// <summary>Parts whose UV layout is hidden on the texture view (clicked off in its legend).</summary>
    public List<Body.BodySlot> HiddenWireSlots { get; set; } = new();
    /// <summary>
    /// On the relief and shine views, what the colour layers painted is drawn over the texture (to trace a tattoo, a
    /// photo of a wound or a scar's colour while painting its relief).
    /// </summary>
    public bool ColourOnTop { get; set; } = true;
    /// <summary>How strongly the colour shows over the relief and shine views (0.1–1).</summary>
    public float ColourOnTopOpacity { get; set; } = 0.6f;

    /// <summary>Shape the face like your character's with Customize+ (read from the skeleton when the body is read).</summary>
    public bool FaceWithCustomizePlus { get; set; } = true;
    /// <summary>
    /// Each side of the face gets its own texture (<see cref="Body.FaceSplit"/>), so paint, scars and stickers stay on
    /// the side they are put on. Off: the game's face as it is, everything on it shows on both sides.
    /// </summary>
    public bool SplitFaceSides { get; set; } = true;
    /// <summary>The 3D view shows your character's hair, tail and ears.</summary>
    public bool Show3DHair { get; set; } = true;
    /// <summary>The 3D view colours the skin, eyes and hair with your character's colours (skin tone, lips, face paint…).</summary>
    public bool Show3DColors { get; set; } = true;
    /// <summary>What the 3D view shows: 0 the whole character, 1 the body without the head, 2 the head alone.</summary>
    public int Show3DPart { get; set; }

    /// <summary>Eraser and brush: size in screen pixels, softness (0 hard – 1 soft) and strength of one stroke.</summary>
    public float BrushSize { get; set; } = 24f;
    public float BrushSoftness { get; set; } = 0.5f;
    public float BrushStrength { get; set; } = 1f;
    /// <summary>The brush's tip (round, airbrush, pencil, spray, chalk), for the brush and the eraser.</summary>
    public BrushTip BrushTip { get; set; } = BrushTip.Round;
    /// <summary>The imported picture tip the picture brush uses (<see cref="SkinStudio.Services.BrushLibrary"/>).</summary>
    public string BrushStampId { get; set; } = string.Empty;
    /// <summary>Airbrush: how much each pass adds (0.02–1).</summary>
    public float BrushFlow { get; set; } = 0.15f;
    /// <summary>Painted layers: the share of each stroke at both ends that narrows to a point (0–0.5).</summary>
    public float BrushTaper { get; set; }
    /// <summary>The colour the brush paints on a painted colour layer.</summary>
    public System.Numerics.Vector4 BrushColor { get; set; } = new(0.12f, 0.1f, 0.1f, 1f);
    /// <summary>The brush on a painted relief layer: true raises the skin, false sinks it.</summary>
    public bool BrushRaises { get; set; } = true;
    /// <summary>The value the brush paints on a painted shine layer (0 matte … 1 shiny).</summary>
    public float BrushShine { get; set; } = 1f;
    /// <summary>The brush and the eraser also paint the same spot on the other side of the body (left ↔ right).</summary>
    public bool BrushMirror { get; set; }
    /// <summary>Layers snap to the texture's edges and centre, and to each other, on the flat texture view.</summary>
    public bool Snap { get; set; } = true;
    /// <summary>The transform panel beside the window (move, turn, size, shrink and bend the selected layer) is open.</summary>
    public bool TransformBarOpen { get; set; } = true;

    /// <summary>Small skin textures are painted enlarged, up to 4096 (see <see cref="WorkSize"/>).</summary>
    public bool SharpTextures { get; set; } = true;

    /// <summary>See <see cref="BakeOptions.GameNormalGreenDown"/>.</summary>
    public bool GameNormalGreenDown { get; set; } = true;

    public string ModName { get; set; } = "My skin";
    public string ModAuthor { get; set; } = string.Empty;
    public bool EnableAfterSave { get; set; } = true;
    /// <summary>Also write a .pmp file (to share the mod) in this folder; empty = don't.</summary>
    public string PmpFolder { get; set; } = string.Empty;
    public string LastImageFolder { get; set; } = string.Empty;
    /// <summary>The mod folder (in Penumbra's mod directory) the project was last saved to or opened from.</summary>
    public string LastSavedFolder { get; set; } = string.Empty;
    /// <summary>The guided tour was offered (taken, skipped or declined): it is not offered again by itself.</summary>
    public bool TourOffered { get; set; }
}
