using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using SkinStudio.Formats;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// Groups of the layer list (each effect as one unit: a scar, a glow, wet skin, or a group you make, see
/// <see cref="LayerGroups"/>) as one row of the list with their own panel; copying and pasting layers (to another project, character or body); saving a layer
/// or a group as PNG pictures.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>Groups unfolded in the list (by key): folded by default, so many effects stay a short list.</summary>
    private readonly HashSet<string> openGroups = new();
    /// <summary>The group whose row is selected (its panel shows instead of one layer's), or null.</summary>
    private string? selectedLink;
    /// <summary>Layers copied (Ctrl+C), frozen: pasted as new layers any number of times, in any project.</summary>
    private List<Layer>? clipboard;

    /// <summary>The group selected in the list, with its members, when its row (not one of its layers) is selected.</summary>
    private List<Layer>? SelectedGroupMembers()
    {
        if (selectedLink == null || Ed.Selected is not { } sel || LayerGroups.KeyOf(sel) != selectedLink)
            return null;
        var members = LayerGroups.Members(Layers, selectedLink);
        return LayerGroups.Rows(members).Any(r => r.IsGroup) ? members : null;
    }

    /// <summary>The layer a group's row selects (and its brush strokes start from): a scar's relief, else its top layer.</summary>
    private static Layer Primary(IReadOnlyList<Layer> members) =>
        (LayerGroups.PaintedTogether(members) ? members.FirstOrDefault(l => l.Kind == LayerKind.Normal && l.LinkId.Length > 0) : null)
        ?? members[^1];

    /// <summary>The rows of a section of the list: its layers, with each group as one row and its layers under it when unfolded.</summary>
    private void DrawSectionRows(LayerSection section)
    {
        foreach (var row in LayerGroups.Rows(section.Layers))
        {
            if (!row.IsGroup)
            {
                DrawLayerRow(row.Layers[0]);
                continue;
            }
            if (!DrawGroupRow(row.Key!, row.Layers))
                continue;
            using var indent = ImRaii.PushIndent(S(16));
            foreach (var l in row.Layers)
                DrawLayerRow(l);
        }
    }

    /// <summary>How many rows a section shows (for the height of the list).</summary>
    private int RowCount(LayerSection section) =>
        LayerGroups.Rows(section.Layers).Sum(r => r.IsGroup && openGroups.Contains(r.Key!) ? 1 + r.Layers.Count : 1);

    /// <summary>A group's row: show/hide all, fold, its name, colour and how many layers. True when it is unfolded.</summary>
    private bool DrawGroupRow(string key, List<Layer> members)
    {
        using var id = ImRaii.PushId("grp" + key);
        var open = openGroups.Contains(key);
        var anyVisible = members.Any(l => l.Visible);
        if (Ui.GhostButton("vis", anyVisible ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                           T("Show or hide the whole group.", "Muestra u oculta todo el grupo."), anyVisible ? null : Muted))
            afterLayerList = () => Edit(() => members.ForEach(l => l.Visible = !anyVisible));
        ImGui.SameLine(0, S(2));
        if (Ui.GhostButton("fold", open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight,
                           open ? T("Fold the group", "Plegar el grupo") : T("Unfold the group to see and change its layers one by one", "Desplegar el grupo para ver y cambiar sus capas una a una")))
        {
            if (open)
                openGroups.Remove(key);
            else
                openGroups.Add(key);
            open = !open;
        }
        ImGui.SameLine(0, S(2));
        var together = LayerGroups.PaintedTogether(members);
        var selected = selectedLink == key && Ed.Selected is { } sel && LayerGroups.KeyOf(sel) == key;
        var primary = Primary(members);
        var onOther = primary.Mode == PlacementMode.Uv && primary.GroupKey != selectedGroup;
        var rowStart = ImGui.GetCursorScreenPos();
        if (ImGui.Selectable("##grp", selected, ImGuiSelectableFlags.AllowItemOverlap | ImGuiSelectableFlags.AllowDoubleClick, new Vector2(0, ImGui.GetFrameHeight())))
        {
            SelectGroup(key, members);
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                if (open)
                    openGroups.Remove(key);
                else
                    openGroups.Add(key);
            }
        }
        var rowMin = ImGui.GetItemRectMin();
        var rowMax = ImGui.GetItemRectMax();
        Tooltip(together
            ? T("Layers painted together: one brush stroke paints all of them. Click to change the whole group; double-click or the arrow to open it.",
                "Capas pintadas juntas: un trazo del pincel las pinta todas. Clic para cambiar todo el grupo; doble clic o la flecha para abrirlo.")
            : T("A group: its layers are kept together and each can be changed on its own. Click to see them all in one panel; double-click or the arrow to open it. Drag a layer onto this row to put it in.",
                "Un grupo: sus capas van juntas y cada una se cambia por separado. Clic para verlas todas en un panel; doble clic o la flecha para abrirlo. Arrastra una capa a esta fila para meterla."));
        GroupDropTarget(key, members);
        GroupRowMenu(key, members);

        var dl = ImGui.GetWindowDrawList();
        var y = rowStart.Y + (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2;
        var x = rowStart.X + S(4);
        var icon = together ? FontAwesomeIcon.LayerGroup : open ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder;
        var iconColour = together ? Ui.Relief : Ui.Accent;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(anyVisible ? iconColour : iconColour with { W = 0.45f }), icon.ToIconString());
        x += Ui.IconWidth(FontAwesomeIcon.LayerGroup) + S(6);
        // The colour it paints, as a small swatch.
        if (GroupColour(members) is { } colour)
        {
            var h = ImGui.GetTextLineHeight();
            dl.AddRectFilled(new Vector2(x, y + h * 0.15f), new Vector2(x + h * 0.7f, y + h * 0.85f), ImGui.GetColorU32(colour with { W = 1f }), S(2));
            dl.AddRect(new Vector2(x, y + h * 0.15f), new Vector2(x + h * 0.7f, y + h * 0.85f), 0x80000000, S(2));
            x += h * 0.7f + S(6);
        }
        var trashW = Ui.IconButtonWidth(FontAwesomeIcon.Trash);
        var count = $"· {members.Count}";
        var countW = ImGui.CalcTextSize(count).X;
        var name = Fit(LayerGroups.NameOf(members), rowMax.X - x - trashW - countW - S(12));
        var textColour = ImGui.GetColorU32(onOther || !anyVisible ? Muted : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
        dl.AddText(new Vector2(x, y), textColour, name);
        dl.AddText(new Vector2(x + ImGui.CalcTextSize(name).X + S(6), y), ImGui.GetColorU32(Muted), count);
        var hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && ImGui.IsMouseHoveringRect(rowMin, rowMax);
        if ((hovered || selected) && !ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            ImGui.SameLine();
            ImGui.SetCursorScreenPos(new Vector2(rowMax.X - trashW, rowMin.Y));
            if (Ui.GhostButton("delGroup", FontAwesomeIcon.Trash, T("Delete the whole group. Ctrl+Z brings it back.", "Borrar todo el grupo. Ctrl+Z lo recupera."), Ui.Danger))
                afterLayerList = () => DeleteGroup(members);
        }
        return open;
    }

    /// <summary>A layer dragged onto a group's row goes into the group (next to its layers), in one undo step.</summary>
    private void GroupDropTarget(string key, List<Layer> members)
    {
        if (!ImGui.BeginDragDropTarget())
            return;
        var payload = ImGui.AcceptDragDropPayload(LayerPayload, ImGuiDragDropFlags.None);
        if (!payload.IsNull && payload.IsDelivery() && draggedLayer is { } from)
        {
            var moving = Layers.FirstOrDefault(x => x.Id == from);
            if (moving != null && LayerGroups.KeyOf(moving) != key)
                afterLayerList = () =>
                {
                    Ed.MoveOnto(moving, members[^1], () => LayerGroups.Join(moving, members));
                    openGroups.Add(key);
                };
            draggedLayer = null;
        }
        ImGui.EndDragDropTarget();
    }

    private void SelectGroup(string key, IReadOnlyList<Layer> members)
    {
        selectedLink = key;
        var primary = Primary(members);
        Ed.SelectedId = primary.Id;
        if (primary.Mode == PlacementMode.Uv && primary.GroupKey != selectedGroup && Ws.Group(primary.GroupKey) != null)
            selectedGroup = primary.GroupKey;
    }

    private void DeleteGroup(IReadOnlyList<Layer> members)
    {
        Ed.DeleteAll(members);
        selectedLink = null;
    }

    /// <summary>Right-click on a group: show or hide, copy, save as PNG, ungroup, delete.</summary>
    private void GroupRowMenu(string key, List<Layer> members)
    {
        if (!ImGui.BeginPopupContextItem("##groupMenu"))
            return;
        SelectGroup(key, members);
        var anyVisible = members.Any(l => l.Visible);
        if (ImGui.MenuItem(anyVisible ? T("Hide", "Ocultar") : T("Show", "Mostrar")))
            afterLayerList = () => Edit(() => members.ForEach(l => l.Visible = !anyVisible));
        if (ImGui.MenuItem(T("Copy", "Copiar"), "Ctrl+C"))
            CopyLayers(members);
        if (ImGui.MenuItem(T("Save as PNG…", "Guardar como PNG…")))
            ExportLayers(members, LayerGroups.NameOf(members));
        if (ImGui.MenuItem(T("Ungroup (paint each layer on its own)", "Desagrupar (pintar cada capa por separado)")))
            afterLayerList = () =>
            {
                Edit(() => LayerGroups.Ungroup(members));
                selectedLink = null;
            };
        ImGui.Separator();
        using (ImRaii.PushColor(ImGuiCol.Text, Ui.Danger))
            if (ImGui.MenuItem(T("Delete the group", "Borrar el grupo")))
                afterLayerList = () => DeleteGroup(members);
        ImGui.EndPopup();
    }

    /// <summary>
    /// For a layer's right-click menu: put it in a new group or in one of the groups there are, or take it out of its
    /// group.
    /// </summary>
    private void LayerGroupMenuItems(Layer l)
    {
        if (LayerGroups.KeyOf(l).Length > 0 && LayerGroups.Rows(Layers).Any(r => r.IsGroup && r.Layers.Contains(l)))
        {
            if (ImGui.MenuItem(T("Take out of the group", "Sacar del grupo")))
                afterLayerList = () => Edit(() => LayerGroups.Leave(l));
            return;
        }
        if (!ImGui.BeginMenu(T("Put in a group", "Meter en un grupo")))
            return;
        if (ImGui.MenuItem(T("New group", "Grupo nuevo")))
            afterLayerList = () =>
            {
                string key = string.Empty;
                Edit(() => key = LayerGroups.NewGroup(Layers, new[] { l }, T("Group", "Grupo")));
                SelectGroup(key, new[] { l });
                openGroups.Add(key);
            };
        var groups = LayerGroups.Rows(Layers.Reverse().ToList()).Where(r => r.IsGroup).ToList();
        if (groups.Count > 0)
            ImGui.Separator();
        foreach (var g in groups)
            if (ImGui.MenuItem(LayerGroups.NameOf(g.Layers) + "##" + g.Key))
            {
                var members = LayerGroups.Members(Layers, g.Key!);
                afterLayerList = () =>
                {
                    Ed.MoveOnto(l, members[^1], () => LayerGroups.Join(l, members));
                    openGroups.Add(g.Key!);
                };
            }
        ImGui.EndMenu();
    }

    /// <summary>The colour a group paints (its colour layer's single colour, else what its brush paints), or null.</summary>
    private static Vector4? GroupColour(IEnumerable<Layer> members)
    {
        if (members.LastOrDefault(l => l.Kind == LayerKind.Color) is not { } c)
            return null;
        if (c.TintMode == TintMode.Replace)
            return c.Tint;
        if (c.PaintValue is { } p)
            return p * new Vector4(c.Tint.X, c.Tint.Y, c.Tint.Z, 1f);
        return c.Painted || c.Tint != Vector4.One ? c.Tint : null;
    }

    /// <summary>
    /// The panel of a selected group: its name, its colour when it is a scar, and every layer in it with its own
    /// visibility and strength, so each effect is changed on its own.
    /// </summary>
    private void DrawGroupProperties(List<Layer> members)
    {
        var key = LayerGroups.KeyOf(members[0]);
        using var id = ImRaii.PushId("groupProps" + key);
        var propsStart = ImGui.GetCursorScreenPos();
        Ui.Section(T("Selected group", "Grupo seleccionado"), FontAwesomeIcon.LayerGroup, right: members.Count.ToString());
        if (Ui.GhostButton("copy", FontAwesomeIcon.Copy, T("Copy the group (Ctrl+C): paste it (Ctrl+V) in another project, on another character or after reading another body.",
                                                          "Copiar el grupo (Ctrl+C): pégalo (Ctrl+V) en otro proyecto, en otro personaje o tras leer otro cuerpo.")))
            CopyLayers(members);
        ImGui.SameLine();
        if (Ui.GhostButton("png", FontAwesomeIcon.FileExport, T("Save as PNG pictures (one per layer, with a transparent background): the relief as a normal map with only the scar, to use on another body or in another program.",
                                                               "Guardar como imágenes PNG (una por capa, con el fondo transparente): el relieve como normal map solo con la cicatriz, para usarlo en otro cuerpo o en otro programa.")))
            ExportLayers(members, LayerGroups.NameOf(members));
        ImGui.SameLine();
        if (Ui.GhostButton("ungroup", FontAwesomeIcon.Unlink, T("Ungroup: each layer is painted on its own again.", "Desagrupar: cada capa vuelve a pintarse por separado.")))
        {
            Edit(() => LayerGroups.Ungroup(members));
            selectedLink = null;
            return;
        }
        ImGui.SameLine();
        if (Ui.GhostButton("del", FontAwesomeIcon.Trash, T("Delete the whole group", "Borrar todo el grupo"), Ui.Danger))
        {
            DeleteGroup(members);
            return;
        }

        var name = LayerGroups.NameOf(members);
        ImGui.SetNextItemWidth(FieldWidth);
        if (ImGui.InputText(T("Name", "Nombre"), ref name, 80))
            LayerGroups.Rename(members, name);
        if (ImGui.IsItemActivated())
            Ed.Begin();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ed.End();

        var together = LayerGroups.PaintedTogether(members);
        if (together && members.FirstOrDefault(l => l.Kind == LayerKind.Color && l.Painted && l.LinkId.Length > 0) is { } colour)
        {
            var c = GroupColour(members) ?? Vector4.One;
            var rgb = new Vector3(c.X, c.Y, c.Z);
            ImGui.SetNextItemWidth(FieldWidth);
            if (ImGui.ColorEdit3(T("Colour", "Color"), ref rgb))
            {
                // One colour for all it painted (and what the brush paints next).
                colour.TintMode = TintMode.Replace;
                colour.Tint = new Vector4(rgb, 1f);
                if (colour.PaintValue is { } p)
                    colour.PaintValue = new Vector4(rgb, p.W);
            }
            TrackEdit();
            Tooltip(T("The colour of the whole group: what is already painted and what the brush paints next.",
                      "El color de todo el grupo: lo que ya está pintado y lo que el pincel pinte después."));
        }

        // Every layer of the group, top first: shown or hidden, its strength, and a button to open it alone.
        ImGui.Dummy(Ui.S(0, 2));
        ImGui.TextColored(Muted, T("Its layers", "Sus capas"));
        foreach (var m in members.AsEnumerable().Reverse())
            DrawGroupMember(m);

        Ui.Hint(together
            ? T("One brush stroke paints every visible layer of the group. Open a layer (its sliders button) to change everything about it.",
                "Un trazo del pincel pinta todas las capas visibles del grupo. Abre una capa (su botón de ajustes) para cambiarlo todo de ella.")
            : T("Each layer is painted on its own: choose one (its sliders button) to paint on it or change everything about it. Drag layers onto the group's row to add them.",
                "Cada capa se pinta por separado: elige una (su botón de ajustes) para pintar en ella o cambiarlo todo de ella. Arrastra capas a la fila del grupo para añadirlas."));
        Spot("left.properties", propsStart);
        if (Primary(members) is { NeedsPicture: true } primary)
            DrawTools(primary);
    }

    /// <summary>One layer in the group's panel: eye, kind, name, open it alone, and its main slider.</summary>
    private void DrawGroupMember(Layer m)
    {
        using var id = ImRaii.PushId("member" + m.Id);
        if (Ui.GhostButton("vis", m.Visible ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                           T("Show or hide this layer.", "Muestra u oculta esta capa."), m.Visible ? null : Muted))
            Edit(() => m.Visible = !m.Visible);
        ImGui.SameLine();
        Ui.Icon(KindIcon(m.Kind), m.Visible ? KindColor(m.Kind) : KindColor(m.Kind) with { W = 0.45f });
        ImGui.SameLine();
        var openW = Ui.IconButtonWidth(FontAwesomeIcon.SlidersH);
        var label = m.Name.Length > 0 ? m.Name : Path.GetFileName(m.ImagePath);
        ImGui.TextColored(m.Visible ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted, Fit(label, ImGui.GetContentRegionAvail().X - openW - S(8)));
        Ui.AlignRight(openW);
        if (Ui.GhostButton("open", FontAwesomeIcon.SlidersH, T("Open this layer alone: all its settings, and the brush paints on it.",
                                                              "Abrir esta capa sola: todos sus ajustes, y el pincel pinta en ella.")))
        {
            Ed.SelectedId = m.Id;
            selectedLink = null;
            openGroups.Add(LayerGroups.KeyOf(m));
        }
        using var indent = ImRaii.PushIndent(S(28));
        switch (m.Kind)
        {
            case LayerKind.Normal:
                SliderEdit(T("Relief depth", "Profundidad del relieve"), m.Strength, 0f, 2f, "%.2f", v => m.Strength = v);
                Tooltip(T("How raised (or sunk) the relief is: 0 flat, 1 as painted, 2 twice as deep.",
                          "Cuánto sobresale (o se hunde) el relieve: 0 plano, 1 como se pintó, 2 el doble."));
                break;
            case LayerKind.Mask:
                SliderEdit(T("Shine", "Brillo"), m.Opacity, 0f, 1f, "%.2f", v => m.Opacity = v);
                break;
            case LayerKind.Material:
                SliderEdit(T("Strength", "Intensidad"), m.FinishStrength, 0f, 1f, "%.2f", v => m.FinishStrength = v);
                break;
            default:
                SliderEdit(T("Colour strength", "Intensidad del color"), m.Opacity, 0f, 1f, "%.2f", v => m.Opacity = v);
                break;
        }
    }

    // ------------------------------------------------------------------ copy and paste

    /// <summary>Copies layers for pasting (Ctrl+V), here or in another project, on another character or body.</summary>
    private void CopyLayers(IEnumerable<Layer> layers)
    {
        var list = layers.ToList();
        if (list.Count == 0)
            return;
        clipboard = list.Select(l => l.Snapshot()).ToList();
        Plugin.Notify(list.Count == 1
            ? T("Layer copied: paste it with Ctrl+V (also in another project or on another body).", "Capa copiada: pégala con Ctrl+V (también en otro proyecto o en otro cuerpo).")
            : TF("{0} layers copied: paste them with Ctrl+V (also in another project or on another body).", "{0} capas copiadas: pégalas con Ctrl+V (también en otro proyecto o en otro cuerpo).", list.Count), false);
    }

    /// <summary>What Ctrl+C copies: the selected group, else the selected layer.</summary>
    private void CopySelection()
    {
        if (SelectedGroupMembers() is { } members)
            CopyLayers(members);
        else if (Ed.Selected is { } l)
            CopyLayers(new[] { l });
    }

    private bool CanPaste => clipboard is { Count: > 0 } && Ws.Scan != null;

    /// <summary>
    /// Pastes the copied layers as new ones. Flat layers go back on the skin they were copied from when this body has
    /// it (the same body mod: the same place); otherwise on the skin in hand, or the first skin that has their kind of
    /// texture. A pasted group is a new group (painted apart from the original).
    /// </summary>
    private void PasteLayers()
    {
        if (clipboard is not { Count: > 0 } || Ws.Scan is not { } scan)
            return;
        var copies = LayerGroups.Copy(clipboard);
        var current = CurrentGroup;
        var moved = 0;
        foreach (var c in copies.Where(c => c.Mode == PlacementMode.Uv && Ws.Group(c.GroupKey) == null))
        {
            var target = current != null && (!c.NeedsPicture || current.TextureFor(c.Kind) != null) ? current
                : scan.Skins.FirstOrDefault(g => !c.NeedsPicture || g.TextureFor(c.Kind) != null);
            if (target == null)
                continue;
            c.GroupKey = target.Key;
            moved++;
        }
        // A group pasted next to one of the same name gets a name of its own.
        foreach (var key in copies.Select(LayerGroups.KeyOf).Where(k => k.Length > 0).Distinct().ToList())
        {
            var group = copies.Where(c => LayerGroups.KeyOf(c) == key).ToList();
            var name = LayerGroups.NameOf(group);
            if (LayerGroups.Rows(Layers).Any(r => r.IsGroup && string.Equals(LayerGroups.NameOf(r.Layers), name, StringComparison.OrdinalIgnoreCase)))
                LayerGroups.Rename(group, name + T(" copy", " copia"));
        }
        Ed.Add(copies);
        var keys = copies.Select(LayerGroups.KeyOf).Distinct().ToList();
        if (keys.Count == 1 && keys[0].Length > 0 && LayerGroups.Rows(copies).Any(r => r.IsGroup))
            SelectGroup(keys[0], copies);
        else
            selectedLink = null;
        if (copies.FirstOrDefault(c => c.Mode == PlacementMode.Uv) is { } flat && Ws.Group(flat.GroupKey) != null)
            selectedGroup = flat.GroupKey;
        if (moved > 0)
            Plugin.Notify(T("This body doesn't have the skin the layers were copied from: they were put on the skin in hand. A body mod with another texture layout puts them in another place.",
                            "Este cuerpo no tiene la piel de la que se copiaron las capas: se pusieron en la piel en uso. Un mod de cuerpo con otra distribución de la textura las deja en otro sitio."), true);
    }

    // ------------------------------------------------------------------ PNG

    /// <summary>
    /// Saves layers as PNG pictures with a transparent background (see <see cref="LayerExport"/>): one layer to the
    /// chosen file, a group as one file per layer beside it ("name - relief.png"…).
    /// </summary>
    private void ExportLayers(IReadOnlyList<Layer> layers, string name)
    {
        var list = layers.Where(l => l.NeedsPicture && l.Image != null).ToList();
        if (list.Count == 0)
        {
            Plugin.Notify(T("Nothing to save: these layers have no picture loaded.", "Nada que guardar: estas capas no tienen imagen cargada."), true);
            return;
        }
        var safe = string.Concat((name.Length > 0 ? name : "layer").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        var snapshot = list.Select(l => l.Snapshot()).ToList();
        fileDialog.SaveFileDialog(T("Save as PNG", "Guardar como PNG"), ".png", safe, ".png", (ok, path) =>
        {
            if (!ok || string.IsNullOrEmpty(path))
                return;
            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(path);
            Task.Run(() =>
            {
                try
                {
                    var written = 0;
                    var kinds = snapshot.GroupBy(l => l.Kind).ToDictionary(g => g.Key, g => g.Count());
                    var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var l in snapshot)
                    {
                        if (LayerExport.Picture(l) is not { } img)
                            continue;
                        var file = snapshot.Count == 1 ? path : Path.Combine(folder, $"{stem} - {KindFileWord(l.Kind)}.png");
                        // Two layers of the same kind in one group: told apart by their own names.
                        if (snapshot.Count > 1 && (kinds[l.Kind] > 1 || !used.Add(file)))
                            file = Path.Combine(folder, $"{stem} - {KindFileWord(l.Kind)} - {string.Concat(l.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch))}.png");
                        PngWriter.Write(file, img);
                        written++;
                    }
                    var done = written == 1
                        ? TF("Saved: {0}", "Guardado: {0}", snapshot.Count == 1 ? path : folder)
                        : TF("{0} pictures saved in {1}", "{0} imágenes guardadas en {1}", written, folder);
                    Plugin.Framework.RunOnFrameworkThread(() => Plugin.Notify(done, false));
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: could not save the PNG");
                    var why = T("Could not save the PNG: ", "No se pudo guardar el PNG: ") + ex.Message;
                    Plugin.Framework.RunOnFrameworkThread(() => Plugin.Notify(why, true));
                }
            });
        }, StartFolder);
    }

    private static string KindFileWord(LayerKind kind) => kind switch
    {
        LayerKind.Normal => T("relief (normal map)", "relieve (normal map)"),
        LayerKind.Mask => T("shine", "brillo"),
        _ => T("colour", "color"),
    };
}
