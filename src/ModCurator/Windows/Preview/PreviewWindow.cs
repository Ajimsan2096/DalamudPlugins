using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static ModCurator.Text;

namespace ModCurator.Windows;

/// <summary>
/// A window that lists every change before it happens, with pages for long lists: tick or untick each change, a
/// whole page or everything, filter it, edit the result where allowed, then apply or cancel. Requests with pictures
/// can be shown as a gallery of cards.
/// </summary>
public sealed class PreviewWindow : Window
{
    private static readonly int[] PageSizes = { 25, 50, 100, 200 };
    private static readonly Vector4 Accent = new(0.55f, 0.66f, 1f, 1f);
    private static readonly Vector4 Red = new(1f, 0.47f, 0.47f, 1f);
    private static readonly Vector4 Orange = new(1f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 Blue = new(0.40f, 0.78f, 1f, 1f);
    private static readonly Vector4 GreenButton = new(0.24f, 0.50f, 0.30f, 1f);
    private static readonly Vector4 RedButton = new(0.62f, 0.22f, 0.22f, 1f);

    private PreviewRequest? request;
    private int page;
    private int pageSizeIndex = 1;
    private string filter = string.Empty;
    private List<int> rows = new();
    private string rowsKey = string.Empty;
    private int version;

    public PreviewWindow() : base("###ModCuratorPreview")
    {
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(520, 320), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(900, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Show(PreviewRequest r)
    {
        request = r;
        WindowName = $"{r.Title}###ModCuratorPreview";
        page = 0;
        filter = string.Empty;
        rowsKey = string.Empty;
        version++;
        IsOpen = true;
        BringToFront();
    }

    public override void OnClose() => request = null;

    private static float S(float px) => px * ImGuiHelpers.GlobalScale;

    private static Vector4 Muted
    {
        get
        {
            var t = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            return t with { W = t.W * 0.68f };
        }
    }

    private static void Icon(FontAwesomeIcon icon, Vector4 color)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(color, icon.ToIconString());
    }

    private static bool FlatButton(FontAwesomeIcon icon, string label, string id)
    {
        using var colors = ImRaii.PushColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.6f })
            .Push(ImGuiCol.ButtonHovered, Accent with { W = 0.25f });
        var start = ImGui.GetCursorScreenPos();
        float iconW;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            iconW = ImGui.CalcTextSize(icon.ToIconString()).X;
        var pad = ImGui.GetStyle().FramePadding;
        var w = iconW + S(6) + ImGui.CalcTextSize(label).X + pad.X * 2;
        var clicked = ImGui.Button($"##{id}", new Vector2(w, ImGui.GetFrameHeight()));
        var dl = ImGui.GetWindowDrawList();
        var col = ImGui.GetColorU32(ImGuiCol.Text);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(start + pad, col, icon.ToIconString());
        dl.AddText(start + pad + new Vector2(iconW + S(6), 0), col, label);
        return clicked;
    }

    public override void Draw()
    {
        if (request is not { } r)
        {
            IsOpen = false;
            return;
        }
        var tone = r.Danger ? Red : Accent;
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, S(6));

