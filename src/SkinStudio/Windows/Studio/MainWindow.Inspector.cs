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

/// <summary>
/// Everything about the selected layer or group, in one tab for each question: how it looks, how its picture is adjusted,
/// where it goes and how the brush paints on it. The brush's tab and the tool over the view go together.
/// </summary>
internal sealed partial class MainWindow
{
    private enum InspectorTab { Text, Look, Adjust, Placement, Brush }

    private const string InspectorMenu = "##inspectorMenu";
    private InspectorTab inspectorTab = InspectorTab.Look, tabBeforeBrush = InspectorTab.Look;
    private readonly HashSet<string> openFolds = new();

    private void SetTool(Tool t)
    {
        tool = t;
        if (t != Tool.Move)
            ShowTab(InspectorTab.Brush);
        else if (inspectorTab == InspectorTab.Brush)
            inspectorTab = tabBeforeBrush;
    }

    private void ShowTab(InspectorTab tab)
    {
        if (tab == InspectorTab.Brush && inspectorTab != InspectorTab.Brush)
            tabBeforeBrush = inspectorTab;
        inspectorTab = tab;
    }

    /// <summary>Opens the tab a step of the tour talks about.</summary>
    private void ShowInspector(string? anchor)
    {
        switch (anchor)
        {
            case "inspector.look":
                ShowTab(InspectorTab.Look);
                break;
            case "inspector.adjust":
                ShowTab(InspectorTab.Adjust);
                break;
            case "inspector.placement":
                ShowTab(InspectorTab.Placement);
                break;
            case "inspector.brush":
                ShowTab(InspectorTab.Brush);
                break;
        }
    }

    private void DrawInspector()
    {
        if (SelectedGroupMembers() is { } group)
            DrawGroupInspector(group);
        else if (Ed.Selected is { } l)
            DrawLayerInspector(l);
        else
            DrawNothingSelected();
    }

    private void DrawNothingSelected()
    {
        Ui.Section(T("Properties", "Propiedades"), FontAwesomeIcon.SlidersH, true);
        Ui.Hint(Ws.Scan == null
            ? T("Read your body to start. The settings of the layer you select will be here.", "Lee tu cuerpo para empezar. Aquí estarán los ajustes de la capa que selecciones.")
            : Layers.Count == 0
                ? T("Add a layer: its settings will be here.", "Añade una capa: sus ajustes estarán aquí.")
                : T("Select a layer in the list to change it here.", "Selecciona una capa de la lista para cambiarla aquí."));
    }

    private void DrawLayerInspector(Layer l)
    {
        using var id = ImRaii.PushId("layer" + l.Id);
        InspectorHeader(IconOf(l), KindColor(l.Kind), l.Name, v => l.Name = v, LayerSummary(l), () => LayerMenuItems(l));
        DrawLayerProblems(l);
        if (!l.Restores)
            DrawSavedLooks(new[] { l });
        if (l.Kind == LayerKind.Material)
        {
            DrawMaterialProperties(l);
            return;
        }
        var tabs = new List<InspectorTab>();
        if (l.Text != null)
            tabs.Add(InspectorTab.Text);
        tabs.Add(InspectorTab.Look);
        if (!l.Fixed || l.Painted && l.Kind == LayerKind.Color)
            tabs.Add(InspectorTab.Adjust);
        if (!l.Restores)
            tabs.Add(InspectorTab.Placement);
        tabs.Add(InspectorTab.Brush);
        switch (InspectorTabs(tabs, l))
        {
            case InspectorTab.Text:
                DrawText(l);
                break;
            case InspectorTab.Look when l.Restores:
                DrawCleanSkinLook(new[] { l });
                break;
            case InspectorTab.Look:
                DrawLook(l);
                break;
            case InspectorTab.Adjust:
                DrawAdjust(l);
                break;
            case InspectorTab.Placement:
                DrawPlacement(l);
                break;
            default:
                DrawBrush(l);
                break;
        }
    }

