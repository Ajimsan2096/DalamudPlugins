using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;
using SkinStudio.Core;

namespace SkinStudio;

public sealed record WetChoices(FinishKind? Finish, string Shine, string Drops);

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const float DefaultLayersWidth = 290f, DefaultInspectorWidth = 330f;
    /// <summary>Neon green: skin, make-up and ink are hardly ever this colour.</summary>
    public static readonly Vector3 DefaultBrushCursorColor = new(0.2f, 1f, 0.1f);

    public int Version { get; set; } = 1;

    public string Language { get; set; } = string.Empty;

    public bool ReduceMotion { get; set; }

    public string LastChangelogVersion { get; set; } = string.Empty;
    public ThemeSettings Theme { get; set; } = new();

    public List<Layer> Layers { get; set; } = new();
    public float LayersPanelWidth { get; set; } = DefaultLayersWidth;
    public float InspectorWidth { get; set; } = DefaultInspectorWidth;

    public bool LivePreview { get; set; } = true;
    public int PreviewDivisor { get; set; } = 2;

    public bool ShowWireframe { get; set; } = true;
    public float WireOpacity { get; set; } = 1f;
    public List<Body.BodySlot> HiddenWireSlots { get; set; } = new();
    public bool ColourOnTop { get; set; } = true;
    public float ColourOnTopOpacity { get; set; } = 0.6f;

    public bool FaceWithCustomizePlus { get; set; } = true;
    public bool FaceWithSculpt { get; set; } = true;
    public bool SplitFaceSides { get; set; } = true;
    public bool Show3DHair { get; set; } = true;
    public bool Show3DColors { get; set; } = true;
    public int Show3DPart { get; set; }

    public float BrushSize { get; set; } = 24f;
    public float BrushSoftness { get; set; } = 0.5f;
    public float BrushStrength { get; set; } = 1f;
    public float SmudgeStrength { get; set; } = 0.6f;
    public float BlurStrength { get; set; } = 0.4f;
    public BrushTip BrushTip { get; set; } = BrushTip.Round;
    public string BrushStampId { get; set; } = string.Empty;
    public float BrushFlow { get; set; } = 0.15f;
    public float BrushTaper { get; set; }
    public bool BrushHold { get; set; } = true;
    public Vector4 BrushColor { get; set; } = new(0.12f, 0.1f, 0.1f, 1f);
    public Vector3 BrushCursorColor { get; set; } = DefaultBrushCursorColor;
    public bool BrushRaises { get; set; } = true;
    public float BrushShine { get; set; } = 1f;
    public bool BrushMirror { get; set; }
    /// <summary>Text layers may bring their fonts from the online library.</summary>
    public bool DownloadFonts { get; set; } = true;
    public List<FontChoice> FavouriteFonts { get; set; } = new();
    public List<FontChoice> RecentFonts { get; set; } = new();
    public List<SavedTextLook> TextLooks { get; set; } = new();
    public List<SavedLook> SavedLooks { get; set; } = new();

    /// <summary>What was chosen the last time in the windows that add things.</summary>
    public bool SigilAsScar { get; set; }
    public WetChoices? WetSkin { get; set; }
    public Body.MakeupChoices? Makeup { get; set; }

    public bool Snap { get; set; } = true;

    public TextureSize TextureSize { get; set; } = TextureSize.Sharp;
    /// <summary>What it was until 0.26, only read: settings of then keep the size they had.</summary>
    public bool SharpTextures
    {
        set => TextureSize = value ? TextureSize.Sharp : TextureSize.Original;
    }

    public bool GameNormalGreenDown { get; set; } = true;

    public string ModName { get; set; } = Services.ModFolder.NewProjectName;
    public string ModAuthor { get; set; } = string.Empty;
    public bool EnableAfterSave { get; set; } = true;
    public string PmpFolder { get; set; } = string.Empty;
    public bool PmpWithLayers { get; set; }
    public string LastImageFolder { get; set; } = string.Empty;
    public string LastSavedFolder { get; set; } = string.Empty;
    /// <summary>The layers are as they were saved in a mod or kept in a copy: nothing is lost if others take their place.</summary>
    public bool LayersKept { get; set; }
    /// <summary>The body the layers are placed on.</summary>
    public Body.SavedBody? LayersBody { get; set; }
    public bool TourOffered { get; set; }
}
