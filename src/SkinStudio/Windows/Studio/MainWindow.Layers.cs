using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private LayerKind viewKind = LayerKind.Color;
    private const string LayerPayload = "SKINSTUDIO_LAYER";
    private Guid? draggedLayer;

    private static readonly Vector4 GlowColour = new(1f, 0.88f, 0.72f, 0.6f);

    private readonly HashSet<string> collapsedSections = new();

    private const string BodySectionKey = "\u00013d";

    private Action? afterLayerList;

    private DateTime repeatNext;

    private static readonly Vector4 ScarColour = new(0.86f, 0.62f, 0.58f, 0.45f);

    private static FontAwesomeIcon KindIcon(LayerKind kind) => kind switch
    {
        LayerKind.Color => FontAwesomeIcon.Image,
        LayerKind.Normal => FontAwesomeIcon.Mountain,
        LayerKind.Material => FontAwesomeIcon.Tint,
        _ => FontAwesomeIcon.Sun,
    };

    private static Vector4 KindColor(LayerKind kind) => kind switch
    {
        LayerKind.Color => Ui.Ink,
        LayerKind.Normal => Ui.Relief,
        _ => Ui.Shine,
    };

    private static string ChannelName(MaskChannel c) => c switch
    {
        MaskChannel.Red => T("Red", "Rojo"),
        MaskChannel.Green => T("Green", "Verde"),
        MaskChannel.Blue => T("Blue", "Azul"),
        _ => T("Alpha", "Alfa"),
    };

    private static string SlotName(BodySlot slot) => slot switch
    {
        BodySlot.Body => T("Torso", "Torso"),
        BodySlot.Hands => T("Hands", "Manos"),
        BodySlot.Legs => T("Legs", "Piernas"),
        BodySlot.Feet => T("Feet", "Pies"),
        BodySlot.Face => T("Face", "Cara"),
        BodySlot.FacePaint => T("Face paint · one side", "Pintura facial · un lado"),
        _ => T("Other", "Otro"),
    };

    private static Vector4 SlotColor(BodySlot slot)
    {
        var col = SlotColors[slot];
        return PluginTheme.On(new Vector4((col & 0xFF) / 255f, (col >> 8 & 0xFF) / 255f, (col >> 16 & 0xFF) / 255f, 1f));
    }

    private static string GroupLabel(SkinGroup g) =>
        string.Join(" + ", g.Slots.Select(SlotName)) + "  ·  " + (g.Diffuse?.FileName ?? g.Normal?.FileName ?? "?");

    private SkinGroup? CurrentGroup
    {
        get
        {
            var scan = Ws.Scan;
            if (scan == null || scan.Groups.Count == 0)
                return null;
            var g = selectedGroup != null ? scan.Skins.FirstOrDefault(x => x.Key == selectedGroup) : null;
            g ??= scan.Groups[0];
            selectedGroup = g.Key;
            return g;
        }
    }

    /// <summary>The skins, and under them the layers of the project down to the bottom of the panel.</summary>
    private void DrawLeft()
    {
        FitNewLayers();
        var current = CurrentGroup;
        if (Ws.Scan is { } scan)
            DrawSkins(scan, current);
        DrawLayers(current);
    }

    private void DrawSkins(BodyScan scan, SkinGroup? current)
    {
        var start = ImGui.GetCursorScreenPos();
        var problem = scan.FaceSplitProblem != null && Cfg.SplitFaceSides || scan.PlainFaceProblem != null && !Cfg.FaceWithSculpt;
        if (scan.Face == null)
            Ui.Section(T("Skins", "Pieles"), FontAwesomeIcon.User, true);
        else if (Ui.SectionButton(T("Skins", "Pieles"), FontAwesomeIcon.User, problem ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Smile, T("Face…", "Cara…"),
                                  T("How your face is read and shown: with Customize+, with your sculpt mod, and each side on its own.",
                                    "Cómo se lee y se muestra tu cara: con Customize+, con tu mod de sculpt y cada lado por separado."), problem ? Ui.Warning : null))
            Toggle(Panel.Face);
        foreach (var g in scan.Skins)
            DrawSkinRow(g, g == current);
        if (current?.Diffuse is { Overlay: true })
            DrawFacePaintSkinNote(scan);
        var fromGear = scan.Groups.SelectMany(g => g.Parts).Where(p => p.FromGear).Select(p => SlotName(p.Slot)).Distinct().ToList();
        if (fromGear.Count > 0)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Gear in the way", "El equipo estorba"),
                       TF("{0}: only the skin your gear leaves visible (the base body could not be read). Take the gear off and read again.",
                          "{0}: solo la piel que deja ver tu equipo (no se pudo leer el cuerpo base). Quítate el equipo y vuelve a leer.", string.Join(", ", fromGear)));
        var gameBody = scan.Groups.SelectMany(g => g.Parts).Where(p => p.GameBodyUnderGear).Select(p => SlotName(p.Slot)).Distinct().ToList();
        if (gameBody.Count > 0)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Maybe not your body", "Quizá no es tu cuerpo"),
                       TF("{0}: your gear covers it, so it was read as your collection resolves it, and that is the game's own body while the rest uses a body mod. If it looks wrong, take the gear off and read again.",
                          "{0}: tu equipo lo tapa, así que se leyó como lo resuelve tu colección, y ese es el cuerpo del juego mientras el resto usa un mod de cuerpo. Si se ve mal, quítate el equipo y vuelve a leer.", string.Join(", ", gameBody)));
        Spot("left.skins", start);
    }

    private void DrawLayers(SkinGroup? current)
    {
        var start = ImGui.GetCursorScreenPos();
        Ui.Section(T("Layers", "Capas"), FontAwesomeIcon.LayerGroup, Ws.Scan == null, Layers.Count > 0 ? Layers.Count.ToString() : null);
        DrawAddButton(current, ImGui.GetContentRegionAvail().X);
        DrawFromOtherBody();

        var footer = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y;
        var height = Math.Max(ImGui.GetFrameHeightWithSpacing() * 4, ImGui.GetContentRegionAvail().Y - footer);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = 0.55f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(5)))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(6, 6)))
        using (var list = ImRaii.Child("##layers", new Vector2(0, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (list)
            {
                if (Layers.Count == 0 && current != null)
                    Ui.Hint(T("No layers yet. Press “Add” to start with a tattoo, a scar, make-up or a blank layer to paint on.",
                              "Todavía no hay capas. Pulsa “Añadir” para empezar con un tatuaje, una cicatriz, maquillaje o una capa en blanco para pintar."));
                foreach (var section in LayerSections(current))
                {
                    if (DrawSectionHeader(section))
                        DrawSectionRows(section);
                }
            }
        }
        DrawLayerActions();
        RunAfterList();
        Spot("left.layers", start);
    }

    /// <summary>What a click in the list asked for, once the list is drawn: it may change the list.</summary>
    private void RunAfterList()
    {
        if (afterLayerList is not { } act)
            return;
        afterLayerList = null;
        act();
    }

    private const string LayersMenu = "##layersMenu";

    /// <summary>The row under the list: what can be done with the selected layer or group, and with all of them.</summary>
    private void DrawLayerActions()
    {
        var group = SelectedGroupMembers();
        var sel = Ed.Selected;
        var index = sel == null ? -1 : Ed.IndexOf(sel);
        var gap = S(2);
        using (ImRaii.Disabled(sel == null || group != null || index >= Layers.Count - 1))
            if (Ui.GhostButton("up", FontAwesomeIcon.ArrowUp, T("Move up (drawn over the layers below). You can also drag the layer.", "Subir (se pinta encima de las de abajo). También puedes arrastrar la capa.")))
                afterLayerList = () => Ed.Shift(sel!, +1);
        ImGui.SameLine(0, gap);
        using (ImRaii.Disabled(sel == null || group != null || index <= 0))
            if (Ui.GhostButton("down", FontAwesomeIcon.ArrowDown, T("Move down. You can also drag the layer.", "Bajar. También puedes arrastrar la capa.")))
                afterLayerList = () => Ed.Shift(sel!, -1);
        ImGui.SameLine(0, gap);
        using (ImRaii.Disabled(sel == null || !(group?.Any(l => l.NeedsPicture) ?? sel.NeedsPicture)))
            if (Ui.GhostButton("dup", FontAwesomeIcon.Clone, T("Duplicate (Ctrl+D)", "Duplicar (Ctrl+D)")))
                afterLayerList = DuplicateSelection;
        ImGui.SameLine(0, gap);
        if (group != null)
        {
            if (Ui.GhostButton("ungroup", FontAwesomeIcon.Unlink, T("Ungroup: each layer is painted on its own again.", "Desagrupar: cada capa vuelve a pintarse por separado.")))
                afterLayerList = () => Ungroup(group);
        }
        else
            using (ImRaii.Disabled(sel == null || LayerGroups.KeyOf(sel).Length > 0))
                if (Ui.GhostButton("group", FontAwesomeIcon.FolderPlus, T("Put it in a new group. Then drag other layers onto the group.", "Meterla en un grupo nuevo. Después arrastra otras capas al grupo.")))
                    afterLayerList = () => GroupAlone(sel!);
        ImGui.SameLine(0, gap);
        using (ImRaii.Disabled(sel == null))
            if (Ui.GhostButton("del", FontAwesomeIcon.Trash, T("Delete (Del). Ctrl+Z brings it back.", "Borrar (Supr). Ctrl+Z la recupera."), sel == null ? null : Ui.Danger))
                afterLayerList = DeleteSelection;

        Ui.AlignRight(Ui.IconButtonWidth(FontAwesomeIcon.EllipsisH));
        if (Ui.GhostButton("layersMenu", FontAwesomeIcon.EllipsisH, T("More: copy and paste, show or hide every layer.", "Más: copiar y pegar, mostrar u ocultar todas las capas.")))
        {
            Ui.MenuUnderLastItem();
            ImGui.OpenPopup(LayersMenu);
        }
        using var menu = Ui.Menu(LayersMenu);
        if (!menu)
            return;
        var none = Layers.Count == 0 ? T("There are no layers.", "No hay capas.") : null;
        if (Ui.MenuRow(FontAwesomeIcon.Copy, T("Copy", "Copiar"), T("Copies the selected layer or group, to paste it here, in another project or on another body.",
                                                                    "Copia la capa o el grupo seleccionado, para pegarlo aquí, en otro proyecto o en otro cuerpo."),
                       Ui.Accent, "Ctrl+C", sel == null ? T("Select a layer first.", "Primero selecciona una capa.") : null))
            CopySelection();
        if (Ui.MenuRow(FontAwesomeIcon.Paste, T("Paste", "Pegar"), TF("Paste the {0} copied layer(s) (Ctrl+V)", "Pegar las {0} capas copiadas (Ctrl+V)", clipboard?.Count ?? 0),
                       Ui.Accent, "Ctrl+V", CanPaste ? null : T("Paste layers: copy a layer or a group first (Ctrl+C or its right-click menu), here or in another project.",
                                                                 "Pegar capas: primero copia una capa o un grupo (Ctrl+C o su menú del clic derecho), aquí o en otro proyecto.")))
            PasteLayers();
        ImGui.Separator();
        var anyShown = Layers.Any(l => l.Visible);
        if (Ui.MenuRow(anyShown ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye, anyShown ? T("Hide every layer", "Ocultar todas las capas") : T("Show every layer", "Mostrar todas las capas"),
                       T("Nothing is deleted. To compare with your skin as it was, hold “Before” over the view instead.",
                         "No se borra nada. Para comparar con tu piel como estaba, mantén pulsado “Antes” encima de la vista."), Ui.Accent, problem: none))
            Ed.SetAllVisible(!anyShown);
        var hidden = Layers.Count(l => !l.Visible);
        if (Ui.MenuRow(FontAwesomeIcon.Trash, T("Delete the hidden layers", "Borrar las capas ocultas"), DeleteHiddenTip(hidden), Ui.Danger, problem: hidden == 0 ? DeleteHiddenTip(0) : null))
            DeleteHiddenLayers();
    }

    private sealed record LayerSection(string Key, SkinGroup? Group, string Label, List<Layer> Layers);

    private List<LayerSection> LayerSections(SkinGroup? current)
    {
        var top = Layers.Reverse().ToList();
        var result = new List<LayerSection>();
        var groups = Ws.Scan?.Skins ?? new List<SkinGroup>();
        foreach (var g in groups.OrderBy(g => g == current ? 0 : 1))
        {
            var mine = top.Where(l => l.Mode == PlacementMode.Uv && l.GroupKey == g.Key).ToList();
            if (mine.Count > 0)
                result.Add(new LayerSection(g.Key, g, GroupLabel(g), mine));
        }
        var body = top.Where(l => l.Mode != PlacementMode.Uv).ToList();
        if (body.Count > 0)
            result.Add(new LayerSection(BodySectionKey, null, T("On the body (3D stickers)", "Sobre el cuerpo (calcomanías 3D)"), body));
        var unknown = top.Where(l => l.Mode == PlacementMode.Uv && groups.All(g => g.Key != l.GroupKey)).ToList();
        if (unknown.Count > 0)
            result.Add(new LayerSection("\u0001other", null, Ws.Scan == null ? T("Skins (read your body to name them)", "Pieles (lee tu cuerpo para nombrarlas)")
                                                                          : T("Skins not read now (other gear or body)", "Pieles no leídas ahora (otro equipo u otro cuerpo)"), unknown));
        return result;
    }

    private bool DrawSectionHeader(LayerSection section)
    {
        using var id = ImRaii.PushId("sec" + section.Key);
        var open = !collapsedSections.Contains(section.Key);
        var start = ImGui.GetCursorPos();
        var isCurrent = section.Group != null && section.Group.Key == selectedGroup;
        using (ImRaii.PushColor(ImGuiCol.Header, Ui.Accent with { W = 0.10f }))
            if (ImGui.Selectable("##head", true, ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight())))
            {
                if (!open)
                    collapsedSections.Remove(section.Key);
                else
                    collapsedSections.Add(section.Key);
                open = !open;
            }
        Tooltip(section.Group != null
            ? T("Layers painted on this skin. Click to fold or unfold; double-click to work on this skin.",
                "Capas pintadas en esta piel. Clic para plegar o desplegar; doble clic para trabajar en esta piel.")
            : T("Click to fold or unfold.", "Clic para plegar o desplegar."));
        if (section.Group != null && ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            selectedGroup = section.Group.Key;
            collapsedSections.Remove(section.Key);
            open = true;
        }
        var end = ImGui.GetCursorPos();
        ImGui.SetCursorPos(start + new Vector2(S(2), (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2 - S(1)));
        Ui.Icon(open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight, Muted);
        ImGui.SameLine(0, S(5));
        if (section.Group is { } g)
        {
            SlotChips(g);
        }
        else
        {
            Ui.Icon(section.Key == BodySectionKey ? FontAwesomeIcon.Cube : FontAwesomeIcon.QuestionCircle, Muted);
            ImGui.SameLine(0, S(5));
            ImGui.TextColored(Muted, section.Label);
            ImGui.SameLine();
        }
        ImGui.TextColored(isCurrent ? Ui.Accent : Muted, section.Layers.Count.ToString());
        ImGui.SetCursorPos(end);
        return open;
    }

    private void SlotChips(SkinGroup g)
    {
        foreach (var slot in g.Slots)
        {
            Ui.Chip(SlotName(slot), SlotColor(slot));
            ImGui.SameLine(0, S(3));
        }
        if (Ws.Scan is not { } scan || scan.Groups.Count(x => x.Slots.SequenceEqual(g.Slots)) <= 1)
            return;
        ImGui.TextColored(Muted, Path.GetFileNameWithoutExtension(g.Diffuse?.FileName ?? g.Normal?.FileName ?? "?"));
        ImGui.SameLine();
    }

    private void DrawSkinRow(SkinGroup g, bool selected)
    {
        using var id = ImRaii.PushId(g.Key);
        var start = ImGui.GetCursorPos();
        if (ImGui.Selectable("##skin", selected, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight())))
            selectedGroup = g.Key;
        Tooltip((g.Diffuse is { Overlay: true }
                    ? T("Your face paint, where each side of the face has its own place: what you paint here shows on one side only (colour only). ",
                        "Tu pintura facial, donde cada lado de la cara tiene su sitio: lo que pintes aquí sale solo en un lado (solo color). ")
                    : string.Empty) +
                (g.Diffuse != null ? T("Colour: ", "Color: ") + g.Diffuse.GamePath + "\n" : string.Empty) +
                (g.Normal != null ? T("Normal map: ", "Normal map: ") + g.Normal.GamePath + "\n" : string.Empty) +
                string.Join("\n", g.Parts.Select(p => SlotName(p.Slot) + ": " + p.ModelSource)));
        var end = ImGui.GetCursorPos();
        ImGui.SetCursorPos(start + new Vector2(S(4), (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2 - S(1)));
        SlotChips(g);
        var count = Layers.Count(l => l.Mode == PlacementMode.Uv && l.GroupKey == g.Key);
        if (count > 0)
        {
            Ui.Icon(FontAwesomeIcon.LayerGroup, Muted);
            ImGui.SameLine(0, S(3));
            ImGui.TextColored(Muted, count.ToString());
        }
        ImGui.SetCursorPos(end);
    }

    private void DrawLayerRow(Layer l)
    {
        using var id = ImRaii.PushId(l.Id.ToString());
        var selected = Ed.SelectedId == l.Id;
        if (Ui.GhostButton("vis", l.Visible ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                           T("Show or hide this layer. A hidden layer is kept, but is neither painted nor saved in the mod.",
                             "Muestra u oculta esta capa. Una capa oculta se conserva, pero no se pinta ni se guarda en el mod."),
                           l.Visible ? null : Muted))
            Edit(() => l.Visible = !l.Visible);
        ImGui.SameLine();
        var onOther = l.Mode == PlacementMode.Uv && l.GroupKey != selectedGroup;
        var kindColor = KindColor(l.Kind);
        var rowStart = ImGui.GetCursorScreenPos();
        var name = NameOf(l);
        var status = LayerStatus(l, onOther);
        var statusW = status is { } st ? Ui.IconWidth(st.Icon) + S(6) : 0;
        var placementIcon = l.Mode == PlacementMode.Projected ? FontAwesomeIcon.Cube : FontAwesomeIcon.BorderAll;
        var trashW = Ui.IconButtonWidth(FontAwesomeIcon.Trash);
        var iconsW = Ui.IconWidth(FontAwesomeIcon.Image) + Ui.IconWidth(placementIcon) + S(14) + statusW + trashW;
        using (ImRaii.PushColor(ImGuiCol.Text, Muted, onOther || !l.Visible))
        {
            if (ImGui.Selectable("##row", selected && (selectedLink == null || LayerGroups.KeyOf(l) != selectedLink), ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight())))
            {
                Ed.SelectedId = l.Id;
                selectedLink = null;
                if (onOther && Ws.Group(l.GroupKey) != null)
                    selectedGroup = l.GroupKey;
            }
        }
        var rowMin = ImGui.GetItemRectMin();
        var rowMax = ImGui.GetItemRectMax();
        if (status is { } s1)
            Tooltip(s1.Tip);
        LayerDragAndDrop(l);
        LayerRowMenu(l);

        var dl = ImGui.GetWindowDrawList();
        var y = rowStart.Y + (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2;
        var x = rowStart.X + S(4);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(l.Visible ? kindColor : kindColor with { W = 0.45f }), IconOf(l).ToIconString());
        x += Ui.IconWidth(FontAwesomeIcon.Image) + S(6);
        var nameWidth = rowMax.X - x - iconsW;
        var text = Fit(name + (l.NeedsPicture && l.Image == null && l.ImageError == null ? "  " + T("(loading…)", "(cargando…)") : string.Empty), nameWidth);
        dl.AddText(new Vector2(x, y), ImGui.GetColorU32(onOther || !l.Visible ? Muted : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), text);
        var rowHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && ImGui.IsMouseHoveringRect(rowMin, rowMax);
        if (rowHovered && !ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            ImGui.SameLine();
            ImGui.SetCursorScreenPos(new Vector2(rowMax.X - trashW, rowMin.Y));
            if (Ui.GhostButton("delRow", FontAwesomeIcon.Trash, T("Delete this layer (Del). Ctrl+Z brings it back.", "Borrar esta capa (Supr). Ctrl+Z la recupera."), Ui.Danger))
                afterLayerList = () => DeleteLayer(l);
        }
        var right = rowMax.X - S(4) - trashW;
        if (status is { } s2)
        {
            right -= Ui.IconWidth(s2.Icon);
            using (ImRaii.PushFont(UiBuilder.IconFont))
                dl.AddText(new Vector2(right, y), ImGui.GetColorU32(s2.Color), s2.Icon.ToIconString());
            right -= S(6);
        }
        right -= Ui.IconWidth(placementIcon);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(right, y), ImGui.GetColorU32(Muted), placementIcon.ToIconString());
    }

    private (FontAwesomeIcon Icon, Vector4 Color, string Tip)? LayerStatus(Layer l, bool onOther)
    {
        if (l.ImageError != null)
            return (FontAwesomeIcon.TimesCircle, Ui.Danger, T("The picture can't be opened: ", "La imagen no se puede abrir: ") + l.ImageError + "\n" + l.ImagePath);
        if (HasNoSkin(l))
            return (FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Your body doesn't have the skin this layer was made for: it is not painted. Select it and choose its skin.",
                                                                       "Tu cuerpo no tiene la piel para la que se hizo esta capa: no se pinta. Selecciónala y elige su piel."));
        if (Ws.Painter.OffSkin.Contains(l.Id))
            return (FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Not on the body: nothing is painted.", "No está sobre el cuerpo: no se pinta nada."));
        if (l.CheckPlace)
            return (FontAwesomeIcon.MapMarkerAlt, Ui.Warning, T("This layer was placed on another body: check where it is on this one.",
                                                                "Esta capa se colocó en otro cuerpo: comprueba dónde queda en este."));
        if (l.Kind == LayerKind.Mask && Ws.Scan is { } scan &&
            (l.Mode == PlacementMode.Uv ? Ws.Group(l.GroupKey)?.Mask == null : scan.Groups.All(x => x.Mask == null)))
            return (FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("This skin has no mask texture: a shine layer paints nothing here.",
                                                                       "Esta piel no tiene textura de máscara: una capa de brillo no pinta nada aquí."));
        if (l.Kind == LayerKind.Material && Ws.Group(l.GroupKey) is { Materials.Count: 0 })
            return (FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("No material of this skin could be read: this layer changes nothing.",
                                                                       "No se pudo leer ningún material de esta piel: esta capa no cambia nada."));
        if (l.Kind == LayerKind.Color && l.Glow > 0 && !l.IsGuide && NoGlow(l) is { } dark)
            return (FontAwesomeIcon.ExclamationTriangle, Ui.Warning, dark);
        if (l.IsGuide)
            return (FontAwesomeIcon.PencilRuler, Ui.Ink, T("Guide: shown over the texture in this window to trace over, never painted on your skin.",
                                                          "Guía: se ve sobre la textura en esta ventana para calcar encima, nunca se pinta en tu piel."));
        if (onOther && Ws.Group(l.GroupKey) is { } g)
            return (FontAwesomeIcon.InfoCircle, Muted, TF("On another skin: {0}", "En otra piel: {0}", GroupLabel(g)));
        return null;
    }

    private bool HasNoSkin(Layer l) => Ws.Scan is { Skins.Count: > 0 } scan && !Ws.Scanning && SkinRemap.NoSkin(l, scan.Skins);

    private static string DeleteHiddenTip(int count) => count == 0
        ? T("Delete the hidden layers (none is hidden now).", "Borrar las capas ocultas (ahora no hay ninguna).")
        : TF("Delete the {0} hidden layer(s) at once. Ctrl+Z brings them back.", "Borrar las {0} capas ocultas de una vez. Ctrl+Z las recupera.", count);

    private void DeleteHiddenLayers() => Ed.DeleteAll(Layers.Where(l => !l.Visible).ToList());

    private void LayerRowMenu(Layer l)
    {
        using var look = Ui.MenuLook();
        if (!ImGui.BeginPopupContextItem("##rowMenu"))
            return;
        Ui.CloseOnEscape();
        Ed.SelectedId = l.Id;
        selectedLink = null;
        LayerMenuItems(l);
        ImGui.EndPopup();
    }

    /// <summary>All that can be done with a layer, for its right click in the list and for the menu over its settings.</summary>
    private void LayerMenuItems(Layer l)
    {
        if (Ui.MenuRow(l.Visible ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye, l.Visible ? T("Hide", "Ocultar") : T("Show", "Mostrar"),
                       T("Show or hide this layer. A hidden layer is kept, but is neither painted nor saved in the mod.",
                         "Muestra u oculta esta capa. Una capa oculta se conserva, pero no se pinta ni se guarda en el mod."), Ui.Accent))
            afterLayerList = () => Edit(() => l.Visible = !l.Visible);
        ImGui.Separator();
        if (Ui.MenuRow(FontAwesomeIcon.Copy, T("Copy", "Copiar"), T("Copies the selected layer or group, to paste it here, in another project or on another body.",
                                                                    "Copia la capa o el grupo seleccionado, para pegarlo aquí, en otro proyecto o en otro cuerpo."), Ui.Accent, "Ctrl+C"))
            CopyLayers(new[] { l });
        if (CanPaste && Ui.MenuRow(FontAwesomeIcon.Paste, T("Paste", "Pegar"), TF("Paste the {0} copied layer(s) (Ctrl+V)", "Pegar las {0} capas copiadas (Ctrl+V)", clipboard?.Count ?? 0), Ui.Accent, "Ctrl+V"))
            afterLayerList = PasteLayers;
        if (l.Kind != LayerKind.Material && Ui.MenuRow(FontAwesomeIcon.Clone, T("Duplicate", "Duplicar"), T("A second layer just like it.", "Una segunda capa igual."), Ui.Accent, "Ctrl+D"))
            afterLayerList = () => DuplicateLayer(l);
        LayerGroupMenuItems(l);
        if (!l.Fixed)
        {
            ImGui.Separator();
            if (Ui.MenuRow(FontAwesomeIcon.ExchangeAlt, T("Move to the other side", "Mover al otro lado"), T("Moves it to the same spot on the other side of the body (left ↔ right), mirrored.",
                                                                                                             "La lleva al mismo sitio en el otro lado del cuerpo (izquierda ↔ derecha), en espejo."), Ui.Accent))
                afterLayerList = () => MirrorToOtherSide(l, copy: false);
            if (Ui.MenuRow(FontAwesomeIcon.Clone, T("Copy to the other side", "Copiar al otro lado"), T("Adds a mirrored copy at the same spot on the other side of the body, as a layer of its own.",
                                                                                                        "Añade una copia en espejo en el mismo sitio del otro lado del cuerpo, como capa aparte."), Ui.Accent))
                afterLayerList = () => MirrorToOtherSide(l, copy: true);
        }
        if (l.NeedsPicture)
        {
            ImGui.Separator();
            if (l.Text != null)
                TextMenuItems(l);
            else if (!l.Painted && l.PatternId.Length == 0 && Ui.MenuRow(FontAwesomeIcon.FolderOpen, T("Change the picture…", "Cambiar la imagen…"), l.ImagePath, Ui.Accent))
                ChangePicture(l);
            if (l.Image != null && !l.Restores && Ui.MenuRow(FontAwesomeIcon.FileExport, T("Save as PNG…", "Guardar como PNG…"), T("What this layer paints, as a picture with a transparent background.",
                                                                                                                    "Lo que pinta esta capa, como imagen con el fondo transparente."), Ui.Accent))
                ExportLayers(new[] { l }, l.Name.Length > 0 || l.Text != null ? NameOf(l) : Path.GetFileNameWithoutExtension(l.ImagePath));
        }
        ImGui.Separator();
        if (Ui.MenuRow(FontAwesomeIcon.Trash, T("Delete", "Borrar"), T("Delete (Del). Ctrl+Z brings it back.", "Borrar (Supr). Ctrl+Z la recupera."), Ui.Danger, T("Del", "Supr")))
            afterLayerList = () => DeleteLayer(l);
    }

    private void LayerDragAndDrop(Layer l)
    {
        if (ImGui.BeginDragDropSource())
        {
            draggedLayer = l.Id;
            ImGui.SetDragDropPayload(LayerPayload, ReadOnlySpan<byte>.Empty, ImGuiCond.None);
            Ui.Icon(IconOf(l), KindColor(l.Kind));
            ImGui.SameLine();
            ImGui.TextUnformatted(NameOf(l));
            ImGui.TextColored(Muted, T("Drop on another layer to put it there.", "Suéltala sobre otra capa para ponerla ahí."));
            ImGui.EndDragDropSource();
        }
        if (ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload(LayerPayload, ImGuiDragDropFlags.None);
            if (!payload.IsNull && payload.IsDelivery() && draggedLayer is { } from && from != l.Id)
            {
                var moving = Layers.FirstOrDefault(x => x.Id == from);
                if (moving != null)
                    Ed.MoveOnto(moving, l);
                draggedLayer = null;
            }
            ImGui.EndDragDropTarget();
        }
    }

    private static string Fit(string text, float width)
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

    private void SwitchPlacement(Layer l, PlacementMode mode)
    {
        if (Ws.Scan is not { } scan)
            return;
        var copy = l.Snapshot();
        bool ok;
        string? group = null;
        if (mode == PlacementMode.Projected)
            ok = Ws.Group(l.GroupKey) is { } g && Placement.ToProjected(copy, g.Surfaces, Vector3.UnitY);
        else
        {
            var best = scan.Groups.OrderBy(g => g.Surfaces.SelectMany(s => s.Positions).Select(p => Vector3.DistanceSquared(p, l.Origin)).DefaultIfEmpty(float.MaxValue).Min()).FirstOrDefault();
            ok = best != null && Placement.ToUv(copy, best.Surfaces, best.Key);
            group = best?.Key;
        }
        if (!ok)
        {
            Plugin.Notify(T("Move the layer over the body first.", "Mueve antes la capa encima del cuerpo."), true);
            return;
        }
        Ed.Replace(l, copy);
        if (group != null)
            selectedGroup = group;
        view = mode == PlacementMode.Projected ? View.Body : View.Texture;
    }

    private void TrackEdit()
    {
        if (ImGui.IsItemActivated())
            Ed.Begin();
        if (ImGui.IsItemEdited())
            Ed.Live();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ed.End();
    }

    private void Edit(Action change) => Ed.Edit(change);

    private void DeleteLayer(Layer l) => Ed.Delete(l);

    private void DuplicateLayer(Layer l) => Ed.Duplicate(l, T(" copy", " copia"));

    private string PictureFilter(LayerKind kind) =>
        (kind == LayerKind.Normal ? T("Normal maps", "Normal maps") : T("Pictures", "Imágenes")) + "{" + string.Join(',', ImageLoader.Extensions) + "}";

    private string StartFolder =>
        Directory.Exists(Cfg.LastImageFolder) ? Cfg.LastImageFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    private void AddLayer(LayerKind kind)
    {
        var group = CurrentGroup;
        if (group == null)
            return;
        fileDialog.OpenFileDialog(kind switch
        {
            LayerKind.Color => T("Add a picture", "Añadir una imagen"),
            LayerKind.Normal => T("Add a normal map", "Añadir un normal map"),
            _ => T("Add a shine picture", "Añadir una imagen de brillo"),
        },
                                  PictureFilter(kind), (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            var added = new List<Layer>();
            var offset = 0;
            foreach (var file in files)
            {
                var layer = new Layer
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    ImagePath = file,
                    Kind = kind,
                    Blend = BlendMode.Normal,
                    GroupKey = group.Key,
                    Center = ViewCenter() + new Vector2(0.04f * offset, 0.04f * offset),
                    Size = Vector2.Zero,
                };
                if (view == View.Body)
                    PlaceOnBody(layer);
                added.Add(layer);
                offset++;
            }
            foreach (var layer in added)
                StartWithSaved(kind switch { LayerKind.Normal => LookUse.PictureRelief, LayerKind.Mask => LookUse.PictureShine, _ => LookUse.Picture }, new[] { layer });
            Ed.Add(added);
            foreach (var layer in added)
                _ = Ws.Pictures.Load(layer);
            SetTool(Tool.Move);
        }, 8, StartFolder, true);
    }

    private void ChangePicture(Layer l)
    {
        var id = l.Id;
        fileDialog.OpenFileDialog(T("Change the picture", "Cambiar la imagen"), PictureFilter(l.Kind), (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            if (Ed.Find(id) is not { } layer)
                return;
            Edit(() =>
            {
                layer.ImagePath = files[0];
                layer.Image = null;
                layer.ImageError = null;
                if (!layer.Restores)
                    layer.Mask = null;
            });
            _ = Ws.Pictures.Load(layer);
        }, 1, StartFolder, true);
    }

    private void FitNewLayers()
    {
        var changed = false;
        foreach (var l in Layers.Where(l => l.Image != null))
        {
            if (l.Text != null)
            {
                changed |= FitNewText(l);
                continue;
            }
            if (l.Mode == PlacementMode.Uv && l.Size == Vector2.Zero)
            {
                FitAspect(l, 0.25f);
                changed = true;
            }
            else if (l.Mode == PlacementMode.Projected && l.WorldSize == Vector2.Zero)
            {
                l.WorldSize = new Vector2(0.12f, 0.12f * l.Image!.Height / l.Image.Width);
                l.Depth = Placement.DefaultDepth(l.WorldSize);
                changed = true;
            }
        }
        if (changed)
            Ed.End();
    }

    private void FitAspect(Layer l, float width)
    {
        if (l.Image == null)
            return;
        l.Size = new Vector2(width, width * l.Image.Height / l.Image.Width * TextureAspect(l));
    }

    private float TextureAspect(Layer l) =>
        (Ws.Group(l.GroupKey)?.Diffuse?.Image ?? Ws.Group(l.GroupKey)?.Normal?.Image) is { } tex ? tex.Width / (float)tex.Height : 1f;

    private void AddPaintLayer(SkinGroup group, LayerKind kind)
    {
        if (PaintLayer(group, kind) is not { } layer)
            return;
        StartWithSaved(kind switch { LayerKind.Normal => LookUse.PaintedRelief, LayerKind.Mask => LookUse.PaintedShine, _ => LookUse.PaintedColour }, new[] { layer });
        Ed.Add(layer);
        SetTool(Tool.Brush);
        viewKind = kind;
    }

    private void AddEffect(SkinGroup group, LayerKind kind, LookUse made, string name, Action<Layer> setUp)
    {
        if (PaintLayer(group, kind) is not { } l)
            return;
        l.Name = name;
        l.Made = made;
        setUp(l);
        StartWithSaved(made, new[] { l });
        openGroups.Add(LayerGroups.NewGroup(Layers, new[] { l }, name));
        selectedLink = null;
        Ed.Add(l);
        SetTool(Tool.Brush);
        viewKind = kind;
    }

    private void AddShine(SkinGroup group, LookUse made, string name, float gloss, float darken) => AddEffect(group, LayerKind.Mask, made, name, l =>
    {
        l.WetGloss = gloss;
        l.WetDarken = darken;
        l.PaintValue = Vector4.One;
    });

    private void AddMatte(SkinGroup group) => AddEffect(group, LayerKind.Mask, LookUse.Matte, T("Matte", "Mate"), l =>
    {
        l.Paint = MaskPaint.Channel;
        l.Channel = MaskChannel.Green;
        l.PaintValue = Vector4.One;
    });

    private void AddScar(SkinGroup group)
    {
        var link = Guid.NewGuid().ToString("N");
        var added = new List<Layer>();
        if (PaintLayer(group, LayerKind.Mask) is { } shine)
        {
            shine.Name = T("Scar · shine", "Cicatriz · brillo");
            shine.Paint = MaskPaint.Wet;
            shine.WetGloss = 0.4f;
            shine.WetDarken = 0f;
            shine.Opacity = 0.5f;
            shine.PaintValue = Vector4.One;
            added.Add(shine);
        }
        if (PaintLayer(group, LayerKind.Color) is { } colour)
        {
            colour.Name = T("Scar · colour", "Cicatriz · color");
            colour.PaintValue = ScarBrushes[0].Colour;
            added.Add(colour);
        }
        if (PaintLayer(group, LayerKind.Normal) is { } relief)
        {
            relief.Name = T("Scar · relief", "Cicatriz · relieve");
            added.Add(relief);
        }
        if (added.Count == 0)
            return;
        var groupName = LayerGroups.NextName(Layers, T("Scar", "Cicatriz"));
        foreach (var l in added)
        {
            l.LinkId = link;
            l.LinkName = groupName;
        }
        var saved = StartWithSaved(LookUse.Scar, added);
        Ed.Add(added);
        if (added.Count >= 2)
            SelectGroup(link, added);
        if (!saved)
            ApplyScarBrush(ScarBrushes[0], added.FirstOrDefault(a => a.Kind == LayerKind.Color));
        SetTool(Tool.Brush);
        viewKind = added.Any(a => a.Kind == LayerKind.Normal) ? LayerKind.Normal : LayerKind.Color;
    }

    private Layer? PaintLayer(SkinGroup group, LayerKind kind)
    {
        if (group.TextureFor(kind)?.Image is not { } tex)
            return null;
        var (width, height) = WorkSize.For(tex.Width, tex.Height, Cfg.TextureSize);
        var id = Guid.NewGuid();
        var layer = new Layer
        {
            Id = id,
            Name = kind switch
            {
                LayerKind.Color => T("Painted colour", "Color pintado"),
                LayerKind.Normal => T("Painted relief", "Relieve pintado"),
                _ => T("Painted shine", "Brillo pintado"),
            },
            Kind = kind,
            Painted = true,
            FromHeight = kind == LayerKind.Normal,
            Blend = BlendMode.Normal,
            GroupKey = group.Key,
            Mode = PlacementMode.Uv,
            Center = new Vector2(0.5f, 0.5f),
            Size = Vector2.One,
            Image = PaintCanvas.Blank(kind, width, height),
            ImagePath = Ws.Paintings.FileOf(id),
        };
        if (kind == LayerKind.Mask)
        {
            layer.Paint = MaskPaint.Wet;
            layer.WetGloss = WetSkin.DrenchedGloss;
            layer.WetDarken = 1f;
        }
        return layer;
    }

    private void DrawFacePaintSkinNote(BodyScan scan)
    {
        Ui.Hint(T("Face paint: paint or place pictures on one side of the face only. It goes into your face paint's texture (what it had stays under it) and every character wearing this face paint in this collection shows it too. Flipping the face paint in game swaps the sides.",
                  "Pintura facial: pinta o pon imágenes en un solo lado de la cara. Va a la textura de tu pintura facial (lo que tenía se queda debajo), y cualquier personaje con esta pintura facial en esta colección también lo verá. Invertir la pintura facial en el juego cambia los lados."));
        DrawFacePaintColourNote(scan);
    }
}