    private void DrawGroupInspector(List<Layer> members)
    {
        var key = LayerGroups.KeyOf(members[0]);
        using var id = ImRaii.PushId("group" + key);
        var together = LayerGroups.PaintedTogether(members);
        InspectorHeader(together ? FontAwesomeIcon.LayerGroup : FontAwesomeIcon.Folder, together ? Ui.Relief : Ui.Accent, LayerGroups.NameOf(members),
                        v => LayerGroups.Rename(members, v),
                        together ? TF("Group of {0} layers painted together", "Grupo de {0} capas pintadas a la vez", members.Count) : TF("Group of {0} layers", "Grupo de {0} capas", members.Count),
                        () => GroupMenuItems(members));
        var clean = members.All(l => l.Restores);
        if (!members.Any(l => l.Restores))
            DrawSavedLooks(members);
        var primary = Primary(members);
        var tabs = new List<InspectorTab> { InspectorTab.Look };
        if (primary.NeedsPicture && together && !primary.Restores)
            tabs.Add(InspectorTab.Placement);
        if (primary.NeedsPicture)
            tabs.Add(InspectorTab.Brush);
        switch (tabs.Count == 1 ? InspectorTab.Look : InspectorTabs(tabs, primary))
        {
            case InspectorTab.Placement:
                DrawPlacement(primary);
                break;
            case InspectorTab.Brush:
                DrawBrush(primary);
                break;
            case InspectorTab.Look when clean:
                DrawCleanSkinLook(members);
                break;
            default:
                DrawGroupLook(members, together);
                break;
        }
    }

