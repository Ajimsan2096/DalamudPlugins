using DalamudPlugins.Shared.Theme;
using System;
using System.Linq;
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

    private static uint Tone(float alpha) => ImGui.GetColorU32(ImGui.GetStyle().Colors[(int)ImGuiCol.Text] with { W = alpha });

    /// <summary>
    /// One choice out of a few, as a single piece with the chosen one filled. <paramref name="fill"/>: as wide as the room there is.
    /// <paramref name="quiet"/>: the chosen one without the accent, for what goes second in a bar. What doesn't fit goes in another row.
    /// </summary>
    public static bool Segmented(string id, (FontAwesomeIcon? Icon, string Label, string? Tip)[] items, ref int selected, bool small = false, bool fill = false, bool quiet = false)
    {
        using var pid = ImRaii.PushId(id);
        var style = ImGui.GetStyle();
        var room = Math.Max(S(20), ImGui.GetContentRegionAvail().X);
        var height = small ? ImGui.GetTextLineHeight() + S(2) : ImGui.GetFrameHeight();
        var round = Math.Min(style.FrameRounding, height / 2);
        var widths = items.Select(i => Math.Min(room, SegmentWidth(i))).ToArray();
        var start = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var changed = false;
        var row = 0;
        // In several rows they are shared out, so none is left alone in the last one.
        var perRow = items.Length;
        if (widths.Sum() > room + 0.5f)
            perRow = (items.Length + 1) / 2;
        for (var first = 0; first < items.Length; row++)
        {
            var end = first;
            var used = 0f;
            while (end < items.Length && end - first < perRow && (end == first || used + widths[end] <= room + 0.5f))
                used += widths[end++];
            var spare = fill ? Math.Max(0, room - used) / (end - first) : 0;
            var at = start + new Vector2(0, row * (height + S(2)));
            dl.AddRectFilled(at, at + new Vector2(used + spare * (end - first), height), Tone(0.08f), round);
            ImGui.SetCursorScreenPos(at);
            for (var i = first; i < end; i++)
            {
                if (i > first)
                    ImGui.SameLine(0, 0);
                var size = new Vector2(widths[i] + spare, height);
                var pos = ImGui.GetCursorScreenPos();
                var clicked = ImGui.InvisibleButton("##" + i, size);
                var hovered = ImGui.IsItemHovered();
                var on = i == selected;
                if (on)
                    dl.AddRectFilled(pos, pos + size, quiet ? Tone(0.20f) : ImGui.GetColorU32(PluginTheme.Fill(Accent, hovered ? 0.65f : 0.55f)), round);
                else if (hovered)
                    dl.AddRectFilled(pos, pos + size, Tone(0.10f), round);
                var icon = items[i].Icon;
                var iconW = icon is { } ic ? IconWidth(ic) + (items[i].Label.Length > 0 ? style.ItemInnerSpacing.X : 0) : 0;
                var x = pos.X + (size.X - iconW - ImGui.CalcTextSize(items[i].Label).X) / 2;
                var y = pos.Y + (height - ImGui.GetTextLineHeight()) / 2;
                var colour = ImGui.GetColorU32(on || hovered ? style.Colors[(int)ImGuiCol.Text] : Muted);
                if (icon is { } glyph)
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                        dl.AddText(new Vector2(x, y), colour, glyph.ToIconString());
                dl.AddText(new Vector2(x + iconW, y), colour, items[i].Label);
                if (items[i].Tip is { } tip)
                    Tooltip(tip);
                if (clicked && !on)
                {
                    selected = i;
                    changed = true;
                }
            }
            first = end;
        }
        return changed;
    }

    private static float SegmentWidth((FontAwesomeIcon? Icon, string Label, string? Tip) item) =>
        ImGui.CalcTextSize(item.Label).X + ImGui.GetStyle().FramePadding.X * 2 + S(4) + (item.Icon is { } icon ? IconWidth(icon) + (item.Label.Length > 0 ? ImGui.GetStyle().ItemInnerSpacing.X : 0) : 0);

    public static float SegmentedWidth((FontAwesomeIcon? Icon, string Label, string? Tip)[] items) => items.Sum(SegmentWidth);

    /// <summary>
    /// The shape of the controls. It is the plugin's own: a Dalamud style with very round frames cuts the icons and the ends of
    /// what is drawn here. The colours stay the ones of the theme.
    /// </summary>
    public static IDisposable Shape() =>
        ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, S(5)).Push(ImGuiStyleVar.GrabRounding, S(5)).Push(ImGuiStyleVar.GrabMinSize, S(12))
              .Push(ImGuiStyleVar.FramePadding, S(6, 4)).Push(ImGuiStyleVar.ItemInnerSpacing, S(5, 4)).Push(ImGuiStyleVar.FrameBorderSize, 0f);

    /// <summary>A slider with a thin line and its value beside it, where the knob never covers it. Same width and same item as ImGui's.
    /// <paramref name="track"/>: the colour of the line at each place, from 0 to 1.</summary>
    public static bool Slider(string id, ref float value, float min, float max, string format, ImGuiSliderFlags flags = ImGuiSliderFlags.None, Func<float, Vector3>? track = null)
    {
        var full = ImGui.CalcItemWidth();
        var text = Math.Max(ImGui.CalcTextSize(Written(min, format)).X, ImGui.CalcTextSize(Written(max, format)).X);
        text = Math.Min(Math.Max(text, ImGui.CalcTextSize(Written(value, format)).X), full * 0.5f);
        var width = Math.Max(S(20), full - text - S(8));
        var typing = ImGuiP.TempInputIsActive(ImGui.GetID(id));
        ImGui.SetNextItemWidth(width);
        bool changed;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero, !typing).Push(ImGuiCol.FrameBgHovered, Vector4.Zero, !typing).Push(ImGuiCol.FrameBgActive, Vector4.Zero, !typing)
                     .Push(ImGuiCol.SliderGrab, Vector4.Zero, !typing).Push(ImGuiCol.SliderGrabActive, Vector4.Zero, !typing).Push(ImGuiCol.Text, Vector4.Zero, !typing))
            changed = ImGui.SliderFloat(id, ref value, min, max, format, flags);
        if (typing)
            return changed;
        var lit = ImGui.IsItemHovered() || ImGui.IsItemActive();
        Vector2 a = ImGui.GetItemRectMin(), b = ImGui.GetItemRectMax();
        var dl = ImGui.GetWindowDrawList();
        var grab = ImGui.GetStyle().GrabMinSize;
        var (from, to) = (a.X + S(2) + grab / 2, a.X + width - S(2) - grab / 2);
        float Along(float v)
        {
            v = Math.Clamp(v, min, max);
            var t = (flags & ImGuiSliderFlags.Logarithmic) != 0 && min > 0 ? MathF.Log(v / min) / MathF.Log(max / min) : (v - min) / (max - min);
            return from + (to - from) * t;
        }
        var y = (a.Y + b.Y) / 2;
        var x = Along(value);
        var rest = min < 0 && max > 0 ? Along(0) : from;
        if (track == null)
        {
            dl.AddLine(new Vector2(from, y), new Vector2(to, y), Tone(0.20f), S(3));
            dl.AddLine(new Vector2(Math.Min(x, rest), y), new Vector2(Math.Max(x, rest), y), ImGui.GetColorU32(Accent with { W = 0.85f }), S(3));
        }
        else
        {
            // Six pieces: the hue changes its slope at each of them.
            const int pieces = 6;
            uint At(int i) => ImGui.ColorConvertFloat4ToU32(new Vector4(track((float)i / pieces), 1));
            for (var i = 0; i < pieces; i++)
            {
                uint left = At(i), right = At(i + 1);
                dl.AddRectFilledMultiColor(new Vector2(from + (to - from) * i / pieces, y - S(4)), new Vector2(from + (to - from) * (i + 1) / pieces, y + S(4)), left, right, right, left);
            }
            dl.AddRect(new Vector2(from, y - S(4)), new Vector2(to, y + S(4)), Tone(0.35f));
            dl.AddCircleFilled(new Vector2(x, y), S(lit ? 8f : 7f), 0xFF202020);
        }
        dl.AddCircleFilled(new Vector2(x, y), S(lit ? 6.5f : 5.5f), ImGui.GetColorU32(ImGuiCol.Text));
        var written = Written(value, format);
        dl.AddText(new Vector2(a.X + full - ImGui.CalcTextSize(written).X, y - ImGui.GetTextLineHeight() / 2), ImGui.GetColorU32(ImGuiCol.Text), written);
        return changed;
    }

    /// <summary>A value as ImGui writes it: "%.1f cm", "%.0f%%".</summary>
    private static string Written(float value, string format)
    {
        var at = format.IndexOf("%.", StringComparison.Ordinal);
        if (at < 0 || format.Length < at + 4)
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var number = value.ToString("F" + format[at + 2], System.Globalization.CultureInfo.InvariantCulture);
        return (format[..at] + (number.Trim('-', '0', '.').Length == 0 ? number.TrimStart('-') : number) + format[(at + 4)..]).Replace("%%", "%");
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
