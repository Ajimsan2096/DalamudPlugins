using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace ModCurator.Windows;

/// <summary>
/// Small drawing pieces shared by the sections: cards (a rounded panel behind a group of items, as tall as its
/// content), chips (a coloured label in a rounded box), count pills and icon buttons, so every view has the same look.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Vector4 Pink = new(1f, 0.55f, 0.75f, 1f);
    private static readonly Vector4 Purple = new(0.72f, 0.58f, 1f, 1f);
    private static readonly Vector4 Teal = new(0.35f, 0.85f, 0.80f, 1f);

    /// <summary>Right edge (screen x) for chips that wrap; set by <see cref="Card"/>, else the window's content edge.</summary>
    private static float flowRight;

    private static float CardPad => S(12);

    /// <summary>
    /// A card: begin it, draw its content, dispose it. The background and border are drawn behind the content once it
    /// is known how tall it is. Cards must not be nested and must not contain tables.
    /// </summary>
    private static CardScope Card(float width, Vector4 accent, bool highlighted = false, string? group = null) => new(width, accent, highlighted, group);

    /// <summary>Tallest natural height of the cards of each group: this frame's so far and last frame's.</summary>
    private static readonly Dictionary<string, (int Frame, float Now, float Last)> cardHeights = new();

    private sealed class CardScope : IDisposable
    {
        private readonly Vector2 start;
        private readonly float width;
        private readonly Vector4 accent;
        private readonly bool highlighted;
        private readonly ImDrawListPtr dl;
        private readonly float oldFlow;
        private readonly string? group;

        public CardScope(float width, Vector4 accent, bool highlighted, string? group)
        {
            this.group = group;
            this.width = width;
            this.accent = accent;
            this.highlighted = highlighted;
            dl = ImGui.GetWindowDrawList();
            dl.ChannelsSplit(2);
            dl.ChannelsSetCurrent(1);
            start = ImGui.GetCursorScreenPos();
            ImGui.BeginGroup();
            ImGui.Dummy(new Vector2(width, CardPad * 0.75f));
            ImGui.Indent(CardPad);
            oldFlow = flowRight;
            flowRight = start.X + width - CardPad;
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - CardPad * 2);
        }

        public void Dispose()
        {
            ImGui.PopTextWrapPos();
            flowRight = oldFlow;
            ImGui.Unindent(CardPad);
            ImGui.Dummy(new Vector2(width, CardPad * 0.6f));
            var tallest = 0f;
            if (group != null)
            {
                // Cards of one group are all as tall as the tallest one (measured last frame), so a grid looks even.
                var natural = ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y - start.Y;
                var frame = ImGui.GetFrameCount();
                cardHeights.TryGetValue(group, out var h);
                if (h.Frame != frame)
                    h = (frame, 0, h.Frame == frame - 1 ? h.Now : 0);
                h.Now = Math.Max(h.Now, natural);
                cardHeights[group] = h;
                tallest = h.Last;
                if (h.Last - natural > ImGui.GetStyle().ItemSpacing.Y)
                    ImGui.Dummy(new Vector2(width, h.Last - natural - ImGui.GetStyle().ItemSpacing.Y));
            }
            ImGui.EndGroup();
            var max = new Vector2(start.X + width, Math.Max(ImGui.GetItemRectMax().Y, start.Y + tallest));
            dl.ChannelsSetCurrent(0);
            var bg = ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg];
            dl.AddRectFilled(start, max, ImGui.GetColorU32(bg with { W = highlighted ? 0.75f : 0.45f }), S(8));
            dl.AddRect(start, max, ImGui.GetColorU32(accent with { W = highlighted ? 0.55f : 0.18f }), S(8), ImDrawFlags.None, highlighted ? 1.5f : 1f);
            dl.AddRectFilled(start + new Vector2(0, S(8)), new Vector2(start.X + S(3), max.Y - S(8)), ImGui.GetColorU32(accent with { W = 0.85f }), S(2));
            dl.ChannelsMerge();
        }
    }

    /// <summary>Columns of cards that fill the width: how many and how wide.</summary>
    private static (int Cols, float Width) CardGrid(float minWidth)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var cols = Math.Max(1, (int)((avail + gap) / (S(minWidth) + gap)));
        return (cols, MathF.Floor((avail - gap * (cols - 1)) / cols));
    }

    /// <summary>Width of a chip with this text (and icon).</summary>
    private static float ChipWidth(string text, FontAwesomeIcon? icon)
    {
        var w = ImGui.CalcTextSize(text).X + S(14);
        if (icon is { } i)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
                w += ImGui.CalcTextSize(i.ToIconString()).X + S(5);
        }
        return w;
    }

    /// <summary>
    /// A chip: coloured text in a rounded box. With <paramref name="flow"/> it goes on the same line as the previous
    /// item when it fits, else on the next one. Returns true when clicked.
    /// </summary>
    private static bool Chip(string text, Vector4 color, FontAwesomeIcon? icon = null, bool flow = false, string? id = null)
    {
        var w = ChipWidth(text, icon);
        if (flow)
        {
            var right = flowRight > 0 ? flowRight : ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
            if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + w <= right)
                ImGui.SameLine(0, S(5));
        }
        var h = ImGui.GetTextLineHeight() + S(4);
        var p = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##chip{id ?? text}", new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p, p + new Vector2(w, h), ImGui.GetColorU32(color with { W = hovered && id != null ? 0.30f : 0.16f }), h / 2);
        var x = p.X + S(7);
        if (icon is { } i)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                dl.AddText(new Vector2(x, p.Y + S(2)), ImGui.GetColorU32(color), i.ToIconString());
                x += ImGui.CalcTextSize(i.ToIconString()).X + S(5);
            }
        }
        dl.AddText(new Vector2(x, p.Y + S(2)), ImGui.GetColorU32(color), text);
        return clicked;
    }

    /// <summary>A small count in a rounded box, on the current line (nothing for 0 unless <paramref name="showZero"/>).</summary>
    private static void Pill(int count, Vector4 color, bool showZero = false)
    {
        if (count == 0 && !showZero)
        {
            ImGui.Dummy(Vector2.Zero);
            return;
        }
        var text = count.ToString();
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(S(7), S(1));
        var p = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p, p + size + pad * 2, ImGui.GetColorU32(color with { W = 0.20f }), S(9));
        dl.AddText(p + pad, ImGui.GetColorU32(color), text);
        ImGui.Dummy(size + pad * 2);
    }

    /// <summary>An icon in a colour, then a text, on one line.</summary>
    private static void IconText(FontAwesomeIcon icon, Vector4 iconColor, string text, Vector4? textColor = null)
    {
        Icon(icon, iconColor);
        ImGui.SameLine(0, S(6));
        if (textColor is { } c)
            ImGui.TextColored(c, text);
        else
            ImGui.TextUnformatted(text);
    }

    /// <summary>A flat icon button (no frame until hovered), in a colour.</summary>
    private static bool FlatIcon(FontAwesomeIcon icon, string id, Vector4 color, Vector2 size = default)
    {
        using var transparent = ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero)
            .Push(ImGuiCol.ButtonHovered, color with { W = 0.20f })
            .Push(ImGuiCol.ButtonActive, color with { W = 0.32f })
            .Push(ImGuiCol.Text, color);
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.Button($"{icon.ToIconString()}##{id}", size);
    }

    /// <summary>
    /// Puts the next item at <paramref name="x"/> (window-local, e.g. the right edge minus its width) on this line when it
    /// doesn't cover the previous item, else at that x on the next line. Right-aligned buttons never overlap others in a
    /// narrow window.
    /// </summary>
    private static void SameLineAt(float x)
    {
        var prevEnd = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX() + ImGui.GetStyle().ItemSpacing.X;
        if (x >= prevEnd)
            ImGui.SameLine(x);
        else
            ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), x));
    }

    /// <summary>
    /// Segmented buttons: one choice among a few, side by side as one control (the picked one filled in its colour).
    /// Returns true when the choice changed.
    /// </summary>
    private static bool Segmented(string id, ref int value, IReadOnlyList<string> labels, IReadOnlyList<Vector4>? colors = null)
    {
        var changed = false;
        var rounding = ImGui.GetStyle().FrameRounding;
        using var push = ImRaii.PushId(id);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(S(1), ImGui.GetStyle().ItemSpacing.Y));
        for (var i = 0; i < labels.Count; i++)
        {
            if (i > 0)
                ImGui.SameLine();
            var color = colors != null && i < colors.Count ? colors[i] : Accent;
            var on = value == i;
            using (ImRaii.PushColor(ImGuiCol.Button, on ? color with { W = 0.35f } : ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg])
                       .Push(ImGuiCol.ButtonHovered, color with { W = on ? 0.45f : 0.22f })
                       .Push(ImGuiCol.ButtonActive, color with { W = 0.55f })
                       .Push(ImGuiCol.Text, on ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted))
            using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, i == 0 || i == labels.Count - 1 ? rounding : 0))
            {
                if (ImGui.Button($"{labels[i]}##{i}") && !on)
                {
                    value = i;
                    changed = true;
                }
            }
        }
        return changed;
    }

    /// <summary>
    /// Keeps the next item (<paramref name="width"/> wide) on this line when it fits before the right edge (of the card,
    /// or the window), else lets it go to the next line. Rows of options wrap instead of overflowing.
    /// </summary>
    private static void SameLineIfFits(float width, float spacing = -1)
    {
        var gap = spacing < 0 ? ImGui.GetStyle().ItemSpacing.X : spacing;
        var right = flowRight > 0 ? flowRight : ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + gap + width <= right)
            ImGui.SameLine(0, gap);
    }

    /// <summary>Width of a checkbox with its label.</summary>
    private static float CheckboxWidth(string label) =>
        ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label.Split("##")[0]).X;

    /// <summary>A muted, small-caps style label above a group of items.</summary>
    private static void Caption(string text)
    {
        ImGui.TextColored(Muted, text.ToUpperInvariant());
    }

    /// <summary>A thin bar showing a share (0–1), e.g. a folder's size against the largest.</summary>
    private static void ShareBar(float share, Vector4 color, float width)
    {
        var p = ImGui.GetCursorScreenPos();
        var h = S(4);
        var y = p.Y + (ImGui.GetTextLineHeight() - h) / 2;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(new Vector2(p.X, y), new Vector2(p.X + width, y + h), ImGui.GetColorU32(color with { W = 0.12f }), h / 2);
        if (share > 0)
            dl.AddRectFilled(new Vector2(p.X, y), new Vector2(p.X + Math.Max(h, width * Math.Clamp(share, 0, 1)), y + h), ImGui.GetColorU32(color with { W = 0.75f }), h / 2);
        ImGui.Dummy(new Vector2(width, ImGui.GetTextLineHeight()));
    }
}
