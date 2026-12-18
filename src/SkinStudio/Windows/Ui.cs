using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SkinStudio.Windows;

/// <summary>Kind of a status line: picks its icon and colour (never colour alone).</summary>
public enum StatusKind
{
    Info,
    Busy,
    Success,
    Warning,
    Error,
}

/// <summary>
/// Skin Studio's look, the same family as Mod Curator's and LinguaBridge's: colour tokens, sizes that follow the
/// Dalamud font scale and a few pieces (section titles, icon buttons that always explain themselves, segmented
/// controls, chips, callouts, status lines with a spinner). Rules: one primary button per area; colour is never the
/// only signal (always with an icon or a word); every icon button has a tooltip.
/// </summary>
internal static class Ui
{
    // ---------------------------------------------------------------- colour tokens (contrast ≥ 4.5:1 on dark themes)

    public static readonly Vector4 Accent = new(0.55f, 0.66f, 1f, 1f);
    public static readonly Vector4 Success = new(0.45f, 0.90f, 0.55f, 1f);
    public static readonly Vector4 Warning = new(1f, 0.72f, 0.35f, 1f);
    public static readonly Vector4 Danger = new(1f, 0.47f, 0.47f, 1f);
    /// <summary>Colour (picture) layers.</summary>
    public static readonly Vector4 Ink = new(1f, 0.58f, 0.78f, 1f);
    /// <summary>Relief (normal map) layers.</summary>
    public static readonly Vector4 Relief = new(0.40f, 0.85f, 0.85f, 1f);
    /// <summary>Shine (mask texture) layers.</summary>
    public static readonly Vector4 Shine = new(1f, 0.84f, 0.40f, 1f);
    /// <summary>The selected layer's outline and handles on the canvas.</summary>
    public const uint HandleColor = 0xFFFFD27F;
    /// <summary>A layer that is not on the body (orange, ABGR).</summary>
    public const uint OffBodyColor = 0xFF3FA0FF;

    /// <summary>Secondary text: dimmer than normal text, brighter than TextDisabled.</summary>
    public static Vector4 Muted
    {
        get
        {
            var t = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            return t with { W = t.W * 0.68f };
        }
    }

    // ---------------------------------------------------------------- sizes

    public static float S(float px) => px * ImGuiHelpers.GlobalScale;

    public static Vector2 S(float x, float y) => new Vector2(x, y) * ImGuiHelpers.GlobalScale;

    public static float Rounding => S(6);

    // ---------------------------------------------------------------- text