        // ---------------------------------------------------------------- title and intro
        Icon(r.Icon, tone);
        ImGui.SameLine(0, S(8));
        ImGui.TextColored(tone, r.Title);
        if (r.Intro.Length > 0)
        {
            var dl = ImGui.GetWindowDrawList();
            dl.ChannelsSplit(2);
            dl.ChannelsSetCurrent(1);
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            ImGui.BeginGroup();
            ImGui.Dummy(new Vector2(width, S(6)));
            ImGui.Indent(S(12));
            Icon(r.Danger ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.InfoCircle, tone);
            ImGui.SameLine(0, S(8));
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - S(48));
            ImGui.TextColored(Muted, r.Intro);
            ImGui.PopTextWrapPos();
            ImGui.Unindent(S(12));
            ImGui.Dummy(new Vector2(width, S(4)));
            ImGui.EndGroup();
            dl.ChannelsSetCurrent(0);
            dl.AddRectFilled(start, new Vector2(start.X + width, ImGui.GetItemRectMax().Y), ImGui.GetColorU32(tone with { W = 0.08f }), S(8));
            dl.AddRectFilled(start + new Vector2(0, S(6)), new Vector2(start.X + S(3), ImGui.GetItemRectMax().Y - S(6)), ImGui.GetColorU32(tone with { W = 0.8f }), S(2));
            dl.ChannelsMerge();
        }
        ImGui.Spacing();
        r.Options?.Invoke();

        var key = $"{filter}\n{version}";
        if (key != rowsKey)
        {
            rowsKey = key;
            rows = Enumerable.Range(0, r.Items.Count).Where(i =>
            {
                if (filter.Length == 0)
                    return true;
                var it = r.Items[i];
                return it.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) || it.From.Contains(filter, StringComparison.OrdinalIgnoreCase)
                       || it.To.Contains(filter, StringComparison.OrdinalIgnoreCase) || it.Note.Contains(filter, StringComparison.OrdinalIgnoreCase);
            }).ToList();
        }
        var size = PageSizes[pageSizeIndex];
        var pages = Math.Max(1, (rows.Count + size - 1) / size);
        page = Math.Clamp(page, 0, pages - 1);
        var shown = rows.Skip(page * size).Take(size).ToList();
        var selected = r.Items.Count(x => x.Selected);

        // ---------------------------------------------------------------- toolbar
        if (r.Items.Count > 6)
        {
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.InputTextWithHint("##filter", T("filter…", "filtrar…"), ref filter, 200))
                page = 0;
            ImGui.SameLine();
        }
        if (FlatButton(FontAwesomeIcon.CheckSquare, T("All", "Todos"), "all"))
            foreach (var i in rows)
                r.Items[i].Selected = true;
        ImGui.SameLine(0, S(4));
        if (FlatButton(FontAwesomeIcon.Square, T("None", "Ninguno"), "none"))
            foreach (var i in rows)
                r.Items[i].Selected = false;
        if (pages > 1)
        {
            ImGui.SameLine(0, S(4));
            if (FlatButton(FontAwesomeIcon.CheckDouble, T("This page", "Esta página"), "page"))
            {
                var all = shown.All(i => r.Items[i].Selected);
                foreach (var i in shown)
                    r.Items[i].Selected = !all;
            }
        }
        ImGui.SameLine(0, S(14));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(selected > 0 ? tone : Muted, TF("{0} of {1} selected", "{0} de {1} seleccionados", selected, r.Items.Count));
        if (rows.Count != r.Items.Count)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, TF("({0} match the filter)", "({0} coinciden con el filtro)", rows.Count));
        }

        // ---------------------------------------------------------------- list or gallery
        var footer = ImGui.GetFrameHeightWithSpacing() + S(14);
        var listSize = new Vector2(0, ImGui.GetContentRegionAvail().Y - footer);
        if (r.Gallery)
            DrawGallery(r, shown, listSize, tone);
        else
            DrawList(r, shown, listSize);

        // ---------------------------------------------------------------- footer: pages, cancel, apply
        ImGui.Dummy(new Vector2(0, S(4)));
        if (pages > 1)
        {
            using (ImRaii.Disabled(page == 0))
            {
                if (FlatButton(FontAwesomeIcon.AngleDoubleLeft, string.Empty, "first"))
                    page = 0;
                ImGui.SameLine(0, S(2));
                if (FlatButton(FontAwesomeIcon.AngleLeft, string.Empty, "prev"))
                    page--;
            }
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(TF("Page {0} of {1}", "Página {0} de {1}", page + 1, pages));
            ImGui.SameLine();
            using (ImRaii.Disabled(page >= pages - 1))
            {
                if (FlatButton(FontAwesomeIcon.AngleRight, string.Empty, "next"))
                    page++;
                ImGui.SameLine(0, S(2));
                if (FlatButton(FontAwesomeIcon.AngleDoubleRight, string.Empty, "last"))
                    page = pages - 1;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(S(100));
            var names = PageSizes.Select(x => TF("{0} / page", "{0} / pág.", x)).ToArray();
            if (ImGui.Combo("##size", ref pageSizeIndex, names, names.Length))
                page = 0;
            ImGui.SameLine();
        }
        var busy = r.Busy?.Invoke() ?? false;
        if (busy)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Orange, T("Wait until the current task finishes.", "Espera a que termine la tarea en curso."));
            ImGui.SameLine();
        }

        var applyText = string.Format(r.ApplyLabel, selected);
        var cancelText = T("Cancel", "Cancelar");
        var pad = ImGui.GetStyle().FramePadding.X * 2;
        var applyW = ImGui.CalcTextSize(applyText).X + pad + S(30);
        var cancelW = ImGui.CalcTextSize(cancelText).X + pad + S(30);
        // Right-aligned; on the next line when the page controls leave no room (never on top of them).
        var buttonsX = ImGui.GetContentRegionMax().X - applyW - cancelW - ImGui.GetStyle().ItemSpacing.X;
        var prevEnd = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetStyle().ItemSpacing.X;
        if (buttonsX >= prevEnd)
            ImGui.SameLine(buttonsX);
        else
            ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), buttonsX));
        if (FlatButton(FontAwesomeIcon.Times, cancelText, "cancel"))
        {
            IsOpen = false;
            request = null;
            return;
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(selected == 0 || busy))
        {
            var color = r.Danger ? RedButton : GreenButton;
            using (ImRaii.PushColor(ImGuiCol.Button, color).Push(ImGuiCol.ButtonHovered, (color * 1.2f) with { W = 1f }).Push(ImGuiCol.ButtonActive, (color * 1.35f) with { W = 1f }))
            {
                var start = ImGui.GetCursorScreenPos();
                if (ImGui.Button("##apply", new Vector2(applyW, ImGui.GetFrameHeight())))
                {
                    var chosen = r.Items.Where(x => x.Selected).ToList();
                    r.Apply(chosen);
                    IsOpen = false;
                    request = null;
                }
                var dl = ImGui.GetWindowDrawList();
                var col = ImGui.GetColorU32(ImGuiCol.Text);
                var p = start + ImGui.GetStyle().FramePadding + new Vector2(S(6), 0);
                using (ImRaii.PushFont(UiBuilder.IconFont))
                    dl.AddText(p, col, (r.Danger ? FontAwesomeIcon.Trash : FontAwesomeIcon.Check).ToIconString());
                dl.AddText(p + new Vector2(S(20), 0), col, applyText);
            }
        }
    }

    private static void DrawList(PreviewRequest r, List<int> shown, Vector2 size)
    {
        using var cell = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, new Vector2(S(6), S(4)));
        using var table = ImRaii.Table("preview", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.PadOuterX
                                                     | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp, size);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("##on", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn(r.LabelHeader, ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn(r.FromHeader, ImGuiTableColumnFlags.WidthStretch, 1.8f);
        ImGui.TableSetupColumn(r.ToHeader, ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableHeadersRow();
        foreach (var i in shown)
        {
            var it = r.Items[i];
            using var id = ImRaii.PushId(i);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var on = it.Selected;
            if (ImGui.Checkbox("##on", ref on))
                it.Selected = on;
            ImGui.TableNextColumn();
            if (it.Warn)
            {
                Icon(FontAwesomeIcon.ExclamationTriangle, Orange);
                ImGui.SameLine();
            }
            using (ImRaii.PushColor(ImGuiCol.Text, Muted, !it.Selected))
                ImGui.TextUnformatted(it.Label);
            if (it.Note.Length > 0 && ImGui.IsItemHovered())
                ImGui.SetTooltip(it.Note);
            ImGui.TableNextColumn();
            if (it.From.Length > 0)
            {
                ImGui.TextColored(Muted, it.From);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(it.From);
            }
            ImGui.TableNextColumn();
            if (r.Editable)
            {
                ImGui.SetNextItemWidth(-1);
                var to = it.To;
                if (ImGui.InputText("##to", ref to, 300))
                {
                    it.To = to;
                    it.Selected = true;
                }
            }
            else if (it.To.Length > 0)
            {
                Icon(FontAwesomeIcon.ArrowRight, Muted);
                ImGui.SameLine(0, S(6));
                ImGui.TextColored(r.Danger ? Red : Blue, it.To);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(it.Note.Length > 0 ? $"{it.To}\n{it.Note}" : it.To);
            }
        }
    }

    /// <summary>The items as cards with their picture: click a card to tick or untick it.</summary>
    private static void DrawGallery(PreviewRequest r, List<int> shown, Vector2 size, Vector4 tone)
    {
        using var child = ImRaii.Child("##gallery", size, false);
        if (!child)
            return;
        var w = S(140);
        var imgH = MathF.Round(w * 4 / 3);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var cols = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (w + gap)));
        var cardH = imgH + ImGui.GetTextLineHeight() * 2 + S(10);
        var n = 0;
        foreach (var i in shown)
        {
            var it = r.Items[i];
            using var id = ImRaii.PushId(i);
            if (n++ % cols != 0)
                ImGui.SameLine();
            var p = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##card", new Vector2(w, cardH)))
                it.Selected = !it.Selected;
            var hovered = ImGui.IsItemHovered();
            if (hovered && it.Note.Length > 0)
                ImGui.SetTooltip(it.Note);
            var dl = ImGui.GetWindowDrawList();
            var round = S(8);
            var alpha = it.Selected ? 1f : 0.35f;
            if (it.Picture?.Invoke() is { } tex)
                {
                // Fill the card without stretching: crop the longer side from the centre.
                var ia = tex.Size.X / Math.Max(1f, tex.Size.Y);
                var ba = w / imgH;
                var (uv0, uv1) = ia > ba ? (new Vector2((1 - ba / ia) / 2, 0), new Vector2((1 + ba / ia) / 2, 1))
                                         : (new Vector2(0, (1 - ia / ba) / 2), new Vector2(1, (1 + ia / ba) / 2));
                dl.AddImageRounded(tex.Handle, p, p + new Vector2(w, imgH), uv0, uv1, ImGui.GetColorU32(new Vector4(1, 1, 1, alpha)), round);
            }
            else
            {
                dl.AddRectFilled(p, p + new Vector2(w, imgH), ImGui.GetColorU32(ImGuiCol.FrameBg), round);
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    var icon = FontAwesomeIcon.Image.ToIconString();
                    var isz = ImGui.CalcTextSize(icon);
                    dl.AddText(p + new Vector2((w - isz.X) / 2, (imgH - isz.Y) / 2), ImGui.GetColorU32(Muted), icon);
                }
            }
            if (it.Selected)
                dl.AddRect(p, p + new Vector2(w, imgH), ImGui.GetColorU32(tone), round, ImDrawFlags.None, S(2));
            else if (hovered)
                dl.AddRect(p, p + new Vector2(w, imgH), ImGui.GetColorU32(Muted), round, ImDrawFlags.None, S(1));
            // Tick in the corner.
            var box = p + new Vector2(w - S(26), S(6));
            dl.AddRectFilled(box, box + new Vector2(S(20)), ImGui.GetColorU32(it.Selected ? tone : new Vector4(0, 0, 0, 0.55f)), S(5));
            if (it.Selected)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    var check = FontAwesomeIcon.Check.ToIconString();
                    var cs = ImGui.CalcTextSize(check);
                    dl.AddText(box + (new Vector2(S(20)) - cs) / 2, 0xFF000000, check);
                }
            }
            // Name and folder.
            var name = Fit(it.Label, w);
            var y = p.Y + imgH + S(4);
            dl.AddText(new Vector2(p.X + (w - ImGui.CalcTextSize(name).X) / 2, y), ImGui.GetColorU32(it.Selected ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted), name);
            var from = Fit(it.From, w);
            dl.AddText(new Vector2(p.X + (w - ImGui.CalcTextSize(from).X) / 2, y + ImGui.GetTextLineHeight()), ImGui.GetColorU32(Muted), from);
        }
    }

    private static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        var s = text;
        while (s.Length > 1 && ImGui.CalcTextSize(s + "…").X > width)
            s = s[..^1];
        return s.TrimEnd() + "…";
    }
}
