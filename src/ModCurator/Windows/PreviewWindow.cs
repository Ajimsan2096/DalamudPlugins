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
}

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
    /// <summary>Disables the apply button while something else runs.</summary>
    public Func<bool>? Busy { get; init; }
}

/// <summary>
/// A window that lists every change before it happens, with pages for long lists: tick or untick each change, a
/// whole page or everything, filter it, edit the result where allowed, then apply or cancel.
/// </summary>
public sealed class PreviewWindow : Window
{
    private static readonly int[] PageSizes = { 25, 50, 100, 200 };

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

    public override void Draw()
    {
        if (request is not { } r)
        {
            IsOpen = false;
            return;
        }

        if (r.Intro.Length > 0)
            ImGui.TextWrapped(r.Intro);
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
        ImGui.SetNextItemWidth(S(200));
        if (ImGui.InputTextWithHint("##filter", T("filter…", "filtrar…"), ref filter, 200))
            page = 0;
        ImGui.SameLine();
        ImGui.TextUnformatted(TF("{0} of {1} selected", "{0} de {1} seleccionados", selected, r.Items.Count));
        if (rows.Count != r.Items.Count)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, TF("({0} match the filter)", "({0} coinciden con el filtro)", rows.Count));
        }

        if (ImGui.SmallButton(T("Select all", "Marcar todos")))
            foreach (var i in rows)
                r.Items[i].Selected = true;
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Select none", "Desmarcar todos")))
            foreach (var i in rows)
                r.Items[i].Selected = false;
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Select this page", "Marcar esta página")))
            foreach (var i in shown)
                r.Items[i].Selected = true;
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Unselect this page", "Desmarcar esta página")))
            foreach (var i in shown)
                r.Items[i].Selected = false;
        if (filter.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, T("(only what matches the filter)", "(solo lo que coincide con el filtro)"));
        }

        // ---------------------------------------------------------------- list
        var footer = ImGui.GetFrameHeightWithSpacing() * 2.3f;
        using (var table = ImRaii.Table("preview", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                       | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp,
                                        new Vector2(0, ImGui.GetContentRegionAvail().Y - footer)))
        {
            if (table)
            {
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
                        using (ImRaii.PushFont(UiBuilder.IconFont))
                            ImGui.TextColored(new Vector4(1f, 0.72f, 0.35f, 1f), FontAwesomeIcon.ExclamationTriangle.ToIconString());
                        ImGui.SameLine();
                    }
                    ImGui.TextUnformatted(it.Label);
                    if (it.Note.Length > 0 && ImGui.IsItemHovered())
                        ImGui.SetTooltip(it.Note);
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Muted, it.From);
                    if (it.From.Length > 0 && ImGui.IsItemHovered())
                        ImGui.SetTooltip(it.From);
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
                    else
                    {
                        ImGui.TextColored(new Vector4(0.40f, 0.78f, 1f, 1f), it.To);
                        if (it.To.Length > 0 && ImGui.IsItemHovered())
                            ImGui.SetTooltip(it.Note.Length > 0 ? $"{it.To}\n{it.Note}" : it.To);
                    }
                }
            }
        }

        // ---------------------------------------------------------------- pages
        using (ImRaii.Disabled(page == 0))
        {
            if (ImGui.Button("«"))
                page = 0;
            ImGui.SameLine();
            if (ImGui.Button("‹"))
                page--;
        }
        ImGui.SameLine();
        ImGui.TextUnformatted(TF("Page {0} of {1}", "Página {0} de {1}", page + 1, pages));
        ImGui.SameLine();
        using (ImRaii.Disabled(page >= pages - 1))
        {
            if (ImGui.Button("›"))
                page++;
            ImGui.SameLine();
            if (ImGui.Button("»"))
                page = pages - 1;
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(90));
        var names = PageSizes.Select(x => TF("{0} / page", "{0} / pág.", x)).ToArray();
        if (ImGui.Combo("##size", ref pageSizeIndex, names, names.Length))
            page = 0;

        // ---------------------------------------------------------------- apply
        var busy = r.Busy?.Invoke() ?? false;
        using (ImRaii.Disabled(selected == 0 || busy))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.20f, 0.45f, 0.25f, 1f), selected > 0))
            {
                if (ImGui.Button(string.Format(r.ApplyLabel, selected)))
                {
                    var chosen = r.Items.Where(x => x.Selected).ToList();
                    r.Apply(chosen);
                    IsOpen = false;
                    request = null;
                }
            }
        }
        if (busy)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, T("Wait until the current task finishes.", "Espera a que termine la tarea en curso."));
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
        {
            IsOpen = false;
            request = null;
        }
    }
}
