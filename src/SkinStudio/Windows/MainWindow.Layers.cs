using System;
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

/// <summary>
/// The left panel: the skins of the body, the layers (show/hide, reorder by dragging, status at a glance) and the
/// selected layer's settings.
/// </summary>
internal sealed partial class MainWindow
{
    private bool viewNormal;
    private const string LayerPayload = "SKINSTUDIO_LAYER";
    private Guid? draggedLayer;

    private static string SlotName(BodySlot slot) => slot switch
    {
        BodySlot.Body => T("Torso", "Torso"),
        BodySlot.Hands => T("Hands", "Manos"),
        BodySlot.Legs => T("Legs", "Piernas"),
        BodySlot.Feet => T("Feet", "Pies"),
        _ => T("Other", "Otro"),
    };

    private static Vector4 SlotColor(BodySlot slot)
    {
        var col = SlotColors[slot];
        return new Vector4((col & 0xFF) / 255f, (col >> 8 & 0xFF) / 255f, (col >> 16 & 0xFF) / 255f, 1f);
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
            var g = selectedGroup != null ? scan.Groups.FirstOrDefault(x => x.Key == selectedGroup) : null;
            g ??= scan.Groups[0];
            selectedGroup = g.Key;
            return g;
        }
    }

    private void DrawLeft()
    {
        FitNewLayers();

        // ---- skins
        var skinsStart = ImGui.GetCursorScreenPos();
        Ui.Section(T("Skin", "Piel"), FontAwesomeIcon.User, true);
        var current = CurrentGroup;
        if (Ws.Scan is { } scan)
        {
            foreach (var g in scan.Groups)
                DrawSkinRow(g, g == current);
            var fromGear = scan.Groups.SelectMany(g => g.Parts).Where(p => p.FromGear).Select(p => SlotName(p.Slot)).Distinct().ToList();
            if (fromGear.Count > 0)
                Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Gear in the way", "El equipo estorba"),
                           TF("{0}: only the skin your gear leaves visible (the base body could not be read). Take the gear off and read again.",
                              "{0}: solo la piel que deja ver tu equipo (no se pudo leer el cuerpo base). Quítate el equipo y vuelve a leer.", string.Join(", ", fromGear)));
        }
        else if (Ws.Scanning)
            Ui.Status(T("Reading your body…", "Leyendo tu cuerpo…"), StatusKind.Busy);
        else
            Ui.Hint(T("Not read yet: press “Read my body” at the top.", "Aún no se ha leído: pulsa “Leer mi cuerpo” arriba."));
        if (Ws.Scan != null)
            Spot("left.skins", skinsStart);

        // ---- layers
        var layersStart = ImGui.GetCursorScreenPos();
        Ui.Section(T("Layers", "Capas"), FontAwesomeIcon.LayerGroup, right: Cfg.Layers.Count > 0 ? Cfg.Layers.Count.ToString() : null);
        using (ImRaii.Disabled(current == null))
        {
            if (Ui.Button(FontAwesomeIcon.Image, T("Picture", "Imagen"), current != null && Cfg.Layers.Count == 0, tint: Ui.Ink))
                AddLayer(LayerKind.Color);
            if (current != null)
                Tut.Anchor("left.addPicture");
            Tooltip(current == null
                ? T("Read your body first.", "Primero lee tu cuerpo.")
                : T("Add a picture (tattoo, freckles, make-up…). PNG with transparency works best. Several files at once make several layers.",
                    "Añade una imagen (tatuaje, pecas, maquillaje…). Mejor un PNG con transparencia. Varios archivos a la vez crean varias capas."));
            ImGui.SameLine();
            if (Ui.Button(FontAwesomeIcon.Mountain, T("Normal map", "Normal map"), tint: Ui.Relief))
                AddLayer(LayerKind.Normal);
            if (current != null)
                Tut.Anchor("left.addNormal");
            Tooltip(current == null
                ? T("Read your body first.", "Primero lee tu cuerpo.")
                : T("Add a normal map (scars, muscles, stitches…): it is blended with the skin's own relief.",
                    "Añade un normal map (cicatrices, músculos, costuras…): se mezcla con el relieve propio de la piel."));
        }
        var w3 = Ui.IconButtonWidth(FontAwesomeIcon.Undo) * 3 + ImGui.GetStyle().ItemSpacing.X * 2;
        Ui.AlignRight(w3);
        using (ImRaii.Disabled(!history.CanUndo))
            if (Ui.GhostButton("undo", FontAwesomeIcon.Undo, T("Undo (Ctrl+Z)", "Deshacer (Ctrl+Z)")))
                Undo();
        ImGui.SameLine();
        using (ImRaii.Disabled(!history.CanRedo))
            if (Ui.GhostButton("redo", FontAwesomeIcon.Redo, T("Redo (Ctrl+Y)", "Rehacer (Ctrl+Y)")))
                Redo();
        ImGui.SameLine();
        var anyShown = Cfg.Layers.Any(l => l.Visible);
        using (ImRaii.Disabled(Cfg.Layers.Count == 0))
            if (Ui.GhostButton("allVisible", anyShown ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye,
                               anyShown ? T("Hide every layer for now, to compare with your skin as it was. Nothing is deleted.",
                                            "Oculta todas las capas por ahora, para comparar con tu piel como estaba. No se borra nada.")
                                        : T("Show every layer again.", "Vuelve a mostrar todas las capas.")))
            {
                Remember();
                foreach (var l in Cfg.Layers)
                    l.Visible = !anyShown;
                Ws.Save();
            }

        var rowH = ImGui.GetFrameHeightWithSpacing();
        var listHeight = Math.Clamp(Cfg.Layers.Count, 2, 8) * rowH + ImGui.GetStyle().WindowPadding.Y * 2;
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = 0.55f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(5)))
        using (var list = ImRaii.Child("##layers", new Vector2(0, listHeight), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (list)
            {
                if (Cfg.Layers.Count == 0)
                {
                    Ui.Hint(current == null
                        ? T("Read your body, then add a picture or a normal map.", "Lee tu cuerpo y luego añade una imagen o un normal map.")
                        : T("No layers yet: add a picture or a normal map above.", "Todavía no hay capas: añade una imagen o un normal map arriba."));
                }
                // Top of the list = drawn last (on top), like in painting programs.
                for (var i = Cfg.Layers.Count - 1; i >= 0; i--)
                    DrawLayerRow(Cfg.Layers[i]);
            }
        }
        Spot("left.layers", layersStart);
        if (Cfg.Layers.Count > 1)
            Ui.Hint(T("Drag a layer to change its order: the top one is painted over the others.",
                      "Arrastra una capa para cambiar su orden: la de arriba se pinta encima de las demás."));

        if (SelectedLayer is { } sel)
            DrawProperties(sel);
    }

    private void DrawSkinRow(SkinGroup g, bool selected)
    {
        using var id = ImRaii.PushId(g.Key);
        var start = ImGui.GetCursorPos();
        if (ImGui.Selectable("##skin", selected, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight())))
            selectedGroup = g.Key;
        Tooltip((g.Diffuse != null ? T("Colour: ", "Color: ") + g.Diffuse.GamePath + "\n" : string.Empty) +
                (g.Normal != null ? T("Normal map: ", "Normal map: ") + g.Normal.GamePath + "\n" : string.Empty) +
                string.Join("\n", g.Parts.Select(p => SlotName(p.Slot) + ": " + p.ModelSource)));
        var end = ImGui.GetCursorPos();
        ImGui.SetCursorPos(start + new Vector2(S(4), (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2 - S(1)));
        foreach (var slot in g.Slots)
        {
            Ui.Chip(SlotName(slot), SlotColor(slot));
            ImGui.SameLine(0, S(3));
        }
        var count = Cfg.Layers.Count(l => l.Mode == PlacementMode.Uv && l.GroupKey == g.Key);
        if (count > 0)
        {
            ImGui.SameLine();
            Ui.Icon(FontAwesomeIcon.LayerGroup, Muted);
            ImGui.SameLine(0, S(3));
            ImGui.TextColored(Muted, count.ToString());
        }
        ImGui.SetCursorPos(end);
    }

    private void DrawLayerRow(Layer l)
    {
        using var id = ImRaii.PushId(l.Id.ToString());
        var selected = selectedLayer == l.Id;
        if (Ui.GhostButton("vis", l.Visible ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                           T("Show or hide this layer. A hidden layer is kept, but is neither painted nor saved in the mod.",
                             "Muestra u oculta esta capa. Una capa oculta se conserva, pero no se pinta ni se guarda en el mod."),
                           l.Visible ? null : Muted))
        {
            Remember();
            l.Visible = !l.Visible;
            Ws.Save();
        }
        ImGui.SameLine();
        var onOther = l.Mode == PlacementMode.Uv && l.GroupKey != selectedGroup;
        var kindColor = l.Kind == LayerKind.Color ? Ui.Ink : Ui.Relief;
        var rowStart = ImGui.GetCursorScreenPos();
        var name = l.Name.Length > 0 ? l.Name : Path.GetFileName(l.ImagePath);
        var status = LayerStatus(l, onOther);
        var statusW = status is { } st ? Ui.IconWidth(st.Icon) + S(6) : 0;
        var placementIcon = l.Mode == PlacementMode.Projected ? FontAwesomeIcon.Cube : FontAwesomeIcon.BorderAll;
        var iconsW = Ui.IconWidth(FontAwesomeIcon.Image) + Ui.IconWidth(placementIcon) + S(14) + statusW;
        using (ImRaii.PushColor(ImGuiCol.Text, Muted, onOther || !l.Visible))
        {
            if (ImGui.Selectable("##row", selected, ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, ImGui.GetFrameHeight())))
            {
                selectedLayer = l.Id;
                if (onOther && Ws.Group(l.GroupKey) != null)
                    selectedGroup = l.GroupKey;
            }
        }
        if (status is { } s1)
            Tooltip(s1.Tip);
        LayerDragAndDrop(l);

        // Contents over the selectable: kind icon, name, then placement and status icons on the right.
        var dl = ImGui.GetWindowDrawList();
        var rowMax = ImGui.GetItemRectMax();
        var y = rowStart.Y + (ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2;
        var x = rowStart.X + S(4);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(l.Visible ? kindColor : kindColor with { W = 0.45f }), (l.Kind == LayerKind.Color ? FontAwesomeIcon.Image : FontAwesomeIcon.Mountain).ToIconString());
        x += Ui.IconWidth(FontAwesomeIcon.Image) + S(6);
        var nameWidth = rowMax.X - x - iconsW;
        var text = Fit(name + (l.Image == null && l.ImageError == null ? "  " + T("(loading…)", "(cargando…)") : string.Empty), nameWidth);
        dl.AddText(new Vector2(x, y), ImGui.GetColorU32(onOther || !l.Visible ? Muted : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), text);
        var right = rowMax.X - S(4);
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

    /// <summary>What is wrong with a layer, if anything: an icon, its colour and an explanation.</summary>
    private (FontAwesomeIcon Icon, Vector4 Color, string Tip)? LayerStatus(Layer l, bool onOther)
    {
        if (l.ImageError != null)
            return (FontAwesomeIcon.TimesCircle, Ui.Danger, T("The picture can't be opened: ", "La imagen no se puede abrir: ") + l.ImageError + "\n" + l.ImagePath);
        if (Ws.OffSkin.Contains(l.Id))
            return (FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Not on the body: nothing is painted.", "No está sobre el cuerpo: no se pinta nada."));
        if (onOther && Ws.Group(l.GroupKey) is { } g)
            return (FontAwesomeIcon.InfoCircle, Muted, TF("On another skin: {0}", "En otra piel: {0}", GroupLabel(g)));
        return null;
    }

    /// <summary>Drag a layer row onto another to put it there (one undo step).</summary>
    private void LayerDragAndDrop(Layer l)
    {
        if (ImGui.BeginDragDropSource())
        {
            draggedLayer = l.Id;
            ImGui.SetDragDropPayload(LayerPayload, ReadOnlySpan<byte>.Empty, ImGuiCond.None);
            Ui.Icon(l.Kind == LayerKind.Color ? FontAwesomeIcon.Image : FontAwesomeIcon.Mountain, l.Kind == LayerKind.Color ? Ui.Ink : Ui.Relief);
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
                var moving = Cfg.Layers.FirstOrDefault(x => x.Id == from);
                if (moving != null)
                {
                    Remember();
                    var to = Cfg.Layers.IndexOf(l);
                    Cfg.Layers.Remove(moving);
                    Cfg.Layers.Insert(Math.Clamp(to, 0, Cfg.Layers.Count), moving);
                    selectedLayer = moving.Id;
                    Ws.Save();
                }
                draggedLayer = null;
            }
            ImGui.EndDragDropTarget();
        }
    }

    /// <summary>Cuts a text with "…" so it fits in <paramref name="width"/>.</summary>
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

    private void DrawProperties(Layer l)
    {
        var propsStart = ImGui.GetCursorScreenPos();
        using var id = ImRaii.PushId("props" + l.Id);
        Ui.Section(T("Selected layer", "Capa seleccionada"), FontAwesomeIcon.SlidersH);

        // Order and actions
        var index = Cfg.Layers.IndexOf(l);
        using (ImRaii.Disabled(index >= Cfg.Layers.Count - 1))
            if (Ui.GhostButton("up", FontAwesomeIcon.ArrowUp, T("Move up (drawn over the layers below)", "Subir (se pinta encima de las de abajo)")))
            {
                Remember();
                (Cfg.Layers[index], Cfg.Layers[index + 1]) = (Cfg.Layers[index + 1], Cfg.Layers[index]);
                Ws.Save();
            }
        ImGui.SameLine();
        using (ImRaii.Disabled(index <= 0))
            if (Ui.GhostButton("down", FontAwesomeIcon.ArrowDown, T("Move down", "Bajar")))
            {
                Remember();
                (Cfg.Layers[index], Cfg.Layers[index - 1]) = (Cfg.Layers[index - 1], Cfg.Layers[index]);
                Ws.Save();
            }
        ImGui.SameLine();
        if (Ui.GhostButton("dup", FontAwesomeIcon.Copy, T("Duplicate (Ctrl+D)", "Duplicar (Ctrl+D)")))
            DuplicateLayer(l);
        ImGui.SameLine();
        if (Ui.GhostButton("pic", FontAwesomeIcon.FolderOpen, T("Change the picture", "Cambiar la imagen") + "\n" + l.ImagePath))
            ChangePicture(l);
        ImGui.SameLine();
        if (Ui.GhostButton("reload", FontAwesomeIcon.Sync, T("Open the picture again (after editing it in another program)", "Volver a abrir la imagen (tras editarla en otro programa)")))
            _ = Ws.ReloadImage(l);
        ImGui.SameLine();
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
                    _ = Ws.ReloadImage(l);
            });
        }
        else if (Ws.OffSkin.Contains(l.Id))
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, null,
                       l.Mode == PlacementMode.Uv
                           ? T("This layer is not on the body: move it over a tinted part of the texture.", "Esta capa no está sobre el cuerpo: muévela encima de una zona coloreada de la textura.")
                           : T("This layer is not on the body: drag it onto the skin in the 3D view.", "Esta capa no está sobre el cuerpo: arrástrala sobre la piel en la vista 3D."));

        var w = S(200);
        var name = l.Name;
        ImGui.SetNextItemWidth(w);
        if (ImGui.InputText(T("Name", "Nombre"), ref name, 80))
            l.Name = name;
        if (ImGui.IsItemActivated())
            Remember();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ws.Save();

        var kind = (int)l.Kind;
        if (Ui.Segmented("kind", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Image, T("Colour", "Color"), T("Paints the skin's colour texture (a picture).", "Pinta la textura de color de la piel (una imagen).")),
                (FontAwesomeIcon.Mountain, T("Relief", "Relieve"), T("Paints the skin's normal map (relief and shading).", "Pinta el normal map de la piel (relieve y sombreado).")),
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
            if (l.Tint != Vector4.One)
            {
                ImGui.SameLine();
                if (Ui.GhostButton("tintReset", FontAwesomeIcon.Times, T("No tint", "Sin tinte")))
                    Edit(() => l.Tint = Vector4.One);
            }
        }
        else
        {
            SliderEdit(T("Strength", "Intensidad"), l.Strength, 0f, 2f, "%.2f", v => l.Strength = v);
            var gl = l.OpenGlNormal;
            if (ImGui.Checkbox(T("OpenGL normal map (green up)", "Normal map OpenGL (verde arriba)"), ref gl))
                Edit(() => l.OpenGlNormal = gl);
            Tooltip(T("Turn this on if bumps look like dents (Blender and many sites make OpenGL normal maps).",
                      "Actívalo si los bultos parecen hundidos (Blender y muchas webs hacen normal maps OpenGL)."));
        }

        var mirror = l.Mirror;
        if (ImGui.Checkbox(T("Mirror", "Espejo"), ref mirror))
            Edit(() => l.Mirror = mirror);
        Tooltip(T("Flips the picture left to right.", "Voltea la imagen de izquierda a derecha."));
        Spot("left.properties", propsStart);

        DrawAdjust(l);
        DrawTools(l);

        var placementStart = ImGui.GetCursorScreenPos();
        DrawPlacement(l, w);
        Spot("left.placement", placementStart);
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
            // A layer covering much of the texture is an overlay made for its layout: as a sticker every part of it
            // would land on one spot. Ask first.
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
            Ui.Hint(T("Drag it over the body in the 3D view · Ctrl+wheel: size · Alt+wheel: turn",
                      "Arrástrala por el cuerpo en la vista 3D · Ctrl+rueda: tamaño · Alt+rueda: giro"));
            var cm = l.WorldSize * 100f;
            ImGui.SetNextItemWidth(w);
            if (ImGui.DragFloat2(T("Size (cm)", "Tamaño (cm)"), ref cm, 0.1f, 0.5f, 200f, "%.1f"))
                l.WorldSize = Vector2.Max(cm / 100f, new Vector2(0.005f));
            TrackEdit();
            RotationSlider(l, w);
            var wrap = l.Wrap;
            if (ImGui.Checkbox(T("Wrap around", "Envolver"), ref wrap))
                Edit(() => l.Wrap = wrap);
            Tooltip(T("Rolls the picture around the arm, leg or waist under it like a band, so it carries on round the back instead of fading at the sides. A picture wider than the limb's girth is cut where its ends meet.",
                      "Enrolla la imagen alrededor del brazo, la pierna o la cintura que tiene debajo, como una banda, para que siga por detrás en vez de desvanecerse por los lados. Si la imagen es más ancha que el contorno, se corta donde se juntan sus extremos."));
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

        if (Ws.Scan is { } scan && scan.Groups.Count > 1)
        {
            var gi = Math.Max(0, scan.Groups.FindIndex(g => g.Key == l.GroupKey));
            var labels = scan.Groups.Select(GroupLabel).ToArray();
            ImGui.SetNextItemWidth(w);
            if (ImGui.Combo(T("Skin", "Piel"), ref gi, labels, labels.Length))
                Edit(() => l.GroupKey = scan.Groups[gi].Key);
        }
        Ui.Hint(T("Drag it on the texture · corners: size · circle: turn · arrows: nudge",
                  "Arrástrala sobre la textura · esquinas: tamaño · círculo: giro · flechas: mover un poco"));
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
            });
    }

    private void RotationSlider(Layer l, float w)
    {
        var deg = l.Rotation * 180f / MathF.PI;
        ImGui.SetNextItemWidth(w);
        if (ImGui.SliderFloat(T("Rotation", "Rotación"), ref deg, -180f, 180f, "%.0f°"))
            l.Rotation = deg * MathF.PI / 180f;
        TrackEdit();
    }

    /// <summary>Flat ↔ on the body, keeping the layer where it is (its centre must be on the body).</summary>
    private void SwitchPlacement(Layer l, PlacementMode mode)
    {
        if (Ws.Scan is not { } scan)
            return;
        // Worked out on a copy: when it can't be done the layer stays as it was and no undo step is left behind.
        var copy = l.Snapshot();
        bool ok;
        string? group = null;
        if (mode == PlacementMode.Projected)
            ok = Ws.Group(l.GroupKey) is { } g && Placement.ToProjected(copy, g.Surfaces, Vector3.UnitY);
        else
        {
            // The skin with the vertex nearest to the layer's centre.
            var best = scan.Groups.OrderBy(g => g.Surfaces.SelectMany(s => s.Positions).Select(p => Vector3.DistanceSquared(p, l.Origin)).DefaultIfEmpty(float.MaxValue).Min()).FirstOrDefault();
            ok = best != null && Placement.ToUv(copy, best.Surfaces, best.Key);
            group = best?.Key;
        }
        if (!ok)
        {
            Plugin.Notify(T("Move the layer over the body first.", "Mueve antes la capa encima del cuerpo."), true);
            return;
        }
        Remember();
        var index = Cfg.Layers.IndexOf(l);
        if (index >= 0)
            Cfg.Layers[index] = copy;
        if (group != null)
            selectedGroup = group;
        view = mode == PlacementMode.Projected ? View.Body : View.Texture;
        Ws.Save();
    }

    /// <summary>A slider whose drag is one undo step, painted again when it is released.</summary>
    private void SliderEdit(string label, float value, float min, float max, string format, Action<float> set)
    {
        ImGui.SetNextItemWidth(S(200));
        if (ImGui.SliderFloat(label, ref value, min, max, format))
            set(value);
        TrackEdit();
    }

    /// <summary>For the item just drawn: remember the state when editing starts, repaint while it changes, save at the end.</summary>
    private void TrackEdit()
    {
        if (ImGui.IsItemActivated())
            Remember();
        if (ImGui.IsItemEdited())
            Ws.MarkDirty();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ws.Save();
    }

    private void Edit(Action change)
    {
        Remember();
        change();
        Ws.Save();
    }

    private void DeleteLayer(Layer l)
    {
        Remember();
        Cfg.Layers.Remove(l);
        if (selectedLayer == l.Id)
            selectedLayer = null;
        Ws.Save();
    }

    /// <summary>A copy just above, a little to the side so both can be seen.</summary>
    private void DuplicateLayer(Layer l)
    {
        Remember();
        var copy = l.Clone();
        copy.Name = l.Name.Length > 0 ? l.Name + T(" copy", " copia") : l.Name;
        if (l.Mode == PlacementMode.Uv)
            copy.Center += new Vector2(0.03f, 0.03f);
        else
        {
            var c = Projection.WorldCorners(l);
            copy.Origin += (c[1] - c[0]) * 0.25f;
        }
        Cfg.Layers.Insert(Cfg.Layers.IndexOf(l) + 1, copy);
        selectedLayer = copy.Id;
        Ws.Save();
    }

    private string PictureFilter(LayerKind kind) =>
        (kind == LayerKind.Color ? T("Pictures", "Imágenes") : T("Normal maps", "Normal maps")) + "{" + string.Join(',', ImageLoader.Extensions) + "}";

    private string StartFolder =>
        Directory.Exists(Cfg.LastImageFolder) ? Cfg.LastImageFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    private void AddLayer(LayerKind kind)
    {
        var group = CurrentGroup;
        if (group == null)
            return;
        fileDialog.OpenFileDialog(kind == LayerKind.Color ? T("Add a picture", "Añadir una imagen") : T("Add a normal map", "Añadir un normal map"),
                                  PictureFilter(kind), (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            Remember();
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
                    // Several pictures at once: side by side instead of one on top of the other.
                    Center = ViewCenter() + new Vector2(0.04f * offset, 0.04f * offset),
                    Size = Vector2.Zero, // set from the picture's proportions once it is loaded
                };
                if (view == View.Body)
                    PlaceOnBody(layer);
                Cfg.Layers.Add(layer);
                selectedLayer = layer.Id;
                _ = Ws.LoadImage(layer);
                offset++;
            }
            tool = Tool.Move;
            Ws.Save();
        }, 8, StartFolder, true);
    }

    private void ChangePicture(Layer l)
    {
        fileDialog.OpenFileDialog(T("Change the picture", "Cambiar la imagen"), PictureFilter(l.Kind), (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            Remember();
            l.ImagePath = files[0];
            l.Image = null;
            l.ImageError = null;
            // What was erased belonged to the old picture.
            l.Mask = null;
            _ = Ws.LoadImage(l);
            Ws.Save();
        }, 1, StartFolder, true);
    }

    /// <summary>New layers get their size once their picture is loaded: a quarter of the texture wide, its own proportions.</summary>
    private void FitNewLayers()
    {
        var changed = false;
        foreach (var l in Cfg.Layers.Where(l => l.Image != null))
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
            Ws.Save();
    }

    private void FitAspect(Layer l, float width)
    {
        if (l.Image == null)
            return;
        var tex = Ws.Group(l.GroupKey)?.Diffuse?.Image ?? Ws.Group(l.GroupKey)?.Normal?.Image;
        var texAspect = tex != null ? tex.Width / (float)tex.Height : 1f;
        l.Size = new Vector2(width, width * l.Image.Height / l.Image.Width * texAspect);
    }
}
