using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace ModCurator.Windows;

/// <summary>
/// The look shared by every window: the palette, scaling, and the small pieces each window used to copy (icons,
/// text cut to fit, buttons). Primary actions are <see cref="IconTextButton"/> (icon + text, framed); secondary ones
/// are <see cref="FlatIcon"/> (icon only, framed only when hovered).
/// </summary>
internal static class UiKit
{
    public static readonly Vector4 Accent = new(0.55f, 0.66f, 1f, 1f);
    public static readonly Vector4 Red = new(1f, 0.47f, 0.47f, 1f);
    public static readonly Vector4 Orange = new(1f, 0.72f, 0.35f, 1f);
    public static readonly Vector4 Blue = new(0.40f, 0.78f, 1f, 1f);
    public static readonly Vector4 Green = new(0.45f, 0.90f, 0.55f, 1f);
    public static readonly Vector4 Pink = new(1f, 0.55f, 0.75f, 1f);
    public static readonly Vector4 Purple = new(0.72f, 0.58f, 1f, 1f);
    public static readonly Vector4 Teal = new(0.35f, 0.85f, 0.80f, 1f);
    public static readonly Vector4 Gold = new(1f, 0.82f, 0.25f, 1f);
    public static readonly Vector4 PenumbraColor = new(0.78f, 0.62f, 1f, 1f);
    public static readonly Vector4 GlamourerColor = new(1f, 0.62f, 0.78f, 1f);

    /// <summary>The text colour, dimmed: for secondary text.</summary>
    public static Vector4 Muted
    {
        get
        {
            var t = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            return t with { W = t.W * 0.68f };
        }
    }

    /// <summary>
    /// Next item on this line at <paramref name="localX"/>, an x read with GetCursorPosX. ImGui.SameLine(x) measures from
    /// the start of the current group or table column instead, so inside a card that isn't at the left (a group) or in a
    /// table column it would land far to the right.
    /// </summary>
    public static void SameLineX(float localX)
    {
        ImGui.SameLine();
        ImGui.SetCursorPosX(localX);
    }

    /// <summary>Pixels at the user's interface scale.</summary>
    public static float S(float px) => px * ImGuiHelpers.GlobalScale;

    public static void Icon(FontAwesomeIcon icon, Vector4 color)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(color, icon.ToIconString());
    }

    /// <summary>Cuts a text with "…" so it fits in <paramref name="width"/> (binary search: long names stay cheap).</summary>
    public static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid] + "…").X <= width)
                lo = mid;
            else
                hi = mid - 1;
        }
        return text[..Math.Max(1, lo)].TrimEnd() + "…";
    }

    /// <summary>Primary button: an icon and a text, framed.</summary>
    public static bool IconTextButton(FontAwesomeIcon icon, string label, string id, Vector2 size = default)
    {
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            iconWidth = ImGui.CalcTextSize(icon.ToIconString()).X;
        var pad = ImGui.GetStyle().FramePadding;
        var gap = S(6);
        var width = size.X > 0 ? size.X : iconWidth + gap + ImGui.CalcTextSize(label).X + pad.X * 2;
        var start = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Button($"##{id}", new Vector2(width, size.Y > 0 ? size.Y : ImGui.GetFrameHeight()));
        var color = ImGui.GetColorU32(ImGuiCol.Text);
        var dl = ImGui.GetWindowDrawList();
        var content = iconWidth + gap + ImGui.CalcTextSize(label).X;
        var x = start.X + Math.Max(pad.X, (width - content) / 2);
        var y = start.Y + pad.Y;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(x, y), color, icon.ToIconString());
        dl.AddText(new Vector2(x + iconWidth + gap, y), color, label);
        return clicked;
    }

    /// <summary>Secondary button: a flat icon (no frame until hovered), in a colour.</summary>
    public static bool FlatIcon(FontAwesomeIcon icon, string id, Vector4 color, Vector2 size = default)
    {
        using var transparent = ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero)
            .Push(ImGuiCol.ButtonHovered, color with { W = 0.20f })
            .Push(ImGuiCol.ButtonActive, color with { W = 0.32f })
            .Push(ImGuiCol.Text, color);
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.Button($"{icon.ToIconString()}##{id}", size);
    }
}
