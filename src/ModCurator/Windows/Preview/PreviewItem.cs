using System;
using System.Collections.Generic;
using Dalamud.Interface.Textures.TextureWraps;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>One change in a preview: what it is, what it is now and what it will be.</summary>
public sealed class PreviewItem
{
    public required string Label { get; init; }
    public string From { get; init; } = string.Empty;
    /// <summary>The result. Editable when the request allows it.</summary>
    public string To { get; set; } = string.Empty;
    /// <summary>Extra information shown on hover (and searched by the filter).</summary>
    public string Note { get; init; } = string.Empty;
    /// <summary>Something may go wrong with this change (e.g. a name clash); shown with a warning sign.</summary>
    public bool Warn { get; init; }
    public bool Selected { get; set; } = true;
    public object? Tag { get; init; }
    /// <summary>A picture for the gallery view (e.g. a design's card picture), or null.</summary>
    public Func<IDalamudTextureWrap?>? Picture { get; init; }
}
