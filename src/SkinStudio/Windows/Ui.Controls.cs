using DalamudPlugins.Shared.Theme;
using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace SkinStudio.Windows;

internal static partial class Ui
{
    /// <summary>A button that opens a menu under it: it carries a small arrow, so it is told apart from one that acts at once.</summary>
    public static bool MenuButton(string id, FontAwesomeIcon? icon, string text, string tooltip, bool primary = false, float width = 0, bool lit = false)
    {
        var size = new Vector2(Math.Max(width, MenuButtonWidth(icon, text)), ImGui.GetFrameHeight());
        var pos = ImGui.GetCursorScreenPos();
        var coloured = primary || lit;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Accent, 0.55f), coloured)
                     .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Accent, 0.75f), coloured)
                     .Push(ImGuiCol.ButtonActive, PluginTheme.Fill(Accent, 0.90f), coloured))
            clicked = ImGui.Button("##" + id, size);
        // Only text and icons are drawn over the button, which keeps being the last item.
        var dl = ImGui.GetWindowDrawList();
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        var y = pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2;
        var inner = ImGui.GetStyle().ItemInnerSpacing.X;
        var content = ImGui.CalcTextSize(text).X + (icon is { } i ? IconWidth(i) + (text.Length > 0 ? inner : 0) : 0);
        var arrow = IconWidth(FontAwesomeIcon.CaretDown);
        var x = pos.X + MathF.Max(ImGui.GetStyle().FramePadding.X, (size.X - content - arrow - inner) / 2);
        if (icon is { } drawn)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
                dl.AddText(new Vector2(x, y), colour, drawn.ToIconString());
            x += IconWidth(drawn) + inner;
        }
        dl.AddText(new Vector2(x, y), colour, text);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(pos.X + size.X - ImGui.GetStyle().FramePadding.X - arrow, y), colour, FontAwesomeIcon.CaretDown.ToIconString());
        Tooltip(tooltip);
        if (clicked)
            MenuUnderLastItem();
        return clicked;
    }

    private static Vector2 menuAt;
    private static float menuPivot;

    /// <summary>The next menu opens under the last item, towards the side with room.</summary>
    public static void MenuUnderLastItem()
    {
        Vector2 min = ImGui.GetItemRectMin(), max = ImGui.GetItemRectMax();
        var toLeft = (min.X + max.X) / 2 > ImGui.GetWindowPos().X + ImGui.GetWindowSize().X * 0.7f && max.X - min.X < ImGui.GetWindowSize().X * 0.5f;
        (menuAt, menuPivot) = (new Vector2(toLeft ? max.X : min.X, max.Y + S(3)), toLeft ? 1f : 0f);
    }

    /// <summary>The menu of a button: always readable over what is behind it.</summary>
    public static ImRaii.PopupDisposable Menu(string id)
    {
        if (ImGui.IsPopupOpen(id))
            ImGui.SetNextWindowPos(menuAt, ImGuiCond.Appearing, new Vector2(menuPivot, 0));
        using var look = MenuLook();
        var menu = ImRaii.Popup(id);
        if (menu)
            CloseOnEscape();
        return menu;
    }

    /// <summary>
    /// Asks for the keyboard while the window being drawn is in use and the mouse is over it. Dalamud hands keys to ImGui only
    /// while a text field wants them, and lets the game have them the rest of the time: without this no shortcut arrives, and
    /// M would open the map. With the mouse off the window the keys are the game's again, so the character can still walk.
    /// </summary>
    public static void TakeKeyboard()
    {
        if (ImGui.GetIO().WantCaptureMouse && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            ImGui.GetCurrentContext().WantTextInputNextFrame = 1;
    }

    /// <summary>ImGui only closes menus with Escape when its keyboard navigation is on.</summary>
    public static void CloseOnEscape()
    {
        TakeKeyboard();
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            ImGui.CloseCurrentPopup();
    }

    public static IDisposable MenuLook() => new MenuStyle();

    private sealed class MenuStyle : IDisposable
    {
        public MenuStyle()
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, S(12, 10));
            ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, S(7));
            ImGui.PushStyleColor(ImGuiCol.PopupBg, ImGui.GetStyle().Colors[(int)ImGuiCol.PopupBg] with { W = 1f });
        }

        public void Dispose()
        {
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(2);
        }
    }

    /// <summary>A row of a menu that opens another, lined up with <see cref="MenuRow"/>.</summary>
    public static bool SubMenu(FontAwesomeIcon icon, string label)
    {
        var pos = ImGui.GetCursorScreenPos();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            ImGui.GetWindowDrawList().AddText(new Vector2(pos.X + (S(MenuIconColumn) - S(4) - ImGui.CalcTextSize(glyph).X) / 2, pos.Y + S(4)), ImGui.GetColorU32(Accent), glyph);
        }
        ImGui.SetCursorScreenPos(pos + new Vector2(S(MenuIconColumn), S(4)));
        var open = ImGui.BeginMenu(label);
        if (!open)
            ImGui.Dummy(S(0, 1));
        return open;
    }

    public static float MenuButtonWidth(FontAwesomeIcon? icon, string text)
    {
        var style = ImGui.GetStyle();
        return ImGui.CalcTextSize(text).X + (icon is { } i ? IconWidth(i) + (text.Length > 0 ? style.ItemInnerSpacing.X : 0) : 0) +
               style.ItemInnerSpacing.X + IconWidth(FontAwesomeIcon.CaretDown) + style.FramePadding.X * 2;
    }

    private const float MenuIconColumn = 26f;

    /// <summary>One line of a menu, with its icon in a column of its own. A line that can't be used says why instead of what it does.</summary>
    public static bool MenuRow(FontAwesomeIcon icon, string label, string tip, Vector4? color = null, string? shortcut = null, string? problem = null, float width = 0)
    {
        var height = ImGui.GetTextLineHeight() + S(8);
        var pos = ImGui.GetCursorScreenPos();
        var need = S(MenuIconColumn) + ImGui.CalcTextSize(label).X + (shortcut != null ? ImGui.CalcTextSize(shortcut).X + S(24) : 0) + S(10);
        var full = Math.Max(width, Math.Max(need, ImGui.GetContentRegionAvail().X));
        bool clicked;
        using (ImRaii.Disabled(problem != null))
            clicked = ImGui.Selectable("##row" + label, false, ImGuiSelectableFlags.None, new Vector2(width > 0 ? width : 0, height));
        // The menu grows to the widest line: the text is drawn over the row, which alone has no width.
        var dl = ImGui.GetWindowDrawList();
        var alpha = problem != null ? 0.45f : 1f;
        var text = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var y = pos.Y + (height - ImGui.GetTextLineHeight()) / 2;
        var c = color ?? text;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            dl.AddText(new Vector2(pos.X + (S(MenuIconColumn) - S(4) - ImGui.CalcTextSize(glyph).X) / 2, y), ImGui.GetColorU32(c with { W = c.W * alpha }), glyph);
        }
        dl.AddText(new Vector2(pos.X + S(MenuIconColumn), y), ImGui.GetColorU32(text with { W = text.W * alpha }), label);
        if (shortcut != null)
            dl.AddText(new Vector2(pos.X + full - ImGui.CalcTextSize(shortcut).X - S(6), y), ImGui.GetColorU32(Muted with { W = Muted.W * alpha }), shortcut);
        Tooltip(problem ?? tip);
        if (width <= 0)
        {
            var after = ImGui.GetCursorPos();
            ImGui.SetCursorScreenPos(pos);
            ImGui.Dummy(new Vector2(need, 1));
            ImGui.SetCursorPos(after);
        }
        return clicked;
    }

    public static void MenuTitle(string text)
    {
        ImGui.TextColored(Muted, text);
        ImGui.Dummy(S(0, 1));
    }

    /// <summary>Tabs that share the whole width, the open one underlined.</summary>
    public static bool Tabs(string id, (string Label, string Tip, bool Mark)[] items, ref int selected)
    {
        using var pid = ImRaii.PushId(id);
        var full = ImGui.GetContentRegionAvail().X;
        var start = ImGui.GetCursorScreenPos();
        var height = ImGui.GetTextLineHeight() + S(14);
        var widths = items.Select(i => ImGui.CalcTextSize(i.Label).X).ToArray();
        var spare = MathF.Max(0, (full - widths.Sum()) / items.Length);
        var dl = ImGui.GetWindowDrawList();
        dl.AddLine(start + new Vector2(0, height), start + new Vector2(full, height), ImGui.GetColorU32(Muted with { W = 0.30f }), S(1));
        var x = start.X;
        var changed = false;
        for (var i = 0; i < items.Length; i++)
        {
            var w = widths[i] + spare;
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            var clicked = ImGui.InvisibleButton("##tab" + i, new Vector2(MathF.Max(1, w), height));
            var hovered = ImGui.IsItemHovered();
            Tooltip(items[i].Tip);
            var on = i == selected;
            if (hovered && !on)
                dl.AddRectFilled(new Vector2(x, start.Y), new Vector2(x + w, start.Y + height), ImGui.GetColorU32(PluginTheme.Behind(Accent, 0.12f)), S(4), ImDrawFlags.RoundCornersTop);
            var at = new Vector2(x + spare / 2, start.Y + (height - ImGui.GetTextLineHeight()) / 2);
            dl.AddText(at, ImGui.GetColorU32(on ? Accent : hovered ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted), items[i].Label);
            if (items[i].Mark)
                dl.AddCircleFilled(at + new Vector2(widths[i] + S(4), S(3)), S(2.5f), ImGui.GetColorU32(Accent));
            if (on)
                dl.AddRectFilled(new Vector2(x + S(2), start.Y + height - S(2)), new Vector2(x + w - S(2), start.Y + height + S(1)), ImGui.GetColorU32(Accent), S(1));
            if (clicked && !on)
            {
                selected = i;
                changed = true;
            }
            x += w;
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(full, height + S(4)));
        return changed;
    }

    /// <summary>The title of a part that folds away.</summary>
    public static bool Fold(FontAwesomeIcon icon, string title, bool open, bool mark = false, string? tooltip = null)
    {
        ImGui.Dummy(S(0, 2));
        var height = ImGui.GetTextLineHeight() + S(8);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##fold" + title, new Vector2(MathF.Max(1, ImGui.GetContentRegionAvail().X), height));
        var hovered = ImGui.IsItemHovered();
        var end = ImGui.GetItemRectMax();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, end, ImGui.GetColorU32(PluginTheme.Behind(Accent, hovered ? 0.20f : 0.10f)), S(4));
        var y = pos.Y + (height - ImGui.GetTextLineHeight()) / 2;
        var arrow = open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            dl.AddText(new Vector2(pos.X + S(7), y), ImGui.GetColorU32(Muted), arrow.ToIconString());
            dl.AddText(new Vector2(pos.X + S(22), y), ImGui.GetColorU32(Accent), icon.ToIconString());
        }
        var x = pos.X + S(28) + IconWidth(icon);
        dl.AddText(new Vector2(x, y), ImGui.GetColorU32(ImGuiCol.Text), title);
        if (mark)
            dl.AddCircleFilled(new Vector2(x + ImGui.CalcTextSize(title).X + S(7), y + ImGui.GetTextLineHeight() / 2), S(3), ImGui.GetColorU32(Accent));
        if (tooltip != null)
            Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Stays on the line when what comes next, this wide, still fits on it.</summary>
    public static void Flow(float width, float spacing = -1)
    {
        var gap = spacing < 0 ? ImGui.GetStyle().ItemSpacing.X : spacing;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + gap + width <= right + 1)
            ImGui.SameLine(0, gap);
    }

    public static float SegmentedWidth((FontAwesomeIcon? Icon, string Label, string? Tip)[] items)
    {
        var style = ImGui.GetStyle();
        return items.Sum(i => ImGui.CalcTextSize(i.Label).X + style.FramePadding.X * 2 + (i.Icon is { } icon ? IconWidth(icon) + style.ItemInnerSpacing.X : 0)) + S(1) * (items.Length - 1);
    }

    /// <summary>The title of the first part of a panel, with a button at its right.</summary>
    public static bool SectionButton(string title, FontAwesomeIcon icon, FontAwesomeIcon buttonIcon, string text, string tooltip, Vector4? tint = null)
    {
        ImGui.AlignTextToFramePadding();
        Icon(icon, Accent);
        ImGui.SameLine();
        ImGui.TextUnformatted(title);
        AlignRight(ButtonWidth(buttonIcon, text));
        var clicked = Button(buttonIcon, text, tooltip: tooltip, tint: tint);
        RuleUnderLastItem();
        return clicked;
    }

    /// <summary>A thin upright line between two sets of controls of a bar.</summary>
    public static void Divider()
    {
        ImGui.SameLine();
        var pos = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        ImGui.GetWindowDrawList().AddLine(pos + new Vector2(0, S(3)), pos + new Vector2(0, h - S(3)), ImGui.GetColorU32(Muted with { W = 0.45f }), S(1));
        ImGui.Dummy(new Vector2(S(1), h));
        ImGui.SameLine();
    }
}