    /// <summary>What the layer or group is, its name to change and the menu with all that can be done with it.</summary>
    private void InspectorHeader(FontAwesomeIcon icon, Vector4 colour, string name, Action<string> rename, string summary, Action menuItems)
    {
        ImGui.AlignTextToFramePadding();
        Ui.Icon(icon, colour);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-Ui.IconButtonWidth(FontAwesomeIcon.EllipsisH) - ImGui.GetStyle().ItemSpacing.X);
        if (ImGui.InputTextWithHint("##name", T("Name", "Nombre"), ref name, 80))
            rename(name);
        if (ImGui.IsItemActivated())
            Ed.Begin();
        if (ImGui.IsItemDeactivatedAfterEdit())
            Ed.End();
        Tooltip(T("Name: click to change it.", "Nombre: haz clic para cambiarlo."));
        ImGui.SameLine();
        if (Ui.GhostButton("more", FontAwesomeIcon.EllipsisH, T("Everything that can be done with it: hide, copy, duplicate, export, delete…",
                                                                "Todo lo que se puede hacer con ella: ocultar, copiar, duplicar, exportar, borrar…")))
        {
            Ui.MenuUnderLastItem();
            ImGui.OpenPopup(InspectorMenu);
        }
        using (var menu = Ui.Menu(InspectorMenu))
            if (menu)
                menuItems();
        ImGui.TextColored(Muted, Fit(summary, ImGui.GetContentRegionAvail().X));
        ImGui.Dummy(Ui.S(0, 1));
    }

    private string LayerSummary(Layer l)
    {
        var kind = l.Text != null ? T("Text", "Texto") : l.Kind == LayerKind.Material ? T("Skin material", "Material de la piel") : l.Restores ? T("Clean skin, to erase from yours", "Piel limpia, para borrar de la tuya") : l.Painted
            ? l.Kind switch
            {
                LayerKind.Color => T("Colour painted by hand", "Color pintado a mano"),
                LayerKind.Normal => T("Relief painted by hand", "Relieve pintado a mano"),
                _ => T("Shine painted by hand", "Brillo pintado a mano"),
            }
            : l.Kind switch
            {
                LayerKind.Color => T("Colour from a picture", "Color de una imagen"),
                LayerKind.Normal => T("Relief from a picture", "Relieve de una imagen"),
                _ => T("Shine from a picture", "Brillo de una imagen"),
            };
        var place = l.Kind == LayerKind.Material || l.Painted || l.Restores ? string.Empty
            : l.Mode == PlacementMode.Projected ? T("on the body", "en el cuerpo")
            : l.Tiled ? T("repeated over the body", "repetida por el cuerpo") : T("on the texture", "en la textura");
        return (place.Length > 0 ? kind + " · " + place : kind) + (l.Visible ? string.Empty : " · " + T("hidden", "oculta"));
    }

    private InspectorTab InspectorTabs(List<InspectorTab> tabs, Layer l)
    {
        var adjusted = Adjusted(l);
        var index = Math.Max(0, tabs.IndexOf(inspectorTab));
        if (Ui.Tabs("tabs", tabs.Select(t => t switch
            {
                InspectorTab.Text => (T("Text", "Texto"), T("What it says, its font, its colours and its effects.", "Lo que dice, su fuente, sus colores y sus efectos."), false),
                InspectorTab.Look => (T("Look", "Aspecto"), T("What it paints and how: opacity, colour, blend, relief, light.", "Qué pinta y cómo: opacidad, color, fusión, relieve, luz."), false),
                InspectorTab.Adjust => (T("Adjust", "Ajustes"), T("Corrects the picture without changing its file: colours, fades, background, aged ink.",
                                                                  "Corrige la imagen sin cambiar su archivo: colores, desvanecidos, fondo, tinta envejecida."), adjusted),
                InspectorTab.Placement => (T("Placement", "Colocación"), T("Where it goes: move, turn, resize and bend it, on the texture or on the body.",
                                                                           "Dónde va: moverla, girarla, cambiar su tamaño y doblarla, en la textura o en el cuerpo."), false),
                _ => (T("Brush", "Pincel"), T("How the brush and the eraser paint on it.", "Cómo pintan en ella el pincel y el borrador."), !l.Painted && !l.Restores && l.Mask is { IsFull: false }),
            }).ToArray(), ref index))
        {
            // The brush's settings are for a brush in hand.
            if (tabs[index] == InspectorTab.Brush && tool == Tool.Move)
                SetTool(l.Painted || l.Restores ? Tool.Brush : Tool.Erase);
            else
                ShowTab(tabs[index]);
        }
        return tabs[Math.Clamp(index, 0, tabs.Count - 1)];
    }

    /// <summary>What keeps the layer from being painted, whichever tab is open.</summary>
    private void DrawLayerProblems(Layer l)
    {
        if (l.Text != null)
            DrawTextProblems(l);
        if (l.ImageError != null)
            Ui.Callout(FontAwesomeIcon.TimesCircle, Ui.Danger, T("The picture can't be opened", "La imagen no se puede abrir"), () =>
            {
                ImGui.TextWrapped(l.ImageError + "\n" + l.ImagePath);
                if (ImGui.SmallButton(T("Choose it again…", "Elegirla de nuevo…")))
                    ChangePicture(l);
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Try again", "Reintentar")))
                    _ = Ws.Pictures.Reload(l);
            });
        else if (!DrawOtherBody(l) && Ws.Painter.OffSkin.Contains(l.Id))
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, null,
                       l.Mode == PlacementMode.Uv
                           ? T("This layer is not on the body: move it over a tinted part of the texture.", "Esta capa no está sobre el cuerpo: muévela encima de una zona coloreada de la textura.")
                           : T("This layer is not on the body: drag it onto the skin in the 3D view.", "Esta capa no está sobre el cuerpo: arrástrala sobre la piel en la vista 3D."));
    }

    private void DrawLook(Layer l)
    {
        var start = ImGui.GetCursorScreenPos();
        if (!l.Painted && l.PatternId.Length == 0)
        {
            if (l.Text == null)
                DrawPictureRow(l);
            var kind = (int)l.Kind;
            if (Choice(T("Paints", "Pinta"), "kind", new (FontAwesomeIcon?, string, string?)[]
                {
                    (null, T("Colour", "Color"), T("Paints the skin's colour texture (a picture).", "Pinta la textura de color de la piel (una imagen).")),
                    (null, T("Relief", "Relieve"), T("Paints the skin's normal map (relief and shading).", "Pinta el normal map de la piel (relieve y sombreado).")),
                    (null, T("Shine", "Brillo"), T("Paints one channel of the skin's mask texture (usually shine).", "Pinta un canal de la textura de máscara de la piel (normalmente el brillo).")),
                }, ref kind))
                Edit(() =>
                {
                    l.Kind = (LayerKind)kind;
                    // The letters are drawn in white, as high as they get.
                    if (l.Text != null)
                        l.FromHeight = l.Kind == LayerKind.Normal;
                });
        }
        SliderEdit(T("Opacity", "Opacidad"), l.Opacity, 0f, 1f, "%.2f", v => l.Opacity = v);
        switch (l.Kind)
        {
            case LayerKind.Color:
                DrawColourLook(l);
                break;
            case LayerKind.Normal:
                DrawReliefLook(l);
                break;
            default:
                DrawShineLook(l);
                break;
        }
        Spot("inspector.look", start);
    }

    private void DrawPictureRow(Layer l)
    {
        var buttons = Ui.IconButtonWidth(FontAwesomeIcon.FolderOpen) + Ui.IconButtonWidth(FontAwesomeIcon.Sync) + S(2);
        var file = Path.GetFileName(l.ImagePath);
        ImGui.BeginGroup();
        var column = MathF.Floor(ImGui.GetContentRegionAvail().X * 0.42f);
        var x = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(T("Picture", "Imagen"));
        LineAt(x + column);
        ImGui.TextColored(Muted, file.Length > 0 ? Fit(file, ImGui.GetContentRegionAvail().X - buttons - S(8)) : "–");
        ImGui.EndGroup();
        Tooltip(l.ImagePath);
        Ui.AlignRight(buttons);
        if (Ui.GhostButton("pic", FontAwesomeIcon.FolderOpen, T("Change the picture", "Cambiar la imagen")))
            ChangePicture(l);
        ImGui.SameLine(0, S(2));
        if (Ui.GhostButton("reload", FontAwesomeIcon.Sync, T("Open the picture again (after editing it in another program)", "Volver a abrir la imagen (tras editarla en otro programa)")))
            _ = Ws.Pictures.Reload(l);
    }

    private void DrawColourLook(Layer l)
    {
        var blend = (int)l.Blend;
        var blends = new[] { T("Normal", "Normal"), T("Multiply", "Multiplicar"), T("Screen", "Trama"), T("Overlay", "Superponer") };
        if (ImGui.Combo(Field(T("Blend", "Fusión")), ref blend, blends, blends.Length))
            Edit(() => l.Blend = (BlendMode)blend);
        Tooltip(T("Multiply darkens like ink and keeps the skin's shading; Normal paints the picture as it is; Screen lightens; Overlay adds contrast.",
                  "Multiplicar oscurece como la tinta y conserva el sombreado de la piel; Normal pinta la imagen tal cual; Trama aclara; Superponer da contraste."));

        Ui.Section(T("Colour", "Color"), FontAwesomeIcon.Palette);
        var mode = (int)l.TintMode;
        if (Ui.Segmented("tintMode", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Its own colours", "Sus colores"),
                 T("The layer keeps its own colours; the tint multiplies them (white takes it fully, black doesn't change).",
                   "La capa conserva sus colores; el tinte los multiplica (el blanco lo toma entero, el negro no cambia).")),
                (null, T("One colour", "Un color"),
                 T("Recolours the whole layer with the tint, keeping only its shape: pure black, pure red, any colour, whatever it was painted or drawn in.",
                   "Recolorea toda la capa con el tinte y solo conserva su forma: negro puro, rojo puro, cualquier color, lo hayas pintado o dibujado como sea.")),
            }, ref mode, fill: true))
            Edit(() =>
            {
                l.TintMode = (TintMode)mode;
                if (l.TintMode == TintMode.Replace && l.Tint == Vector4.One)
                    l.Tint = Cfg.BrushColor with { W = 1f };
            });
        var reset = l.Tint != Vector4.One || l.TintMode != TintMode.Multiply;
        var tint = l.Tint;
        if (ImGui.ColorEdit4(Field(T("Tint", "Tinte"), reset ? Ui.IconButtonWidth(FontAwesomeIcon.Times) + S(4) : 0), ref tint, ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.DisplayHex))
            l.Tint = tint;
        TrackEdit();
        Tooltip(l.TintMode == TintMode.Replace
            ? T("The colour the whole layer is painted in.", "El color con el que se pinta toda la capa.")
            : T("Multiplies the layer's colours: it colours white and light parts; dark parts stay dark. For any colour (black too), choose “One colour”.",
                "Multiplica los colores de la capa: colorea lo blanco y lo claro; lo oscuro sigue oscuro. Para cualquier color (también negro), elige “Un color”."));
        if (reset)
        {
            ImGui.SameLine(0, S(4));
            if (Ui.GhostButton("tintReset", FontAwesomeIcon.Times, T("No tint", "Sin tinte")))
                Edit(() =>
                {
                    l.Tint = Vector4.One;
                    l.TintMode = TintMode.Multiply;
                });
        }
        SliderEdit(T("Solidity", "Solidez"), l.Solidity, 1f, 8f, "%.1f", v => l.Solidity = v);
        Tooltip(T("Makes faint and soft parts solid: 1 as painted, higher turns a see-through stroke into full colour (what is clear stays clear).",
                  "Vuelve sólidas las partes tenues y suaves: 1 como se pintó, más alto convierte un trazo transparente en color pleno (lo transparente sigue transparente)."));

        Ui.Section(T("Effects", "Efectos"), FontAwesomeIcon.Magic);
        DrawInkRelief(l);
        DrawGlow(l);
        DrawGuideOption(l);
    }

    private void DrawReliefLook(Layer l)
    {
        SliderEdit(T("Relief depth", "Profundidad del relieve"), l.Strength, 0f, 2f, "%.2f", v => l.Strength = v);
        Tooltip(T("How raised (or sunk) the relief is: 0 flat, 1 as painted, 2 twice as deep.",
                  "Cuánto sobresale (o se hunde) el relieve: 0 plano, 1 como se pintó, 2 el doble."));
        if (l.Painted || l.Text != null)
            return;
        Ui.Section(T("Type of picture", "Tipo de imagen"), FontAwesomeIcon.Mountain);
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

    private void DrawShineLook(Layer l)
    {
        Ui.Section(T("Shine", "Brillo"), FontAwesomeIcon.Sun);
        var paint = (int)l.Paint;
        if (Ui.Segmented("paint", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Sun, T("One channel", "Un canal"), T("Paints one channel of the mask towards the picture's lightness.", "Pinta un canal de la máscara según lo claro de la imagen.")),
                (FontAwesomeIcon.Tint, T("Wet skin", "Piel mojada"), T("Paints the look of wet skin (shine up, roughness down) where the picture is light.",
                                                                      "Pinta el aspecto de piel mojada (más brillo, menos rugosidad) donde la imagen es clara.")),
            }, ref paint, fill: true))
            Edit(() => l.Paint = (MaskPaint)paint);
        if (l.Paint == MaskPaint.Wet)
        {
            SliderEdit(T("Gloss", "Brillo de espejo"), l.WetGloss, 0f, 1f, "%.2f", v => l.WetGloss = Math.Clamp(v, 0f, 1f));
            Tooltip(T("How glossy the wet parts are: 0.5 is the gloss of the mod [SB] Wet Skin, 1 that of Drenched (a mirror).",
                      "Cuánto brillan las partes mojadas: 0,5 es el brillo del mod [SB] Wet Skin, 1 el de Drenched (un espejo)."));
            SliderEdit(T("Darken", "Oscurecer"), l.WetDarken, 0f, 1f, "%.2f", v => l.WetDarken = Math.Clamp(v, 0f, 1f));
            Tooltip(T("How much darker the wet parts get, as wet skin looks: 1 is what Drenched does, 0 leaves the colour as it was. On TBSE this is most of what makes skin look wet; over the whole body it can look too dark.",
                      "Cuánto se oscurecen las partes mojadas, como se ve la piel mojada: 1 es lo que hace Drenched y 0 deja el color como estaba. En TBSE es casi todo lo que hace que la piel se vea mojada; en todo el cuerpo puede quedar demasiado oscuro."));
            if (!l.Painted)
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
            if (Choice(T("Channel", "Canal"), "channel", Enum.GetValues<MaskChannel>().Select(c => ((FontAwesomeIcon?)null, ChannelName(c), (string?)null)).ToArray(), ref channel))
                Edit(() => l.Channel = (MaskChannel)channel);
            Ui.Hint(T("What each channel does depends on the skin shader. The red one is usually the shine: try it and watch your character.",
                      "Lo que hace cada canal depende del shader de la piel. El rojo suele ser el brillo: pruébalo y mira a tu personaje."));
        }
        var invert = l.InvertMask;
        if (ImGui.Checkbox(T("Invert", "Invertir"), ref invert))
            Edit(() => l.InvertMask = invert);
        Tooltip(T("The picture's white paints low values and its black high ones.", "El blanco de la imagen pinta valores bajos y el negro, altos."));
    }

    private static string ModFolderOf(string source)
    {
        var parts = source.Split('\\', '/');
        var i = Array.FindIndex(parts, p => p.Contains("drench", StringComparison.OrdinalIgnoreCase) || p.Contains("wet", StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? parts[i] : Path.GetFileName(source);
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

        using var indent = ImRaii.PushIndent(S(16));
        var from = (int)l.ReliefFrom;
        if (Ui.Segmented("reliefFrom", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Edges", "Bordes"), T("The outline of the ink is raised; its flat inside keeps the skin's relief. For tattoos.",
                                               "Se levanta el contorno de la tinta; su interior plano conserva el relieve de la piel. Para tatuajes.")),
                (null, T("Whole picture", "Toda la imagen"), T("Every line and shade of the picture becomes relief by its darkness. For detailed pictures: linework, stitching, skin texture.",
                                                              "Cada línea y sombra de la imagen se vuelve relieve según lo oscura que es. Para imágenes con detalle: trazos finos, costuras, textura de la piel.")),
            }, ref from, fill: true))
            Edit(() => l.ReliefFrom = (ReliefSource)from);
        var sinks = l.ReliefSinks;
        if (ImGui.Checkbox(l.ReliefFrom == ReliefSource.Detail ? T("Shadow depth (dark parts sink)", "Profundidad de sombra (lo oscuro se hunde)")
                                                               : T("Sunk instead of raised", "Hundido en vez de en relieve"), ref sinks))
            Edit(() => l.ReliefSinks = sinks);
        Tooltip(T("On: the relief goes into the skin, like an engraved line. Off: it comes out of the skin.",
                  "Activado: el relieve entra en la piel, como una línea grabada. Desactivado: sale de la piel."));
        SliderEdit(T("Relief height", "Altura del relieve"), l.InkRelief, Layer.InkReliefMin, Layer.InkReliefMax, "%.2f", v => l.InkRelief = v,
                   ImGuiSliderFlags.Logarithmic);
        Tooltip(T("Low: barely felt, like a healed tattoo. High: deep and sharply embossed. See it in the Relief view.",
                  "Bajo: apenas se nota, como un tatuaje curado. Alto: profundo y muy marcado. Míralo en la vista Relieve."));
    }

    /// <summary>A part of a tab that starts folded: for what is seldom needed.</summary>
    private bool Fold(string key, FontAwesomeIcon icon, string title, bool mark = false, string? tooltip = null)
    {
        var open = openFolds.Contains(key);
        if (Ui.Fold(icon, title, open, mark, tooltip))
        {
            if (!openFolds.Remove(key))
                openFolds.Add(key);
        }
        return open;
    }

    /// <summary>A name with a few options at its right, or under it when they don't fit.</summary>
    private static bool Choice(string label, string id, (FontAwesomeIcon? Icon, string Label, string? Tip)[] items, ref int selected)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var column = MathF.Floor(width * 0.40f);
        var x = ImGui.GetCursorPosX();
        var need = Ui.SegmentedWidth(items);
        var name = ImGui.CalcTextSize(label).X + S(6);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (Math.Max(name, column) + need <= width)
            LineAt(x + Math.Max(name, column));
        else if (name + need <= width)
            LineAt(x + width - need);
        return Ui.Segmented(id, items, ref selected, need > width, fill: true);
    }

    /// <summary>The name and the slider are one item, so the help shows over both.</summary>
    private void SliderEdit(string label, float value, float min, float max, string format, Action<float> set, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        ImGui.BeginGroup();
        if (Ui.Slider(Field(label), ref value, min, max, format, flags))
            set(value);
        TrackEdit();
        ImGui.EndGroup();
    }

    /// <summary>A slider for something of the brush, which is kept in the settings and is not a change to the project.</summary>
    private void BrushSlider(string label, string help, float value, float min, float max, string format, Action<float> set, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        ImGui.BeginGroup();
        if (Ui.Slider(Field(label), ref value, min, max, format, flags))
            set(value);
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        ImGui.EndGroup();
        Tooltip(help);
    }
}
