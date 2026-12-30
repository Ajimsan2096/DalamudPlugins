using System.Numerics;

namespace DalamudPlugins.Shared.Theme;

public enum ThemeMode
{
    Dalamud,
    Light,
    Dark,
    Own,
}

/// <summary>The colours a person chose for a plugin's windows, saved in its configuration.</summary>
public sealed class ThemeSettings
{
    public ThemeMode Mode { get; set; } = ThemeMode.Dalamud;
    /// <summary>The own colours have been set once: until then they start from the look at that moment.</summary>
    public bool Chosen { get; set; }
    public Vector4 Background { get; set; }
    public Vector4 Panel { get; set; }
    public Vector4 Text { get; set; }
    public Vector4 Button { get; set; }
    public Vector4 Accent { get; set; }
}