    public static void Icon(FontAwesomeIcon icon, Vector4? color = null)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        if (color is { } c)
            ImGui.TextColored(c, icon.ToIconString());
        else
            ImGui.TextUnformatted(icon.ToIconString());
    }

    public static float IconWidth(FontAwesomeIcon icon)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.CalcTextSize(icon.ToIconString()).X;
    }

    /// <summary>Wrapped secondary text, for explanations.</summary>
    public static void Hint(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Muted))
            ImGui.TextWrapped(text);
    }

    /// <summary>Tooltip on the last item, also while it is disabled (so people learn why).</summary>
    public static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }

    /// <summary>Section title: accent icon + label, a thin rule and breathing room. Optional text on the right.</summary>
    public static void Section(string title, FontAwesomeIcon icon, bool first = false, string? right = null)
    {
        if (!first)
            ImGui.Dummy(S(0, 6));
        Icon(icon, Accent);
        ImGui.SameLine();
        ImGui.TextUnformatted(title);
        if (right != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, right);
        }
        RuleUnderLastItem();
    }

    private static void RuleUnderLastItem()
    {
        var dl = ImGui.GetWindowDrawList();
        var y = ImGui.GetItemRectMax().Y + S(3);
        var x = ImGui.GetCursorScreenPos().X;
        var w = ImGui.GetContentRegionAvail().X;
        dl.AddLine(new Vector2(x, y), new Vector2(x + w, y), ImGui.GetColorU32(Accent with { W = 0.30f }), S(1));
        ImGui.Dummy(S(0, 4));
    }

    // ---------------------------------------------------------------- status

    public static Vector4 KindColor(StatusKind kind) => kind switch
    {
        StatusKind.Success => Success,
        StatusKind.Warning => Warning,
        StatusKind.Error => Danger,
        StatusKind.Busy => Accent,
        _ => Muted,
    };

    public static FontAwesomeIcon KindIcon(StatusKind kind) => kind switch
    {
        StatusKind.Success => FontAwesomeIcon.CheckCircle,
        StatusKind.Warning => FontAwesomeIcon.ExclamationTriangle,
        StatusKind.Error => FontAwesomeIcon.TimesCircle,
        _ => FontAwesomeIcon.InfoCircle,
    };

    /// <summary>Icon (or spinner) + coloured text on one line.</summary>
    public static void Status(string text, StatusKind kind, bool wrap = false)
    {
        var color = KindColor(kind);
        if (kind == StatusKind.Busy)
            Spinner(color);
        else
            Icon(KindIcon(kind), color);
        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, kind == StatusKind.Info ? Muted : color))
        {
            if (wrap)
                ImGui.TextWrapped(text);
            else
                ImGui.TextUnformatted(text);
        }
    }

    /// <summary>No animation (setting): spinners and pulses stay still.</summary>
    public static bool ReduceMotion { get; set; }

    /// <summary>A small rotating arc the size of a text line.</summary>
    public static void Spinner(Vector4 color)
    {
        var h = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var r = h * 0.38f;
        var c = pos + new Vector2(h / 2, h / 2);
        var dl = ImGui.GetWindowDrawList();
        if (ReduceMotion)
        {
            // Still: three dots instead of a turning arc.
            for (var i = -1; i <= 1; i++)
                dl.AddCircleFilled(c + new Vector2(i * r * 0.95f, 0), Math.Max(1.2f, r * 0.28f), ImGui.GetColorU32(color));
        }
        else
        {
            var t = (float)ImGui.GetTime() * 6f;
            dl.PathArcTo(c, r, t, t + MathF.PI * 1.4f, 16);
            dl.PathStroke(ImGui.GetColorU32(color), ImDrawFlags.None, Math.Max(1.5f, S(2)));
        }
        ImGui.Dummy(new Vector2(h, h));
    }

    // ---------------------------------------------------------------- buttons

    /// <summary>Square icon button with its tooltip; <paramref name="active"/> shows it pressed (a tool in hand).</summary>
    public static bool IconButton(string id, FontAwesomeIcon icon, string tooltip, bool active = false, Vector4? color = null)
    {
        bool clicked;
        using (ImRaii.PushId(id))
        using (ImRaii.PushColor(ImGuiCol.Button, Accent with { W = 0.55f }, active)
                     .Push(ImGuiCol.ButtonHovered, Accent with { W = 0.70f }, active)
                     .Push(ImGuiCol.Text, color ?? Vector4.Zero, color != null))
            clicked = ImGuiComponents.IconButton(icon);
        Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Frameless icon button for row actions (framed only when hovered).</summary>
    public static bool GhostButton(string id, FontAwesomeIcon icon, string tooltip, Vector4? color = null)
    {
        var c = color ?? Accent;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero)
                     .Push(ImGuiCol.ButtonHovered, c with { W = 0.22f })
                     .Push(ImGuiCol.ButtonActive, c with { W = 0.35f })
                     .Push(ImGuiCol.Text, color ?? Vector4.Zero, color != null))
        using (ImRaii.PushId(id))
            clicked = ImGuiComponents.IconButton(icon);
        Tooltip(tooltip);
        return clicked;
    }

    public static float IconButtonWidth(FontAwesomeIcon icon) => IconWidth(icon) + ImGui.GetStyle().FramePadding.X * 2;

    /// <summary>Icon + label button; <paramref name="primary"/> uses the accent colour (one per area).</summary>
    public static bool Button(FontAwesomeIcon icon, string text, bool primary = false, string? tooltip = null, Vector4? tint = null)
    {
        var c = tint ?? Accent;
        var coloured = primary || tint != null;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, c with { W = primary ? 0.55f : 0.25f }, coloured)
                     .Push(ImGuiCol.ButtonHovered, c with { W = primary ? 0.75f : 0.40f }, coloured)
                     .Push(ImGuiCol.ButtonActive, c with { W = 0.90f }, coloured))
            clicked = ImGuiComponents.IconButtonWithText(icon, text);
        if (tooltip != null)
            Tooltip(tooltip);
        return clicked;
    }

    public static float ButtonWidth(FontAwesomeIcon icon, string text) => ImGuiComponents.GetIconButtonWithTextWidth(icon, text);

    /// <summary>
    /// Segmented control: joined buttons, the selected one in the accent colour. Each may have an icon. True when the
    /// choice changes.
    /// </summary>
    public static bool Segmented(string id, (FontAwesomeIcon? Icon, string Label, string? Tip)[] items, ref int selected, bool small = false)
    {
        var changed = false;
        using var pid = ImRaii.PushId(id);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { X = S(1) });
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ImGui.GetStyle().FramePadding with { Y = small ? 1f * ImGuiHelpers.GlobalScale : ImGui.GetStyle().FramePadding.Y });
        for (var i = 0; i < items.Length; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine();
                // Wraps to a new row when the next one doesn't fit.
                var need = ImGui.CalcTextSize(items[i].Label).X + ImGui.GetStyle().FramePadding.X * 2 +
                           (items[i].Icon is { } ic ? IconWidth(ic) + ImGui.GetStyle().ItemInnerSpacing.X : 0);
                if (ImGui.GetContentRegionAvail().X < need)
                    ImGui.NewLine();
            }
            var on = i == selected;
            bool clicked;
            using (ImRaii.PushColor(ImGuiCol.Button, Accent with { W = 0.55f }, on)
                         .Push(ImGuiCol.ButtonHovered, Accent with { W = 0.65f }, on)
                         .Push(ImGuiCol.Text, Muted, !on))
            {
                clicked = items[i].Icon is { } icon
                    ? ImGuiComponents.IconButtonWithText(icon, items[i].Label + "##" + i)
                    : ImGui.Button(items[i].Label + "##" + i);
            }
            if (items[i].Tip is { } tip)
                Tooltip(tip);
            if (clicked && !on)
            {
                selected = i;
                changed = true;
            }
        }
        return changed;
    }

    // ---------------------------------------------------------------- small pieces

    /// <summary>Small rounded pill with a tinted background and optional icon.</summary>
    public static void Chip(string text, Vector4 color, FontAwesomeIcon? icon = null, string? tooltip = null)
    {
        var pad = S(6, 1);
        var iconW = icon is { } ic ? IconWidth(ic) + S(4) : 0;
        var size = ImGui.CalcTextSize(text) + new Vector2(iconW, 0);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size + pad * 2, ImGui.GetColorU32(color with { W = 0.16f }), S(4));
        if (icon is { } i)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
                dl.AddText(pos + pad, ImGui.GetColorU32(color), i.ToIconString());
        }
        dl.AddText(pos + pad + new Vector2(iconW, 0), ImGui.GetColorU32(color), text);
        ImGui.Dummy(size + pad * 2);
        if (tooltip != null)
            Tooltip(tooltip);
    }

    /// <summary>A chip that can be clicked on and off: dimmed with an empty box when off.</summary>
    public static bool ChipToggle(string id, string text, Vector4 color, bool on, string? tooltip = null)
    {
        var pad = S(6, 1);
        var icon = on ? FontAwesomeIcon.CheckSquare : FontAwesomeIcon.Square;
        var iconW = IconWidth(icon) + S(4);
        var size = ImGui.CalcTextSize(text) + new Vector2(iconW, 0) + pad * 2;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var c = on ? color : color with { W = 0.45f };
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, ImGui.GetColorU32(color with { W = hovered ? 0.30f : on ? 0.16f : 0.06f }), S(4));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(pos + pad, ImGui.GetColorU32(c), icon.ToIconString());
        dl.AddText(pos + pad + new Vector2(iconW, 0), ImGui.GetColorU32(c), text);
        if (tooltip != null)
            Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Tinted box with a coloured left edge, for notes that matter. Not inside tables.</summary>
    public static void Callout(FontAwesomeIcon icon, Vector4 color, string? title, Action body)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var pad = S(8, 6);

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + pad + new Vector2(S(3), 0));
        using (ImRaii.Group())
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - pad.X * 2 - S(3));
            Icon(icon, color);
            ImGui.SameLine();
            if (title != null)
                ImGui.TextColored(color, title);
            else
                ImGui.NewLine();
            body();
            ImGui.PopTextWrapPos();
        }
        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + pad.Y);

        dl.ChannelsSetCurrent(0);
        dl.AddRectFilled(start, end, ImGui.GetColorU32(color with { W = 0.09f }), Rounding);
        dl.AddRectFilled(start, new Vector2(start.X + S(3), end.Y), ImGui.GetColorU32(color with { W = 0.85f }), Rounding, ImDrawFlags.RoundCornersLeft);
        dl.ChannelsMerge();

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(end - start);
    }

    public static void Callout(FontAwesomeIcon icon, Vector4 color, string? title, string text) =>
        Callout(icon, color, title, () => ImGui.TextWrapped(text));

    /// <summary>A rounded translucent box behind text drawn over the canvas, so hints stay readable on any texture.</summary>
    public static void OverlayText(ImDrawListPtr dl, Vector2 pos, string text, Vector4? color = null)
    {
        var size = ImGui.CalcTextSize(text);
        var pad = S(6, 3);
        dl.AddRectFilled(pos - pad, pos + size + pad, 0xB0101010, S(4));
        dl.AddText(pos, ImGui.GetColorU32(color ?? Muted with { W = 1f }), text);
    }

    /// <summary>
    /// Moves the cursor so that an item of <paramref name="width"/> ends at the right edge of the line. When the line
    /// has no room left after the last item (narrow window, long translations), it goes right-aligned on the next line
    /// instead of drawing over that item.
    /// </summary>
    public static void AlignRight(float width)
    {
        var x = ImGui.GetWindowContentRegionMax().X - width;
        var afterLast = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX() + ImGui.GetStyle().ItemSpacing.X;
        if (x >= afterLast)
            ImGui.SameLine(x);
        else
            ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), x));
    }
}
