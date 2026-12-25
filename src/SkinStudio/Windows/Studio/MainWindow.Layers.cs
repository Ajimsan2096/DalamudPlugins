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

    private (Guid, Vector3, bool, object)? reachKey;
    private bool reachOnFace;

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

    private void DrawLeft()
    {
        FitNewLayers();

        var current = CurrentGroup;
        if (Ws.Scan is { } scan)
        {
            var skinsStart = ImGui.GetCursorScreenPos();
            Ui.Section(T("Skin", "Piel"), FontAwesomeIcon.User, true);
            foreach (var g in scan.Skins)
                DrawSkinRow(g, g == current);
            if (current?.Diffuse is { Overlay: true })
                DrawFacePaintSkinNote(scan);
            DrawFaceShape(scan);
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
            Spot("left.skins", skinsStart);
        }

        var layersStart = ImGui.GetCursorScreenPos();
        Ui.Section(T("Layers", "Capas"), FontAwesomeIcon.LayerGroup, Ws.Scan == null, Layers.Count > 0 ? Layers.Count.ToString() : null);
        DrawAddButtons(current);
        var w3 = Ui.IconButtonWidth(FontAwesomeIcon.Undo) * 5 + ImGui.GetStyle().ItemSpacing.X * 4;
        Ui.AlignRight(w3);
        using (ImRaii.Disabled(!CanPaste))
            if (Ui.GhostButton("paste", FontAwesomeIcon.Paste, clipboard is { Count: > 0 }
                                   ? TF("Paste the {0} copied layer(s) (Ctrl+V)", "Pegar las {0} capas copiadas (Ctrl+V)", clipboard.Count)
                                   : T("Paste layers: copy a layer or a group first (Ctrl+C or its right-click menu), here or in another project.",
                                       "Pegar capas: primero copia una capa o un grupo (Ctrl+C o su menú del clic derecho), aquí o en otro proyecto.")))
                PasteLayers();
        ImGui.SameLine();
        using (ImRaii.Disabled(!Ed.CanUndo))
            if (Ui.GhostButton("undo", FontAwesomeIcon.Undo, T("Undo (Ctrl+Z)", "Deshacer (Ctrl+Z)")))
                Ed.Undo();
        ImGui.SameLine();
        using (ImRaii.Disabled(!Ed.CanRedo))
            if (Ui.GhostButton("redo", FontAwesomeIcon.Redo, T("Redo (Ctrl+Y)", "Rehacer (Ctrl+Y)")))
                Ed.Redo();
        ImGui.SameLine();
        var anyShown = Layers.Any(l => l.Visible);
        using (ImRaii.Disabled(Layers.Count == 0))
            if (Ui.GhostButton("allVisible", anyShown ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye,
                               anyShown ? T("Hide every layer for now, to compare with your skin as it was. Nothing is deleted.",
                                            "Oculta todas las capas por ahora, para comparar con tu piel como estaba. No se borra nada.")
                                        : T("Show every layer again.", "Vuelve a mostrar todas las capas.")))
                Ed.SetAllVisible(!anyShown);
        ImGui.SameLine();
        var hiddenCount = Layers.Count(l => !l.Visible);
        using (ImRaii.Disabled(hiddenCount == 0))
            if (Ui.GhostButton("deleteHidden", FontAwesomeIcon.Trash, DeleteHiddenTip(hiddenCount), hiddenCount > 0 ? Ui.Danger : null))
                DeleteHiddenLayers();

        var sections = LayerSections(current);
        var rowH = ImGui.GetFrameHeightWithSpacing();
        var rows = sections.Sum(x => 1 + (collapsedSections.Contains(x.Key) ? 0 : RowCount(x)));
        var listHeight = Math.Clamp(rows, 2, 11) * rowH + ImGui.GetStyle().WindowPadding.Y * 2;
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = 0.55f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(5)))
        using (var list = ImRaii.Child("##layers", new Vector2(0, listHeight), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (list)
            {
                if (Layers.Count == 0 && current != null)
                    Ui.Hint(T("No layers yet: add a picture or a normal map above.", "Todavía no hay capas: añade una imagen o un normal map arriba."));
                foreach (var section in sections)
                {
                    if (DrawSectionHeader(section))
                        DrawSectionRows(section);
                }
                if (afterLayerList is { } act)
                {
                    afterLayerList = null;
                    act();
                }
            }
        }
        Spot("left.layers", layersStart);
        if (Layers.Count > 1)
            Ui.Hint(T("Drag a layer to change its order: the top one is painted over the others. Right-click a layer for more (delete, duplicate, other side).",
                      "Arrastra una capa para cambiar su orden: la de arriba se pinta encima de las demás. Clic derecho en una capa para más (borrar, duplicar, otro lado)."));

        if (SelectedGroupMembers() is { } group)
            DrawGroupProperties(group);
        else if (Ed.Selected is { } sel)
            DrawProperties(sel);
    }

    private void DrawAddButtons(SkinGroup? group)
    {
        var noBody = group == null ? T("Read your body first.", "Primero lee tu cuerpo.") : null;
        var noMask = T("This skin's material has no mask texture to paint on.", "El material de esta piel no tiene textura de máscara donde pintar.");
        if (AddButton(FontAwesomeIcon.Image, T("Picture", "Imagen"), Ui.Ink, noBody,
                      T("Add a picture (tattoo, freckles, make-up…). PNG with transparency works best. Several files at once make several layers.",
                        "Añade una imagen (tatuaje, pecas, maquillaje…). Mejor un PNG con transparencia. Varios archivos a la vez crean varias capas."),
                      "left.addPicture", group != null && Layers.Count == 0))
            AddLayer(LayerKind.Color);
        SameLineIfFits(FontAwesomeIcon.Mountain, T("Normal map", "Normal map"));
        if (AddButton(FontAwesomeIcon.Mountain, T("Normal map", "Normal map"), Ui.Relief, noBody,
                      T("Add a normal map (scars, muscles, stitches…): it is blended with the skin's own relief. A black-and-white height map works too.",
                        "Añade un normal map (cicatrices, músculos, costuras…): se mezcla con el relieve propio de la piel. También sirve un mapa de alturas en blanco y negro."),
                      "left.addNormal"))
            AddLayer(LayerKind.Normal);
        SameLineIfFits(FontAwesomeIcon.Sun, T("Shine", "Brillo"));
        if (AddButton(FontAwesomeIcon.Sun, T("Shine", "Brillo"), Ui.Shine, noBody ?? (group!.Mask == null ? noMask : null),
                      T("Paint the skin's mask texture with a black-and-white picture: usually how shiny or wet the skin looks there (oil, sweat, scars, lips).",
                        "Pinta la textura de máscara de la piel con una imagen en blanco y negro: normalmente cuánto brilla o qué mojada se ve la piel ahí (aceite, sudor, cicatrices, labios).")))
            AddLayer(LayerKind.Mask);
        SameLineIfFits(FontAwesomeIcon.Tint, T("Wet skin", "Piel mojada"));
        if (AddButton(FontAwesomeIcon.Tint, T("Wet skin", "Piel mojada"), Ui.Shine, noBody ?? (group!.Mask == null && group.Materials.Count == 0 ? noMask : null),
                      T("Ready-made wet or oily skin: tiny drops all over from the skin's material, and shine and drips of water, on any body (female bodies too).",
                        "Piel mojada o aceitosa ya hecha: gotitas por todo el cuerpo desde el material de la piel, y brillo y regueros de agua, en cualquier cuerpo (también femeninos).")))
            OpenWetSkin(group!);
        DrawWetSkinPopup(group);
        SameLineIfFits(FontAwesomeIcon.PaintBrush, T("Paint", "Pintar"));
        if (AddButton(FontAwesomeIcon.PaintBrush, T("Paint", "Pintar"), Ui.Ink, noBody,
                      T("A blank layer over this whole skin to paint on with the brush, on the texture or on the body in 3D: colour, relief or shine.",
                        "Una capa en blanco sobre toda esta piel para pintar con el pincel, en la textura o en el cuerpo en 3D: color, relieve o brillo.")))
            ImGui.OpenPopup("##newPaint");
        DrawNewPaintPopup(group);
        SameLineIfFits(FontAwesomeIcon.Cross, T("Sigils", "Sigilos"));
        if (AddButton(FontAwesomeIcon.Cross, T("Sigils", "Sigilos"), Ui.Ink, noBody,
                      TF("{0} ready-made cybersigilism designs (sharp, thorny linework), as a tattoo or as a raised scar.",
                         "{0} diseños de cybersigilism ya hechos (líneas afiladas y espinosas), como tatuaje o como cicatriz levantada.", Sigils.Count)))
            ImGui.OpenPopup(SigilPopup);
        DrawSigilPopup(group);
        SameLineIfFits(FontAwesomeIcon.Magic, T("Make-up", "Maquillaje"));
        if (AddButton(FontAwesomeIcon.Magic, T("Make-up", "Maquillaje"), Ui.Ink, noBody ?? (MakeupImport.FaceOf(Ws.Scan) == null ? T("Your face was not read.", "No se ha leído tu cara.") : null),
                      T("Takes the make-up out of a mod (.pmp, .ttmp2, zip, RAR, 7z), of loose face textures or of the face you are wearing, and adds it as layers: soften it, recolour it, erase parts…",
                        "Saca el maquillaje de un mod (.pmp, .ttmp2, zip, RAR, 7z), de texturas de cara sueltas o de la cara que llevas, y lo añade como capas: suavízalo, cambia su color, borra partes…"),
                      "left.addMakeup"))
            OpenMakeup();
    }

    private bool AddButton(FontAwesomeIcon icon, string label, Vector4 tint, string? problem, string tip, string? anchor = null, bool primary = false)
    {
        bool clicked;
        using (ImRaii.Disabled(problem != null))
            clicked = Ui.Button(icon, label, primary, tint: tint);
        if (anchor != null && problem == null)
            Tut.Anchor(anchor);
        Tooltip(problem ?? tip);
        return clicked;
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
        ImGui.TextColored(isCurrent ? Ui.Accent : Muted, section.Layers.Count.ToString() + (isCurrent ? "  · " + T("in hand", "en uso") : string.Empty));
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
        var name = l.Name.Length > 0 ? l.Name : Path.GetFileName(l.ImagePath);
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
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(l.Visible ? kindColor : kindColor with { W = 0.45f }), KindIcon(l.Kind).ToIconString());
        x += Ui.IconWidth(FontAwesomeIcon.Image) + S(6);
        var nameWidth = rowMax.X - x - iconsW;
        var text = Fit(name + (l.NeedsPicture && l.Image == null && l.ImageError == null ? "  " + T("(loading…)", "(cargando…)") : string.Empty), nameWidth);
        dl.AddText(new Vector2(x, y), ImGui.GetColorU32(onOther || !l.Visible ? Muted : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), text);
        var rowHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && ImGui.IsMouseHoveringRect(rowMin, rowMax);
        if ((rowHovered || selected) && !ImGui.IsMouseDragging(ImGuiMouseButton.Left))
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

    /// <summary>For a layer made on another body: choose its skin here, or say that it is fine where it went.</summary>
    private bool DrawOtherBody(Layer l)
    {
        if (HasNoSkin(l) && Ws.Scan is { } scan)
        {
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Not painted on this body", "No se pinta en este cuerpo"), () =>
            {
                ImGui.TextWrapped(T("Your body doesn't have the skin this layer was made for. Choose the one it goes on:",
                                    "Tu cuerpo no tiene la piel para la que se hizo esta capa. Elige en cuál va:"));
                var skins = l.Kind == LayerKind.Color ? scan.Skins : scan.Groups;
                var labels = skins.Select(GroupLabel).ToArray();
                var chosen = -1;
                ImGui.SetNextItemWidth(FieldWidth);
                if (ImGui.Combo("##otherSkin", ref chosen, labels, labels.Length) && chosen >= 0)
                    Edit(() =>
                    {
                        l.GroupKey = skins[chosen].Key;
                        l.CheckPlace = false;
                    });
            });
            return true;
        }
        if (!l.CheckPlace)
            return false;
        Ui.Callout(FontAwesomeIcon.MapMarkerAlt, Ui.Warning, null, () =>
        {
            ImGui.TextWrapped(T("This layer was placed on another body: check where it is on this one.",
                                "Esta capa se colocó en otro cuerpo: comprueba dónde queda en este."));
            if (ImGui.SmallButton(T("It is fine there", "Ahí está bien")))
                l.CheckPlace = false;
        });
        return true;
    }

    private static void SameLineIfFits(FontAwesomeIcon icon, string text)
    {
        var style = ImGui.GetStyle();
        var width = Ui.IconWidth(icon) + style.ItemInnerSpacing.X + ImGui.CalcTextSize(text).X + style.FramePadding.X * 2;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }

    private static string ModFolderOf(string source)
    {
        var parts = source.Split('\\', '/');
        var i = Array.FindIndex(parts, p => p.Contains("drench", StringComparison.OrdinalIgnoreCase) || p.Contains("wet", StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? parts[i] : Path.GetFileName(source);
    }

    private static string DeleteHiddenTip(int count) => count == 0
        ? T("Delete the hidden layers (none is hidden now).", "Borrar las capas ocultas (ahora no hay ninguna).")
        : TF("Delete the {0} hidden layer(s) at once. Ctrl+Z brings them back.", "Borrar las {0} capas ocultas de una vez. Ctrl+Z las recupera.", count);

    private void DeleteHiddenLayers() => Ed.DeleteAll(Layers.Where(l => !l.Visible).ToList());

    private void LayerRowMenu(Layer l)
    {
        if (!ImGui.BeginPopupContextItem("##rowMenu"))
            return;
        Ed.SelectedId = l.Id;
        selectedLink = null;
        if (ImGui.MenuItem(l.Visible ? T("Hide", "Ocultar") : T("Show", "Mostrar")))
            afterLayerList = () => Edit(() => l.Visible = !l.Visible);
        if (ImGui.MenuItem(T("Copy", "Copiar"), "Ctrl+C"))
            CopyLayers(new[] { l });
        if (CanPaste && ImGui.MenuItem(T("Paste", "Pegar"), "Ctrl+V"))
            afterLayerList = PasteLayers;
        LayerGroupMenuItems(l);
        if (l.NeedsPicture && l.Image != null && ImGui.MenuItem(T("Save as PNG…", "Guardar como PNG…")))
            ExportLayers(new[] { l }, l.Name.Length > 0 ? l.Name : Path.GetFileNameWithoutExtension(l.ImagePath));
        if (l.Kind != LayerKind.Material && ImGui.MenuItem(T("Duplicate", "Duplicar"), "Ctrl+D"))
            afterLayerList = () => DuplicateLayer(l);
        if (!l.Fixed)
        {
            if (ImGui.MenuItem(T("To the other side", "Al otro lado")))
                afterLayerList = () => MirrorToOtherSide(l, copy: false);
            if (ImGui.MenuItem(T("Copy to the other side", "Copiar al otro lado")))
                afterLayerList = () => MirrorToOtherSide(l, copy: true);
        }
        ImGui.Separator();
        using (ImRaii.PushColor(ImGuiCol.Text, Ui.Danger))
        {
            if (ImGui.MenuItem(T("Delete", "Borrar"), T("Del", "Supr")))
                afterLayerList = () => DeleteLayer(l);
            var hidden = Layers.Count(x => !x.Visible);
            if (hidden > 0 && ImGui.MenuItem(TF("Delete the hidden layers ({0})", "Borrar las capas ocultas ({0})", hidden)))
                afterLayerList = DeleteHiddenLayers;
        }
        ImGui.EndPopup();
    }

    private void LayerDragAndDrop(Layer l)
    {
        if (ImGui.BeginDragDropSource())
        {
            draggedLayer = l.Id;
            ImGui.SetDragDropPayload(LayerPayload, ReadOnlySpan<byte>.Empty, ImGuiCond.None);
            Ui.Icon(KindIcon(l.Kind), KindColor(l.Kind));
            ImGui.SameLine();
            ImGui.TextUnformatted(l.Name.Length > 0 ? l.Name : Path.GetFileName(l.ImagePath));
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

    private void DrawProperties(Layer l, bool toolsFirst = false)
    {
        var propsStart = ImGui.GetCursorScreenPos();
        using var id = ImRaii.PushId("props" + l.Id);
        Ui.Section(T("Selected layer", "Capa seleccionada"), FontAwesomeIcon.SlidersH);
        if (l.Kind == LayerKind.Material)
        {
            DrawMaterialProperties(l);
            Spot("left.properties", propsStart);
            return;
        }
        if (toolsFirst)
            DrawTools(l);

        var index = Ed.IndexOf(l);
        using (ImRaii.Disabled(index >= Layers.Count - 1))
            if (Ui.GhostButton("up", FontAwesomeIcon.ArrowUp, T("Move up (drawn over the layers below)", "Subir (se pinta encima de las de abajo)")))
                Ed.Shift(l, +1);
        ImGui.SameLine();
        using (ImRaii.Disabled(index <= 0))
            if (Ui.GhostButton("down", FontAwesomeIcon.ArrowDown, T("Move down", "Bajar")))
                Ed.Shift(l, -1);
        ImGui.SameLine();
        if (Ui.GhostButton("dup", FontAwesomeIcon.Copy, T("Duplicate (Ctrl+D)", "Duplicar (Ctrl+D)")))
            DuplicateLayer(l);
        ImGui.SameLine();
        if (!l.Painted)
        {
            if (Ui.GhostButton("pic", FontAwesomeIcon.FolderOpen, T("Change the picture", "Cambiar la imagen") + "\n" + l.ImagePath))
                ChangePicture(l);
            ImGui.SameLine();
            if (Ui.GhostButton("reload", FontAwesomeIcon.Sync, T("Open the picture again (after editing it in another program)", "Volver a abrir la imagen (tras editarla en otro programa)")))
                _ = Ws.Pictures.Reload(l);
            ImGui.SameLine();
        }
        if (Ui.GhostButton("del", FontAwesomeIcon.Trash, T("Delete (Del)", "Borrar (Supr)"), Ui.Danger))
            DeleteLayer(l);

        if (l.ImageError != null)
        {
            Ui.Callout(FontAwesomeIcon.TimesCircle, Ui.Danger, T("The picture can't be opened", "La imagen no se puede abrir"), () =>
            {
                ImGui.TextWrapped(l.ImageError + "\n" + l.ImagePath);
                if (ImGui.SmallButton(T("Choose it again…", "Elegirla de nuevo…")))
                    ChangePicture(l);
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Try again", "Reintentar")))
                    _ = Ws.Pictures.Reload(l);
            });
        }
        else if (DrawOtherBody(l))
        {
        }
        else if (Ws.Painter.OffSkin.Contains(l.Id))
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, null,
                       l.Mode == PlacementMode.Uv
                           ? T("This layer is not on the body: move it over a tinted part of the texture.", "Esta capa no está sobre el cuerpo: muévela encima de una zona coloreada de la textura.")
                           : T("This layer is not on the body: drag it onto the skin in the 3D view.", "Esta capa no está sobre el cuerpo: arrástrala sobre la piel en la vista 3D."));

        var w = FieldWidth;
        NameEdit(l.Name, v => l.Name = v);

        var kind = (int)l.Kind;
        if (l.PatternId.Length == 0 && !l.Painted && Ui.Segmented("kind", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Image, T("Colour", "Color"), T("Paints the skin's colour texture (a picture).", "Pinta la textura de color de la piel (una imagen).")),
                (FontAwesomeIcon.Mountain, T("Relief", "Relieve"), T("Paints the skin's normal map (relief and shading).", "Pinta el normal map de la piel (relieve y sombreado).")),
                (FontAwesomeIcon.Sun, T("Shine", "Brillo"), T("Paints one channel of the skin's mask texture (usually shine).", "Pinta un canal de la textura de máscara de la piel (normalmente el brillo).")),
            }, ref kind))
            Edit(() => l.Kind = (LayerKind)kind);

        SliderEdit(T("Opacity", "Opacidad"), l.Opacity, 0f, 1f, "%.2f", v => l.Opacity = v);

        if (l.Kind == LayerKind.Color)
        {
            var blend = (int)l.Blend;
            var blends = new[] { T("Normal", "Normal"), T("Multiply", "Multiplicar"), T("Screen", "Trama"), T("Overlay", "Superponer") };
            ImGui.SetNextItemWidth(w);
            if (ImGui.Combo(T("Blend", "Fusión"), ref blend, blends, blends.Length))
                Edit(() => l.Blend = (BlendMode)blend);
            Tooltip(T("Multiply darkens like ink and keeps the skin's shading; Normal paints the picture as it is; Screen lightens; Overlay adds contrast.",
                      "Multiplicar oscurece como la tinta y conserva el sombreado de la piel; Normal pinta la imagen tal cual; Trama aclara; Superponer da contraste."));
            var tint = l.Tint;
            ImGui.SetNextItemWidth(w);
            if (ImGui.ColorEdit4(T("Tint", "Tinte"), ref tint, ImGuiColorEditFlags.AlphaPreviewHalf))
                l.Tint = tint;
            TrackEdit();
            Tooltip(l.TintMode == TintMode.Replace
                ? T("The colour the whole layer is painted in.", "El color con el que se pinta toda la capa.")
                : T("Multiplies the layer's colours: it colours white and light parts; dark parts stay dark. For any colour (black too), choose “One colour”.",
                    "Multiplica los colores de la capa: colorea lo blanco y lo claro; lo oscuro sigue oscuro. Para cualquier color (también negro), elige “Un color”."));
            if (l.Tint != Vector4.One || l.TintMode != TintMode.Multiply)
            {
                ImGui.SameLine();
                if (Ui.GhostButton("tintReset", FontAwesomeIcon.Times, T("No tint", "Sin tinte")))
                    Edit(() =>
                    {
                        l.Tint = Vector4.One;
                        l.TintMode = TintMode.Multiply;
                    });
            }
            var mode = (int)l.TintMode;
            if (Ui.Segmented("tintMode", new (FontAwesomeIcon?, string, string?)[]
                {
                    (null, T("Its colours × tint", "Sus colores × tinte"),
                     T("As it was: the tint multiplies the layer's own colours (white takes it fully, black doesn't change).",
                       "Como antes: el tinte multiplica los colores propios de la capa (el blanco lo toma entero, el negro no cambia).")),
                    (null, T("One colour", "Un color"),
                     T("Recolours the whole layer with the tint, keeping only its shape: pure black, pure red, any colour, whatever it was painted or drawn in.",
                       "Recolorea toda la capa con el tinte y solo conserva su forma: negro puro, rojo puro, cualquier color, lo hayas pintado o dibujado como sea.")),
                }, ref mode, true))
                Edit(() =>
                {
                    l.TintMode = (TintMode)mode;
                    if (l.TintMode == TintMode.Replace && l.Tint == Vector4.One)
                        l.Tint = Cfg.BrushColor with { W = 1f };
                });
            SliderEdit(T("Solidity", "Solidez"), l.Solidity, 1f, 8f, "%.1f", v => l.Solidity = v);
            Tooltip(T("Makes faint and soft parts solid: 1 as painted, higher turns a see-through stroke into full colour (what is clear stays clear).",
                      "Vuelve sólidas las partes tenues y suaves: 1 como se pintó, más alto convierte un trazo transparente en color pleno (lo transparente sigue transparente)."));
            DrawInkRelief(l);
            DrawGlow(l);
            DrawGuideOption(l);
        }
        else if (l.Kind == LayerKind.Normal)
        {
            SliderEdit(T("Strength", "Intensidad"), l.Strength, 0f, 2f, "%.2f", v => l.Strength = v);
            if (!l.Painted)
            {
                var height = l.FromHeight;
                if (ImGui.Checkbox(T("It is a height map (black and white)", "Es un mapa de alturas (blanco y negro)"), ref height))
                    Edit(() => l.FromHeight = height);
                Tooltip(T("For a black-and-white picture: white is raised, black sunken. Body Studio works out the relief from it.",
                          "Para una imagen en blanco y negro: el blanco sobresale y el negro se hunde. Body Studio calcula el relieve a partir de ella."));
                using (ImRaii.Disabled(l.FromHeight))
                {
                    var gl = l.OpenGlNormal;
                    if (ImGui.Checkbox(T("OpenGL normal map (green up)", "Normal map OpenGL (verde arriba)"), ref gl))
                        Edit(() => l.OpenGlNormal = gl);
                }
                Tooltip(T("Turn this on if bumps look like dents (Blender and many sites make OpenGL normal maps).",
                          "Actívalo si los bultos parecen hundidos (Blender y muchas webs hacen normal maps OpenGL)."));
            }
        }
        else
        {
            var paint = (int)l.Paint;
            if (Ui.Segmented("paint", new (FontAwesomeIcon?, string, string?)[]
                {
                    (FontAwesomeIcon.Sun, T("One channel", "Un canal"), T("Paints one channel of the mask towards the picture's lightness.", "Pinta un canal de la máscara según lo claro de la imagen.")),
                    (FontAwesomeIcon.Tint, T("Wet skin", "Piel mojada"), T("Paints the look of wet skin (shine up, roughness down) where the picture is light.",
                                                                          "Pinta el aspecto de piel mojada (más brillo, menos rugosidad) donde la imagen es clara.")),
                }, ref paint, true))
                Edit(() => l.Paint = (MaskPaint)paint);
            if (l.Paint == MaskPaint.Wet)
            {
                SliderEdit(T("Gloss", "Brillo de espejo"), l.WetGloss, 0f, 1f, "%.2f", v => l.WetGloss = Math.Clamp(v, 0f, 1f));
                Tooltip(T("How glossy the wet parts are: 0.5 is the gloss of the mod [SB] Wet Skin, 1 that of Drenched (a mirror).",
                          "Cuánto brillan las partes mojadas: 0,5 es el brillo del mod [SB] Wet Skin, 1 el de Drenched (un espejo)."));
                SliderEdit(T("Darken", "Oscurecer"), l.WetDarken, 0f, 1f, "%.2f", v => l.WetDarken = Math.Clamp(v, 0f, 1f));
                Tooltip(T("How much darker the wet parts get, as wet skin looks: 1 is what Drenched does, 0 leaves the colour as it was. On TBSE this is most of what makes skin look wet; over the whole body it can look too dark.",
                          "Cuánto se oscurecen las partes mojadas, como se ve la piel mojada: 1 es lo que hace Drenched y 0 deja el color como estaba. En TBSE es casi todo lo que hace que la piel se vea mojada; en todo el cuerpo puede quedar demasiado oscuro."));
                Ui.Hint(T("White in the picture is fully wet, black leaves the skin as it was. Opacity sets how wet.",
                          "El blanco de la imagen es totalmente mojado; el negro deja la piel como estaba. La opacidad decide cuánto."));
                if (Ws.Group(l.GroupKey)?.Mask is { } skinMask && WetSkin.FromWetMod(skinMask.Source))
                    Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Your skin is already wet", "Tu piel ya está mojada"),
                               TF("Its mask texture comes from a wet-skin mod ({0}), so it is already wet where that mod's pattern is, and this layer changes little there. Turn that mod off in Penumbra and read your body again to start from dry skin. (“Invert” wets the parts that were dry instead.)",
                                  "Su textura de máscara viene de un mod de piel mojada ({0}), así que ya está mojada donde está el patrón de ese mod, y esta capa cambia poco ahí. Desactiva ese mod en Penumbra y vuelve a leer tu cuerpo para empezar con la piel seca. («Invertir» moja en cambio las partes que estaban secas.)",
                                  ModFolderOf(skinMask.Source)));
            }
            else
            {
                var channel = (int)l.Channel;
                ImGui.TextUnformatted(T("Channel", "Canal"));
                ImGui.SameLine();
                if (Ui.Segmented("channel", Enum.GetValues<MaskChannel>().Select(c => ((FontAwesomeIcon?)null, ChannelName(c), (string?)null)).ToArray(), ref channel, true))
                    Edit(() => l.Channel = (MaskChannel)channel);
                Ui.Hint(T("What each channel does depends on the skin shader. The red one is usually the shine: try it and watch your character.",
                          "Lo que hace cada canal depende del shader de la piel. El rojo suele ser el brillo: pruébalo y mira a tu personaje."));
            }
            var invert = l.InvertMask;
            if (ImGui.Checkbox(T("Invert", "Invertir"), ref invert))
                Edit(() => l.InvertMask = invert);
            Tooltip(T("The picture's white paints low values and its black high ones.", "El blanco de la imagen pinta valores bajos y el negro, altos."));
        }

        if (!l.Fixed)
        {
            var mirror = l.Mirror;
            if (ImGui.Checkbox(T("Mirror", "Espejo"), ref mirror))
                Edit(() => l.Mirror = mirror);
            Tooltip(T("Flips the picture left to right, where it is. To put it on the other side of the body, use “To the other side”.",
                      "Voltea la imagen de izquierda a derecha, donde está. Para ponerla en el otro lado del cuerpo, usa “Al otro lado”."));
            DrawOtherSide(l);
        }
        Spot("left.properties", propsStart);

        if (!l.Fixed || l.Painted && l.Kind == LayerKind.Color)
            DrawAdjust(l);
        if (!toolsFirst)
            DrawTools(l);

        if (l.Fixed)
            DrawFixedPlacement(l, w);
        else
        {
            var placementStart = ImGui.GetCursorScreenPos();
            DrawPlacement(l, w);
            if (l.Mode == PlacementMode.Uv)
            {
                var tiled = l.Tiled;
                if (ImGui.Checkbox(T("Repeat over the body in 3D", "Repetir por el cuerpo en 3D"), ref tiled))
                    Edit(() => SetTiled(l, tiled));
                Tooltip(T("Repeats the picture over the whole skin in 3D (a pattern: freckles, scales, drops…), with no seams and on any body.",
                          "Repite la imagen por toda la piel en 3D (un patrón: pecas, escamas, gotas…), sin costuras y en cualquier cuerpo."));
            }
            Spot("left.placement", placementStart);
        }
    }

    private void DrawGuideOption(Layer l)
    {
        if (l.Tiled || l.PatternId.Length > 0)
            return;
        var guide = l.Guide;
        using (ImRaii.Disabled(l.Mode != PlacementMode.Uv))
            if (ImGui.Checkbox(T("Only a guide to trace over", "Solo una guía para calcar"), ref guide))
                Edit(() => l.Guide = guide);
        Tooltip(l.Mode != PlacementMode.Uv
            ? T("Only for layers flat on the texture: put it on the texture first.", "Solo para capas planas sobre la textura: ponla antes sobre la textura.")
            : T("Shown over the texture in every view of this window (colour, relief, shine) to trace over it with the brush, for example a photo of a wound while you paint a scar's relief. It is never painted on your skin, in the preview or in the saved mod.",
                "Se ve sobre la textura en todas las vistas de esta ventana (color, relieve, brillo) para calcar encima con el pincel, por ejemplo la foto de una herida mientras pintas el relieve de una cicatriz. Nunca se pinta en tu piel, ni en la vista previa ni en el mod guardado."));
    }

    private void DrawPlacement(Layer l, float w)
    {
        Ui.Section(T("Placement", "Colocación"), FontAwesomeIcon.Crosshairs);
        var mode = (int)l.Mode;
        if (Ui.Segmented("placement", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.BorderAll, T("On the texture", "En la textura"),
                 T("Flat: placed on the texture, follows its UV layout. Best for overlays made for your body and anything inside one part.",
                   "Plana: se coloca sobre la textura y sigue su mapa UV. Ideal para overlays hechos para tu cuerpo y para lo que cabe en una parte.")),
                (FontAwesomeIcon.Cube, T("On the body (3D)", "En el cuerpo (3D)"),
                 T("Projected like a sticker from the 3D view, so it can cross from one part to another without cuts.",
                   "Se proyecta como una calcomanía desde la vista 3D, así puede pasar de una parte a otra sin cortes.")),
            }, ref mode))
        {
            if (mode == (int)PlacementMode.Projected && l.Size.X * l.Size.Y >= 0.25f)
                ImGui.OpenPopup("##overlayToBody");
            else
                SwitchPlacement(l, (PlacementMode)mode);
        }
        if (ImGui.BeginPopup("##overlayToBody"))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + S(360));
            Ui.Status(T("This layer covers a large part of the texture.", "Esta capa cubre gran parte de la textura."), StatusKind.Warning);
            ImGui.TextWrapped(T("It looks like an overlay made for your body's texture layout: it belongs flat on the texture. As a sticker on the body, the whole picture is projected onto one spot, every tattoo in it at once.\n\nTo put one tattoo from it on the body, crop that tattoo into its own picture and add it as a new layer.",
                                "Parece un overlay hecho para el mapa de textura de tu cuerpo: va plano sobre la textura. Como calcomanía sobre el cuerpo, la imagen entera se proyecta en un solo sitio, con todos sus tatuajes a la vez.\n\nPara poner en el cuerpo un solo tatuaje de ella, recórtalo en su propia imagen y añádelo como capa nueva."));
            ImGui.PopTextWrapPos();
            if (Ui.Button(FontAwesomeIcon.BorderAll, T("Keep it flat", "Dejarla plana"), true))
                ImGui.CloseCurrentPopup();
            ImGui.SameLine();
            if (ImGui.Button(T("Put it on the body anyway", "Ponerla en el cuerpo igualmente")))
            {
                ImGui.CloseCurrentPopup();
                SwitchPlacement(l, PlacementMode.Projected);
            }
            ImGui.EndPopup();
        }

        if (l.Mode == PlacementMode.Projected)
        {
            var cm = l.WorldSize * 100f;
            ImGui.SetNextItemWidth(w);
            if (ImGui.DragFloat2(T("Size (cm)", "Tamaño (cm)"), ref cm, 0.1f, 0.5f, 200f, "%.1f"))
                l.WorldSize = Vector2.Max(cm / 100f, new Vector2(0.005f));
            TrackEdit();
            RotationSlider(l, w);
            FinePlacement(l);
            DrawReach(l);
            var wrap = l.Wrap;
            if (ImGui.Checkbox(T("Wrap around", "Envolver"), ref wrap))
                Edit(() => l.Wrap = wrap);
            Tooltip(T("Rolls the picture around the arm, leg or waist under it like a band, so it carries on round the back instead of fading at the sides. Its width goes round the limb (turn it 90° to run it along). A picture wider than the limb's girth is cut where its ends meet.",
                      "Enrolla la imagen alrededor del brazo, la pierna o la cintura que tiene debajo, como una banda, para que siga por detrás en vez de desvanecerse por los lados. Su ancho da la vuelta al miembro (gírala 90° para que vaya a lo largo). Si la imagen es más ancha que el contorno, se corta donde se juntan sus extremos."));
            var symmetric = l.Symmetric;
            if (ImGui.Checkbox(T("Both sides (mirrored)", "Ambos lados (en espejo)"), ref symmetric))
                Edit(() => l.Symmetric = symmetric);
            Tooltip(T("Also paints its mirror image on the other side of the body (left ↔ right), with the same picture, settings and erased parts. Its outline shows faintly in the 3D view.",
                      "Pinta también su imagen en espejo en el otro lado del cuerpo (izquierda ↔ derecha), con la misma imagen, ajustes y partes borradas. Su contorno se ve tenue en la vista 3D."));
            using (ImRaii.Disabled(l.Wrap))
            {
                var depth = l.Depth * 100f;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Depth (cm)", "Profundidad (cm)"), ref depth, 0.5f, 40f, "%.1f"))
                    l.Depth = depth / 100f;
                TrackEdit();
                Tooltip(T("How far in front of and behind its centre it reaches. Lower it if it also paints an arm or the other side.",
                          "Hasta dónde llega por delante y por detrás de su centro. Bájala si también pinta un brazo o el otro lado."));
                var angle = l.MaxAngle;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Wrap angle", "Ángulo de envoltura"), ref angle, 10f, 120f, "%.0f°"))
                    l.MaxAngle = angle;
                TrackEdit();
                Tooltip(T("How far around curves it wraps before fading out.", "Cuánto rodea las curvas antes de desvanecerse."));
            }
            using (ImRaii.Disabled(l.Image == null))
                if (Ui.Button(FontAwesomeIcon.Expand, T("Proportions", "Proporciones"), tooltip: T("Back to the picture's own proportions.", "Vuelve a las proporciones de la imagen.")) && l.Image != null)
                    Edit(() => l.WorldSize = new Vector2(l.WorldSize.X, l.WorldSize.X * l.Image.Height / l.Image.Width));
            ImGui.SameLine();
            if (Ui.Button(FontAwesomeIcon.GripLines, T("Straighten", "Enderezar"), tooltip: T("No rotation, upright.", "Sin giro, derecha.")))
                Edit(() =>
                {
                    l.Rotation = 0;
                    l.Up = Vector3.UnitY;
                });
            if (view != View.Body)
            {
                ImGui.SameLine();
                if (Ui.Button(FontAwesomeIcon.Cube, T("Show in 3D", "Ver en 3D")))
                    view = View.Body;
            }
            return;
        }

        if (Ws.Scan is { } scan && (l.Kind == LayerKind.Color ? scan.Skins : scan.Groups) is { Count: > 1 } skins && !HasNoSkin(l))
        {
            var gi = Math.Max(0, skins.FindIndex(g => g.Key == l.GroupKey));
            var labels = skins.Select(GroupLabel).ToArray();
            ImGui.SetNextItemWidth(w);
            if (ImGui.Combo(T("Skin", "Piel"), ref gi, labels, labels.Length))
                Edit(() =>
                {
                    l.GroupKey = skins[gi].Key;
                    l.CheckPlace = false;
                });
        }
        var center = l.Center;
        ImGui.SetNextItemWidth(w);
        if (ImGui.DragFloat2(T("Position", "Posición"), ref center, 0.001f, -0.5f, 1.5f, "%.3f"))
            l.Center = center;
        TrackEdit();
        var size = l.Size;
        ImGui.SetNextItemWidth(w);
        if (ImGui.DragFloat2(T("Size", "Tamaño"), ref size, 0.001f, 0.002f, 2f, "%.3f"))
            l.Size = Vector2.Max(size, new Vector2(0.002f));
        TrackEdit();
        RotationSlider(l, w);
        using (ImRaii.Disabled(l.Image == null))
            if (Ui.Button(FontAwesomeIcon.Expand, T("Proportions", "Proporciones"), tooltip: T("Back to the picture's own proportions.", "Vuelve a las proporciones de la imagen.")))
                Edit(() => FitAspect(l, l.Size.X));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.GripLines, T("Straighten", "Enderezar"), tooltip: T("No rotation.", "Sin giro.")))
            Edit(() => l.Rotation = 0);
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.ExpandArrowsAlt, T("Fill", "Llenar"),
                      tooltip: T("Covers the whole texture exactly: for overlays made for this body's texture layout.",
                                 "Cubre toda la textura exactamente: para overlays hechos para el mapa de textura de este cuerpo.")))
            Edit(() =>
            {
                l.Center = new Vector2(0.5f);
                l.Size = Vector2.One;
                l.Rotation = 0;
                l.Bend = 0;
            });
    }

    private void FinePlacement(Layer l)
    {
        var big = ImGui.GetIO().KeyShift;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, T("Move", "Mover"));
        ImGui.SameLine();
        var tip = T(" (1 mm; Shift: 1 cm). Arrow keys in the 3D view too.", " (1 mm; Mayús: 1 cm). También con las flechas en la vista 3D.");
        if (RepeatButton("slideL", FontAwesomeIcon.ArrowLeft, T("Left", "Izquierda") + tip)) Nudge3D(l, NudgeKind.Slide, new Vector2(-1, 0), big);
        ImGui.SameLine();
        if (RepeatButton("slideU", FontAwesomeIcon.ArrowUp, T("Up", "Arriba") + tip)) Nudge3D(l, NudgeKind.Slide, new Vector2(0, 1), big);
        ImGui.SameLine();
        if (RepeatButton("slideD", FontAwesomeIcon.ArrowDown, T("Down", "Abajo") + tip)) Nudge3D(l, NudgeKind.Slide, new Vector2(0, -1), big);
        ImGui.SameLine();
        if (RepeatButton("slideR", FontAwesomeIcon.ArrowRight, T("Right", "Derecha") + tip)) Nudge3D(l, NudgeKind.Slide, new Vector2(1, 0), big);
        ImGui.SameLine();
        var pushTip = T(" (1 mm; Shift: 1 cm). Page Up / Page Down in the 3D view.", " (1 mm; Mayús: 1 cm). Re Pág / Av Pág en la vista 3D.");
        if (RepeatButton("pushOut", FontAwesomeIcon.SearchPlus, T("Out of the skin", "Fuera de la piel") + pushTip)) Nudge3D(l, NudgeKind.Push, new Vector2(1, 0), big);
        ImGui.SameLine();
        if (RepeatButton("pushIn", FontAwesomeIcon.SearchMinus, T("Into the skin", "Dentro de la piel") + pushTip)) Nudge3D(l, NudgeKind.Push, new Vector2(-1, 0), big);

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, T("Tilt", "Inclinar"));
        ImGui.SameLine();
        var tiltTip = T(" (1°; Shift: 5°). Ctrl+arrows in the 3D view.", " (1°; Mayús: 5°). Ctrl+flechas en la vista 3D.");
        if (RepeatButton("tiltL", FontAwesomeIcon.ChevronLeft, T("Face turned left", "Cara hacia la izquierda") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(-1, 0), big);
        ImGui.SameLine();
        if (RepeatButton("tiltU", FontAwesomeIcon.ChevronUp, T("Top towards you", "Parte de arriba hacia ti") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(0, 1), big);
        ImGui.SameLine();
        if (RepeatButton("tiltD", FontAwesomeIcon.ChevronDown, T("Top away from you", "Parte de arriba lejos de ti") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(0, -1), big);
        ImGui.SameLine();
        if (RepeatButton("tiltR", FontAwesomeIcon.ChevronRight, T("Face turned right", "Cara hacia la derecha") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(1, 0), big);
        ImGui.SameLine();
        var turnTip = T(" (1°; Shift: 15°). Alt+left/right in the 3D view.", " (1°; Mayús: 15°). Alt+izquierda/derecha en la vista 3D.");
        if (RepeatButton("turnL", FontAwesomeIcon.UndoAlt, T("Turn left", "Girar a la izquierda") + turnTip)) Nudge3D(l, NudgeKind.Turn, new Vector2(-1, 0), big);
        ImGui.SameLine();
        if (RepeatButton("turnR", FontAwesomeIcon.RedoAlt, T("Turn right", "Girar a la derecha") + turnTip)) Nudge3D(l, NudgeKind.Turn, new Vector2(1, 0), big);

        if (Ui.Button(FontAwesomeIcon.Eye, T("Face the view", "Mirar a la vista"),
                      tooltip: T("Undoes the tilt: it projects straight from where you look now, and stays where it is.",
                                 "Deshace la inclinación: se proyecta de frente desde donde miras ahora y se queda donde está.")))
            FaceView(l);
        ImGui.SameLine();
        using (ImRaii.Disabled(!CanStickToSkin))
            if (Ui.Button(FontAwesomeIcon.Magnet, T("Back onto the skin", "Volver a la piel"),
                          tooltip: CanStickToSkin
                              ? T("Puts it back on the skin under its centre, facing it straight (undoes sliding and tilting).",
                                  "La vuelve a poner sobre la piel bajo su centro, de frente a ella (deshace el desplazamiento y la inclinación).")
                              : T("Open the 3D view to use this.", "Abre la vista 3D para usarlo.")))
                StickToSkin(l);
    }

    private bool RepeatButton(string id, FontAwesomeIcon icon, string tooltip)
    {
        Ui.IconButton(id, icon, tooltip);
        return HeldDown();
    }

    private void RotationSlider(Layer l, float w)
    {
        var deg = l.Rotation / Deg;
        ImGui.SetNextItemWidth(w);
        if (ImGui.SliderFloat(T("Rotation", "Rotación"), ref deg, -180f, 180f, "%.0f°"))
            l.Rotation = deg * Deg;
        TrackEdit();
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

    private void NameEdit(string name, Action<string> set)
    {
        ImGui.SetNextItemWidth(FieldWidth);
        if (ImGui.InputText(T("Name", "Nombre"), ref name, 80))
            set(name);
        if (ImGui.IsItemActivated())
            Ed.Begin();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ed.End();
    }

    private void SliderEdit(string label, float value, float min, float max, string format, Action<float> set, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        ImGui.SetNextItemWidth(FieldWidth);
        if (ImGui.SliderFloat(label, ref value, min, max, format, flags))
            set(value);
        TrackEdit();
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
            Ed.Add(added);
            foreach (var layer in added)
                _ = Ws.Pictures.Load(layer);
            tool = Tool.Move;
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

    private void DrawNewPaintPopup(SkinGroup? group)
    {
        if (group == null || !ImGui.BeginPopup("##newPaint"))
            return;
        ImGui.TextColored(Muted, T("A new layer to paint on", "Una capa nueva para pintar"));
        foreach (var (kind, icon, label, tip) in new[]
                 {
                     (LayerKind.Color, FontAwesomeIcon.Palette, T("Colour", "Color"),
                      T("Paint colour on the skin: make-up, freckles, blush, bruises, dirt, your own tattoo.",
                        "Pinta color en la piel: maquillaje, pecas, rubor, moratones, suciedad, tu propio tatuaje.")),
                     (LayerKind.Normal, FontAwesomeIcon.Mountain, T("Relief", "Relieve"),
                      T("Paint bumps and dents on the skin's relief: scars, veins, muscles, wrinkles.",
                        "Pinta bultos y hendiduras en el relieve de la piel: cicatrices, venas, músculos, arrugas.")),
                     (LayerKind.Mask, FontAwesomeIcon.Sun, T("Shine", "Brillo"),
                      T("Paint how shiny the skin is: sweat, oil, wet lips, matte patches.",
                        "Pinta cuánto brilla la piel: sudor, aceite, labios mojados, zonas mate.")),
                 })
        {
            var tex = group.TextureFor(kind);
            using (ImRaii.Disabled(tex == null))
                if (ImGui.Selectable($"{label}##paint{(int)kind}"))
                    AddPaintLayer(group, kind);
            Tooltip(tex == null ? T("This skin has no texture of that kind to paint on.", "Esta piel no tiene una textura de ese tipo donde pintar.") : tip);
        }
        ImGui.Separator();
        ImGui.TextColored(Muted, T("Ready-made", "Preparadas"));
        var hasMask = group.TextureFor(LayerKind.Mask) != null;
        foreach (var (id, label, tip, gloss, darken) in new[]
                 {
                     ("wet", T("Shine · wet", "Brillo · mojado"),
                      T("Wet skin, as the mod Drenched paints it: very shiny and a little darker.", "Piel mojada, como la pinta el mod Drenched: muy brillante y algo más oscura."), WetSkin.DrenchedGloss, 1f),
                     ("gloss", T("Shine · glossy", "Brillo · lustroso"),
                      T("Strong shine without darkening: oiled or glossy skin, highlights on cheekbones, lips and shoulders.",
                        "Brillo fuerte sin oscurecer: piel aceitada o lustrosa, luces en pómulos, labios y hombros."), WetSkin.DrenchedGloss, 0f),
                     ("satin", T("Shine · satin", "Brillo · satinado"),
                      T("A soft sheen: sweat, a dewy look, healthy skin.", "Un brillo suave: sudor, aspecto jugoso, piel sana."), 0.5f, 0f),
                 })
        {
            using (ImRaii.Disabled(!hasMask))
                if (ImGui.Selectable($"{label}##paint{id}"))
                    AddShine(group, label, gloss, darken);
            Tooltip(hasMask ? tip : T("This skin has no texture of that kind to paint on.", "Esta piel no tiene una textura de ese tipo donde pintar."));
        }
        using (ImRaii.Disabled(!hasMask))
            if (ImGui.Selectable(T("Matte", "Mate") + "##paintMatte"))
                AddMatte(group);
        Tooltip(T("Takes the shine away where you paint: powdered or dry skin, a matte T-zone.", "Quita el brillo donde pintas: piel empolvada o seca, zona T mate."));
        using (ImRaii.Disabled(group.TextureFor(LayerKind.Color) == null))
            if (ImGui.Selectable(T("Glow", "Resplandor") + "##paintGlow"))
                AddGlow(group);
        Tooltip(GlowBlockText(SkinGlow.Block(group)) is { } dark
            ? dark + "\n" + T("A soft light colour is painted instead, with the airbrush.", "En su lugar se pinta un color claro y suave, con el aerógrafo.")
            : T("Light that comes out of the skin where you paint, with the airbrush: it also shows in the dark. Its colour and brightness are in the layer.",
                "Luz que sale de la piel donde pintas, con el aerógrafo: también se ve a oscuras. Su color y su luminosidad están en la capa."));
        using (ImRaii.Disabled(group.TextureFor(LayerKind.Normal) == null && group.Diffuse is not { Overlay: true }))
            if (ImGui.Selectable(T("Scar", "Cicatriz") + "##paintScar"))
                AddScar(group);
        Tooltip(T("Three layers painted together by one brush: a raised ridge on the relief, a paler or pinker colour and a slight sheen. Paint the line once and all three follow it.",
                  "Tres capas que pinta a la vez un solo pincel: un relieve levantado, un color más claro o rosado y un ligero brillo. Pintas la línea una vez y las tres la siguen."));
        ImGui.EndPopup();
    }

    private void AddPaintLayer(SkinGroup group, LayerKind kind)
    {
        if (PaintLayer(group, kind) is not { } layer)
            return;
        Ed.Add(layer);
        tool = Tool.Brush;
        viewKind = kind;
    }

    private void AddEffect(SkinGroup group, LayerKind kind, string name, Action<Layer> setUp)
    {
        if (PaintLayer(group, kind) is not { } l)
            return;
        l.Name = name;
        setUp(l);
        openGroups.Add(LayerGroups.NewGroup(Layers, new[] { l }, name));
        selectedLink = null;
        Ed.Add(l);
        tool = Tool.Brush;
        viewKind = kind;
    }

    private void AddShine(SkinGroup group, string name, float gloss, float darken) => AddEffect(group, LayerKind.Mask, name, l =>
    {
        l.WetGloss = gloss;
        l.WetDarken = darken;
        l.PaintValue = Vector4.One;
    });

    private void AddMatte(SkinGroup group) => AddEffect(group, LayerKind.Mask, T("Matte", "Mate"), l =>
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
        Ed.Add(added);
        if (added.Count >= 2)
            SelectGroup(link, added);
        ApplyScarBrush(ScarBrushes[0], added.FirstOrDefault(a => a.Kind == LayerKind.Color));
        tool = Tool.Brush;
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

    private void DrawReach(Layer l)
    {
        if (Ws.Scan is not { Face: not null } scan)
            return;
        var reach = (int)l.Reach;
        string? auto = null;
        if (l.Reach == SkinReach.Auto)
        {
            var key = (l.Id, l.Origin, l.Wrap, (object)scan);
            if (reachKey != key)
                (reachKey, reachOnFace) = (key, Services.TextureJob.CentreOnFace(l, scan.Groups));
            auto = reachOnFace ? T("now: the face", "ahora: la cara") : T("now: the body", "ahora: el cuerpo");
        }
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(T("Paints on", "Pinta en"));
        ImGui.SameLine();
        if (Ui.Segmented("reach", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Auto", "Auto"), T("The skin under its centre: the face when its centre is on the face, otherwise the body.",
                                            "La piel bajo su centro: la cara si su centro está en la cara y, si no, el cuerpo.")),
                (null, T("Body", "Cuerpo"), T("Only the body, never the face (a big sticker on the chest or neck stops at the chin).",
                                              "Solo el cuerpo, nunca la cara (una calcomanía grande en el pecho o el cuello se para en la barbilla).")),
                (null, T("Face", "Cara"), T("Only the face, never the body.", "Solo la cara, nunca el cuerpo.")),
                (null, T("Both", "Ambos"), T("The face and the body, crossing the neck.", "La cara y el cuerpo, pasando por el cuello.")),
            }, ref reach, true))
            Edit(() => l.Reach = (SkinReach)reach);
        if (auto != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, auto);
        }
        DrawOneSide(l, scan, l.Reach != SkinReach.Body && (l.Reach != SkinReach.Auto || reachOnFace));
    }

    private void DrawOneSide(Layer l, BodyScan scan, bool onFace)
    {
        if (l.Kind != LayerKind.Color || (!onFace && !l.OneSide))
            return;
        if (!l.OneSide && scan.Groups.Any(g => g.SidesSplit))
            return;
        var one = l.OneSide;
        using (ImRaii.Disabled(scan.FacePaintSkin == null && !one))
            if (ImGui.Checkbox(T("Only this side of the face", "Solo este lado de la cara"), ref one))
                Edit(() => l.OneSide = one);
        Tooltip(T("The face's texture holds half the face and the game draws it on both halves, so whatever is painted on it shows on both sides. On: this layer goes into your face paint instead, where each side has its own place. Colour only (no relief); it needs a face paint chosen in your character's looks.",
                  "La textura de la cara tiene media cara y el juego la dibuja en las dos mitades, así que lo que se pinta en ella sale en los dos lados. Activado: esta capa va a tu pintura facial, donde cada lado tiene su sitio. Solo color (sin relieve); hace falta tener una pintura facial elegida en el aspecto de tu personaje."));
        if (scan.FacePaintSkin == null)
            Ui.Hint(T("Choose any face paint for your character (Glamourer or the aesthetician) and read your body again: Body Studio paints over it.",
                      "Elige cualquier pintura facial para tu personaje (Glamourer o el esteticista) y vuelve a leer tu cuerpo: Body Studio pinta encima."));
        else if (one)
            DrawFacePaintColourNote(scan);
    }

    private void DrawFacePaintColourNote(BodyScan scan)
    {
        if (scan.Colors is { } c && !FacePaintSkin.ColourIsWhite(c.FacePaint))
            Ui.Callout(FontAwesomeIcon.Palette, Ui.Warning, T("Face paint colour", "Color de la pintura facial"),
                       T("The game tints the face paint with your face paint colour. Set it to white in Glamourer to see these colours as painted (and read your body again).",
                         "El juego tiñe la pintura facial con tu color de pintura facial. Ponlo en blanco en Glamourer para ver estos colores tal como los pintas (y vuelve a leer tu cuerpo)."));
    }

    private void DrawInkRelief(Layer l)
    {
        var hasNormal = l.Mode == PlacementMode.Uv
            ? Ws.Group(l.GroupKey)?.Normal != null
            : Ws.Scan?.Groups.Any(g => g.Normal != null) ?? false;
        var on = l.InkRelief > 0;
        using (ImRaii.Disabled(!hasNormal && !on))
            if (ImGui.Checkbox(T("Relief from this picture", "Relieve a partir de esta imagen"), ref on))
                Edit(() => l.InkRelief = on ? 0.6f : 0f);
        Tooltip(hasNormal
            ? T("Also paints this picture on the skin's normal map, so it catches the light in 3D: raised ink, engraved lines, embossed details. It follows the picture: moving, erasing, mirroring or hiding it does the same to the relief.",
                "Pinta también esta imagen en el normal map de la piel, para que reciba la luz en 3D: tinta en relieve, líneas grabadas, detalles en relieve. Sigue a la imagen: moverla, borrarla, reflejarla u ocultarla hace lo mismo con el relieve.")
            : T("This skin has no normal map to paint the relief on.", "Esta piel no tiene normal map donde pintar el relieve."));
        if (!on)
            return;

        using var indent = ImRaii.PushIndent(S(6));
        var from = (int)l.ReliefFrom;
        if (Ui.Segmented("reliefFrom", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Edges", "Bordes"), T("The outline of the ink is raised; its flat inside keeps the skin's relief. For tattoos.",
                                               "Se levanta el contorno de la tinta; su interior plano conserva el relieve de la piel. Para tatuajes.")),
                (null, T("Whole picture", "Toda la imagen"), T("Every line and shade of the picture becomes relief by its darkness. For detailed pictures: linework, stitching, skin texture.",
                                                              "Cada línea y sombra de la imagen se vuelve relieve según lo oscura que es. Para imágenes con detalle: trazos finos, costuras, textura de la piel.")),
            }, ref from, true))
            Edit(() => l.ReliefFrom = (ReliefSource)from);
        var sinks = l.ReliefSinks;
        if (ImGui.Checkbox(l.ReliefFrom == ReliefSource.Detail ? T("Shadow depth (dark parts sink)", "Profundidad de sombra (lo oscuro se hunde)")
                                                               : T("Sunk instead of raised", "Hundido en vez de en relieve"), ref sinks))
            Edit(() => l.ReliefSinks = sinks);
        Tooltip(T("On: the relief goes into the skin, like an engraved line. Off: it comes out of the skin.",
                  "Activado: el relieve entra en la piel, como una línea grabada. Desactivado: sale de la piel."));
        SliderEdit(T("Relief height", "Altura del relieve"), l.InkRelief, Layer.InkReliefMin, Layer.InkReliefMax, "%.2f", v => l.InkRelief = v,
                   ImGuiSliderFlags.Logarithmic);
        Tooltip(T("Low: barely felt, like a healed tattoo. High: deep and sharply embossed. See it in the Normal map view.",
                  "Bajo: apenas se nota, como un tatuaje curado. Alto: profundo y muy marcado. Míralo en la vista Normal map."));
    }

    private void DrawFacePaintSkinNote(BodyScan scan)
    {
        Ui.Hint(T("Face paint: paint or place pictures on one side of the face only. It goes into your face paint's texture (what it had stays under it) and every character wearing this face paint in this collection shows it too. Flipping the face paint in game swaps the sides.",
                  "Pintura facial: pinta o pon imágenes en un solo lado de la cara. Va a la textura de tu pintura facial (lo que tenía se queda debajo), y cualquier personaje con esta pintura facial en esta colección también lo verá. Invertir la pintura facial en el juego cambia los lados."));
        DrawFacePaintColourNote(scan);
    }
}
