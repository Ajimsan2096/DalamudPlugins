using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>What a preview shows and what happens when the user applies it.</summary>
public sealed class PreviewRequest
{
    public required string Title { get; init; }
    public string Intro { get; init; } = string.Empty;
    public required List<PreviewItem> Items { get; init; }
    public string LabelHeader { get; init; } = T("Mod", "Mod");
    public string FromHeader { get; init; } = T("Now", "Ahora");
    public string ToHeader { get; init; } = T("After", "Después");
    /// <summary>The "after" column can be edited by hand.</summary>
    public bool Editable { get; init; }
    /// <summary>Text of the apply button; {0} is the number of selected changes.</summary>
    public required string ApplyLabel { get; init; }
    /// <summary>Called with the selected items when the user applies.</summary>
    public required Action<List<PreviewItem>> Apply { get; init; }
    /// <summary>Extra options drawn above the list (e.g. the hair shine level).</summary>
    public Action? Options { get; init; }
    /// <summary>Icon of the title.</summary>
    public FontAwesomeIcon Icon { get; init; } = FontAwesomeIcon.ListAlt;
    /// <summary>The change removes something: the apply button is red.</summary>
    public bool Danger { get; init; }
    /// <summary>Show the items as cards with their picture instead of a list.</summary>
    public bool Gallery { get; init; }
    /// <summary>Disables the apply button while something else runs.</summary>
    public Func<bool>? Busy { get; init; }
}
