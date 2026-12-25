using DalamudPlugins.Shared.Theme;
using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SkinStudio.Windows;

public enum StatusKind
{
    Info,
    Busy,
    Success,
    Warning,
    Error,
}

internal static partial class Ui
{
    public static Vector4 Accent => PluginTheme.Accent(new(0.55f, 0.66f, 1f, 1f));
    public static Vector4 Success => PluginTheme.On(new(0.45f, 0.90f, 0.55f, 1f));
    public static Vector4 Warning => PluginTheme.On(new(1f, 0.72f, 0.35f, 1f));
    public static Vector4 Danger => PluginTheme.On(new(1f, 0.47f, 0.47f, 1f));
    public static Vector4 Ink => PluginTheme.On(new(1f, 0.58f, 0.78f, 1f));
    public static Vector4 Relief => PluginTheme.On(new(0.40f, 0.85f, 0.85f, 1f));
    public static Vector4 Shine => PluginTheme.On(new(1f, 0.84f, 0.40f, 1f));
    public const uint HandleColor = 0xFFFFD27F;
    public const uint OffBodyColor = 0xFF3FA0FF;

    public static Vector4 Muted => PluginTheme.Muted;

    public static float S(float px) => px * ImGuiHelpers.GlobalScale;

    public static Vector2 S(float x, float y) => new Vector2(x, y) * ImGuiHelpers.GlobalScale;

    public static float Rounding => S(6);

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

    public static void Hint(string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Muted))
            ImGui.TextWrapped(text);
    }

    public static bool AnyPopupOpen => ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);

    private static string helpText = string.Empty;
    private static double helpSince;
    private static int helpFrame;

    /// <summary>Help for the last item: after a moment, so it doesn't get in the way of a click, and never wider than it is easy to read.</summary>
    public static void Tooltip(string text)
    {
        if (text.Length == 0 || !ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;
        var now = ImGui.GetTime();
        var frame = ImGui.GetFrameCount();
        if (text != helpText || frame - helpFrame > 1)
            (helpText, helpSince) = (text, now);
        helpFrame = frame;
        if (now - helpSince < 0.35 || ImGui.IsMouseDown(ImGuiMouseButton.Left))
            return;
        using var look = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, S(9, 7)).Push(ImGuiStyleVar.WindowRounding, S(5));
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(S(400));
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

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

    public static bool ReduceMotion { get; set; }

    public static void Spinner(Vector4 color)
    {
        var h = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var r = h * 0.38f;
        var c = pos + new Vector2(h / 2, h / 2);
        var dl = ImGui.GetWindowDrawList();
        if (ReduceMotion)
        {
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

    public static bool IconButton(string id, FontAwesomeIcon icon, string tooltip, bool active = false, Vector4? color = null)
    {
        bool clicked;
        using (ImRaii.PushId(id))
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.55f), active)
                     .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.70f), active)
                     .Push(ImGuiCol.Text, color ?? Vector4.Zero, color != null))
            clicked = ImGuiComponents.IconButton(icon);
        Tooltip(tooltip);
        return clicked;
    }

    public static bool GhostButton(string id, FontAwesomeIcon icon, string tooltip, Vector4? color = null)
    {
        var c = color ?? Accent;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero)
                     .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(c, 0.22f))
                     .Push(ImGuiCol.ButtonActive, PluginTheme.Fill(c, 0.35f))
                     .Push(ImGuiCol.Text, color ?? Vector4.Zero, color != null))
        using (ImRaii.PushId(id))
            clicked = ImGuiComponents.IconButton(icon);
        Tooltip(tooltip);
        return clicked;
    }

    public static float IconButtonWidth(FontAwesomeIcon icon) => IconWidth(icon) + ImGui.GetStyle().FramePadding.X * 2;

    public static bool Button(FontAwesomeIcon icon, string text, bool primary = false, string? tooltip = null, Vector4? tint = null)
    {
        var c = tint ?? Accent;
        var coloured = primary || tint != null;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(c, primary ? 0.55f : 0.25f), coloured)
                     .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(c, primary ? 0.75f : 0.40f), coloured)
                     .Push(ImGuiCol.ButtonActive, PluginTheme.Fill(c, 0.90f), coloured))
            clicked = ImGuiComponents.IconButtonWithText(icon, text);
        if (tooltip != null)
            Tooltip(tooltip);
        return clicked;
    }

    /// <summary>A button that stays lit while what it opened is shown.</summary>
    public static bool IconButtonWithState(FontAwesomeIcon icon, string text, bool on, string tooltip)
    {
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.55f), on).Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.70f), on))
            clicked = ImGuiComponents.IconButtonWithText(icon, text);
        Tooltip(tooltip);
        return clicked;
    }

    public static float ButtonWidth(FontAwesomeIcon icon, string text) => ImGuiComponents.GetIconButtonWithTextWidth(icon, text);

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
                var need = ImGui.CalcTextSize(items[i].Label).X + ImGui.GetStyle().FramePadding.X * 2 +
                           (items[i].Icon is { } ic ? IconWidth(ic) + ImGui.GetStyle().ItemInnerSpacing.X : 0);
                if (ImGui.GetContentRegionAvail().X < need)
                    ImGui.NewLine();
            }
            var on = i == selected;
            bool clicked;
            using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.55f), on)
                         .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.65f), on)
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

    public static void Chip(string text, Vector4 color, FontAwesomeIcon? icon = null, string? tooltip = null)
    {
        var pad = S(6, 1);
        var iconW = icon is { } ic ? IconWidth(ic) + S(4) : 0;
        var size = ImGui.CalcTextSize(text) + new Vector2(iconW, 0);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size + pad * 2, ImGui.GetColorU32(PluginTheme.Behind(color, 0.16f)), S(4));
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

    public static bool ChipToggle(string id, string text, Vector4 color, bool on, string? tooltip = null)
    {
        var pad = S(6, 1);
        var icon = on ? FontAwesomeIcon.CheckSquare : FontAwesomeIcon.Square;
        var iconW = IconWidth(icon) + S(4);
        var size = ImGui.CalcTextSize(text) + new Vector2(iconW, 0) + pad * 2;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var c = on ? color : color with { W = PluginTheme.Light ? 0.70f : 0.45f };
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, ImGui.GetColorU32(PluginTheme.Behind(color, hovered ? 0.30f : on ? 0.16f : 0.06f)), S(4));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(pos + pad, ImGui.GetColorU32(c), icon.ToIconString());
        dl.AddText(pos + pad + new Vector2(iconW, 0), ImGui.GetColorU32(c), text);
        if (tooltip != null)
            Tooltip(tooltip);
        return clicked;
    }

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

    public static void OverlayText(ImDrawListPtr dl, Vector2 pos, string text, Vector4? color = null)
    {
        var size = ImGui.CalcTextSize(text);
        var pad = S(6, 3);
        dl.AddRectFilled(pos - pad, pos + size + pad, 0xB0101010, S(4));
        using var dark = PluginTheme.OverDark();
        dl.AddText(pos, ImGui.GetColorU32(color ?? Muted with { W = 1f }), text);
    }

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
