using DalamudPlugins.Shared.Theme;
using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>The two rows over the view: what is seen, and the tool in hand.</summary>
internal sealed partial class MainWindow
{
    private const string ViewMenu = "##viewOptions";

    private bool barNarrow;

    private string BarName(string name) => barNarrow ? string.Empty : name;

    private void DrawViewBar()
    {
        var start = ImGui.GetCursorScreenPos();
        // In a narrow window the tools and the views are icons, with their name in the help, so the bar stays in two rows.
        barNarrow = ImGui.GetContentRegionAvail().X < S(470);
        var v = (int)view;
        if (Ui.Segmented("view", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Image, BarName(T("Texture", "Textura")), T("The skin texture with its UV layout: place layers flat on it (Tab switches).",
                                                                   "La textura de la piel con su mapa UV: coloca capas planas sobre ella (Tab cambia).")),
                (FontAwesomeIcon.Cube, BarName(T("Body (3D)", "Cuerpo (3D)")), T("Your body in 3D: click on it to place layers like stickers, and see the result from every side (Tab switches).",
                                                                       "Tu cuerpo en 3D: haz clic en él para poner capas como calcomanías y ver el resultado desde todos los lados (Tab cambia).")),
            }, ref v))
            view = (View)v;
        if (!inFaceEditor)
            Tut.AnchorRect("view.tabs", start, ImGui.GetItemRectMax());
        if (view == View.Texture)
            DrawTextureKinds();
        else
            DrawBodyParts();

        var before = T("Before", "Antes");
        var show = T("Show", "Mostrar");
        var need = Ui.ButtonWidth(FontAwesomeIcon.History, before) + ImGui.GetStyle().ItemSpacing.X + Ui.MenuButtonWidth(FontAwesomeIcon.Eye, show);
        // Without room next to the rest they are icons, still in the same line.
        if (ImGui.GetItemRectMax().X + S(4) + need > ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X)
        {
            before = show = string.Empty;
            need = Ui.ButtonWidth(FontAwesomeIcon.History, before) + ImGui.GetStyle().ItemSpacing.X + Ui.MenuButtonWidth(FontAwesomeIcon.Eye, show);
        }
        Ui.AlignRight(need);
        using (ImRaii.Disabled(Ws.Scan == null || Layers.Count == 0))
            using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
                Ui.Button(FontAwesomeIcon.History, before.Length > 0 ? before : "##before");
        showBefore = ImGui.IsItemActive();
        Tooltip(T("Hold it down to see your skin as it was, without your layers.", "Mantenlo pulsado para ver tu piel como estaba, sin tus capas."));
        ImGui.SameLine();
        if (Ui.MenuButton("viewMenu", FontAwesomeIcon.Eye, show, T("What the view shows: grid, body parts, hair, colours, snapping.", "Lo que muestra la vista: malla, partes, pelo, colores, ajuste automático."), quiet: true))
            ImGui.OpenPopup(ViewMenu);
        DrawViewMenu();

        start = ImGui.GetCursorScreenPos();
        DrawToolBar();
        if (!inFaceEditor)
            Tut.AnchorRect("view.tools", start, ImGui.GetItemRectMax());
    }

    private void DrawTextureKinds()
    {
        var kinds = new (FontAwesomeIcon?, string, string?)[]
        {
            (null, T("Colour", "Color"), T("Show the skin's colour texture (where pictures are painted).", "Muestra la textura de color de la piel (donde se pintan las imágenes).")),
            (null, T("Relief", "Relieve"), T("Show the skin's normal map (where relief layers are painted).", "Muestra el normal map de la piel (donde se pintan las capas de relieve).")),
            (null, T("Shine", "Brillo"), T("Show one channel of the skin's mask texture in grey (where shine layers are painted): the selected shine layer's channel, else red.",
                                           "Muestra en gris un canal de la textura de máscara de la piel (donde se pintan las capas de brillo): el de la capa de brillo seleccionada o, si no, el rojo.")),
        };
        Ui.Flow(Ui.SegmentedWidth(kinds), S(barNarrow ? 6 : 14));
        var start = ImGui.GetCursorScreenPos();
        var k = (int)viewKind;
        if (Ui.Segmented("kind", kinds, ref k, quiet: true))
            viewKind = (LayerKind)k;
        if (Ws.Scan != null && !inFaceEditor)
            Tut.AnchorRect("view.kind", start, ImGui.GetItemRectMax());
    }

    private void DrawBodyParts()
    {
        if (Ws.Scan?.Face == null || inFaceEditor)
            return;
        var parts = new (FontAwesomeIcon?, string, string?)[]
        {
            (null, T("Whole", "Entero"), T("Your whole character.", "Tu personaje entero.")),
            (null, T("Body", "Cuerpo"), T("The body without the head: paint the neck and chest without the chin or hair in the way.",
                                          "El cuerpo sin la cabeza: pinta el cuello y el pecho sin la barbilla ni el pelo en medio.")),
            (null, T("Head", "Cabeza"), T("The head alone, close up: paint the face without the body in the way.",
                                          "La cabeza sola, de cerca: pinta la cara sin el cuerpo en medio.")),
        };
        Ui.Flow(Ui.SegmentedWidth(parts), S(barNarrow ? 6 : 14));
        var part = Math.Clamp(Cfg.Show3DPart, 0, 2);
        if (Ui.Segmented("look3dPart", parts, ref part, quiet: true))
        {
            Cfg.Show3DPart = part;
            plugin.SaveConfig();
        }
    }

    private void DrawToolBar()
    {
        var l = Ed.Selected;
        var paintable = l is { NeedsPicture: true };
        var painted = l is { Painted: true };
        var choose = T("Choose a layer first.", "Primero elige una capa.");
        var order = new[] { Tool.Move, Tool.Brush, Tool.Erase, Tool.Smudge, Tool.Blur };
        var t = Array.IndexOf(order, tool);
        var tools = new (FontAwesomeIcon? Icon, string Label, string? Tip)[]
        {
            (FontAwesomeIcon.ArrowsAlt, BarName(T("Move", "Mover")), T("Move and place (V)", "Mover y colocar (V)")),
            (FontAwesomeIcon.PaintBrush, BarName(T("Brush", "Pincel")), !paintable ? choose : painted
                ? T("Brush (B): paints on this layer.", "Pincel (B): pinta en esta capa.")
                : l is { Restores: true } ? T("Brush (B): erases the tattoo from your skin where you paint.", "Pincel (B): borra el tatuaje de tu piel donde pintas.")
                : T("Brush (B): brings back what the eraser hid. To paint freely, add a layer to paint by hand (“Add”).",
                    "Pincel (B): recupera lo que ocultó el borrador. Para pintar libremente, añade una capa para pintar a mano (“Añadir”).")),
            (FontAwesomeIcon.Eraser, BarName(T("Eraser", "Borrador")), !paintable ? choose : painted
                ? T("Eraser (E): takes away what you painted.", "Borrador (E): quita lo que pintaste.")
                : l is { Restores: true } ? T("Eraser (E): brings back the skin as it was, tattoo included.", "Borrador (E): devuelve la piel como estaba, con el tatuaje.")
                : T("Eraser (E): hides part of the picture. Nothing is lost: the brush brings it back.",
                    "Borrador (E): oculta parte de la imagen. No se pierde nada: el pincel la recupera.")),
            (FontAwesomeIcon.HandPointUp, BarName(T("Smudge", "Difuminar")), !paintable ? choose : painted
                ? T("Smudge (S): drags and mixes the colours of this layer, like a finger on wet paint.",
                    "Difuminar (S): arrastra y mezcla los colores de esta capa, como un dedo sobre pintura fresca.")
                : OnlyOnPaint),
            (FontAwesomeIcon.Tint, BarName(T("Blur", "Desenfocar")), !paintable ? choose : painted
                ? T("Blur (R): softens the edges and colours of this layer under the brush.",
                    "Desenfocar (R): suaviza los bordes y colores de esta capa bajo el pincel.")
                : OnlyOnPaint),
        };
        // With no room for every name next to the size and the mirror, only the tool in hand keeps its own.
        if (Ui.SegmentedWidth(tools) + S(330) > ImGui.GetContentRegionAvail().X)
            for (var i = 0; i < tools.Length; i++)
                if (i != t)
                    tools[i].Label = string.Empty;
        using (ImRaii.Disabled(!paintable && tool == Tool.Move))
            if (Ui.Segmented("tools", tools, ref t))
                SetTool(order[t]);
        if (tool == Tool.Move)
            return;
        // What the brush needs, at the other end of the row.
        var mirror = barNarrow ? Ui.IconButtonWidth(FontAwesomeIcon.ArrowsAltH) : Ui.ButtonWidth(FontAwesomeIcon.ArrowsAltH, T("Mirror", "Espejo"));
        var size = BarName(T("Size", "Tamaño"));
        var name = barNarrow ? 0 : ImGui.CalcTextSize(size).X + S(8);
        var room = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - ImGui.GetItemRectMax().X - S(14);
        var slider = Math.Min(S(200), Math.Max(S(110), room - name - S(16) - mirror));
        Ui.AlignRight(Math.Min(ImGui.GetContentRegionAvail().X, name + slider + S(16) + mirror));
        ImGui.BeginGroup();
        if (!barNarrow)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Muted, size);
            ImGui.SameLine(0, S(8));
        }
        BrushSizeSlider(slider);
        ImGui.EndGroup();
        Tooltip(T("Brush size", "Tamaño del pincel") + ". " + T("+ and − also change it.", "+ y − también lo cambian."));
        ImGui.SameLine(0, S(16) + slider - ImGui.GetItemRectSize().X + name);
        MirrorStrokeToggle();
    }

    private void BrushSizeSlider(float width)
    {
        var size = Cfg.BrushSize;
        ImGui.SetNextItemWidth(width);
        if (Ui.Slider("##brushSize", ref size, MinBrushSize, 300f, size < 1 ? "%.2f px" : size < 10 ? "%.1f px" : "%.0f px", ImGuiSliderFlags.Logarithmic))
            Cfg.BrushSize = size;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
    }

    private void DrawViewMenu()
    {
        using var menu = Ui.Menu(ViewMenu);
        if (!menu)
            return;
        if (view == View.Body)
        {
            Ui.MenuTitle(T("In the 3D view", "En la vista 3D"));
            DrawLookOptions();
            return;
        }
        Ui.MenuTitle(T("In the texture view", "En la vista de textura"));
        DrawGridOptions();
        if (Cfg.ShowWireframe && CurrentGroup is { } group && group.Slots.Count() > 1)
        {
            ImGui.TextColored(Muted, T("Lines of each part", "Líneas de cada parte"));
            foreach (var slot in group.Slots)
            {
                var shown = !Cfg.HiddenWireSlots.Contains(slot);
                using var colour = ImRaii.PushColor(ImGuiCol.CheckMark, SlotColor(slot));
                if (ImGui.Checkbox(SlotName(slot), ref shown))
                    ToggleSlot(slot);
            }
        }
        ImGui.Separator();
        DrawColourOnTopOptions();
        ImGui.Separator();
        DrawSnapOption();
    }

    private void DrawGridOptions()
    {
        var wire = Cfg.ShowWireframe;
        if (ImGui.Checkbox(T("Grid: the UV layout on the texture (G)", "Malla: el mapa UV sobre la textura (G)"), ref wire))
            ToggleWire();
        using (ImRaii.Disabled(!Cfg.ShowWireframe))
            OpacitySlider(T("Grid strength", "Intensidad de la malla"), Cfg.WireOpacity, v => Cfg.WireOpacity = v);
    }

    private void DrawColourOnTopOptions()
    {
        var on = Cfg.ColourOnTop;
        if (ImGui.Checkbox(T("Colour on top of relief and shine", "Color encima del relieve y del brillo"), ref on))
        {
            Cfg.ColourOnTop = on;
            plugin.SaveConfig();
        }
        Tooltip(T("Show what the colour layers paint on this skin over its relief or shine, to trace it (a tattoo, a photo of a wound, a scar's colour). Only in this window.",
                  "Muestra lo que pintan las capas de color en esta piel encima de su relieve o brillo, para calcarlo (un tatuaje, la foto de una herida, el color de una cicatriz). Solo en esta ventana."));
        using (ImRaii.Disabled(!Cfg.ColourOnTop))
            OpacitySlider(T("Colour strength", "Intensidad del color"), Cfg.ColourOnTopOpacity, v => Cfg.ColourOnTopOpacity = v);
    }

    private void OpacitySlider(string label, float value, Action<float> set)
    {
        using var indent = ImRaii.PushIndent(ImGui.GetFrameHeight() + S(4));
        ImGui.TextColored(Muted, label);
        ImGui.SetNextItemWidth(S(200));
        if (Ui.Slider("##" + label, ref value, 0.1f, 1f, "%.2f"))
            set(value);
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
    }

    private void DrawSnapOption()
    {
        var snap = Cfg.Snap;
        if (ImGui.Checkbox(T("Snap layers into place on the texture", "Ajustar las capas a su sitio en la textura"), ref snap))
        {
            Cfg.Snap = snap;
            plugin.SaveConfig();
        }
        Tooltip(T("While dragging on the flat texture, layers snap to the texture's edges and centre and to other layers. Hold Alt to drag freely.",
                  "Al arrastrar sobre la textura plana, las capas se ajustan a los bordes y al centro de la textura y a otras capas. Mantén Alt para moverlas libremente."));
    }

    private void DrawLookOptions()
    {
        var hair = Cfg.Show3DHair;
        if (ImGui.Checkbox(T("Hair, tail and ears", "Pelo, cola y orejas"), ref hair))
        {
            Cfg.Show3DHair = hair;
            plugin.SaveConfig();
        }
        Tooltip(T("Show your hair, tail and ears (hide them to see and paint the skin under them).",
                  "Muestra tu pelo, cola y orejas (ocúltalos para ver y pintar la piel que tapan)."));
        var colours = Cfg.Show3DColors;
        if (ImGui.Checkbox(T("My character's colours", "Los colores de mi personaje"), ref colours))
        {
            Cfg.Show3DColors = colours;
            plugin.SaveConfig();
        }
        Tooltip(Ws.Scan is { Colors: null }
            ? T("Your character's colours could not be read: read the body again with your character drawn.",
                "No se pudieron leer los colores de tu personaje: vuelve a leer el cuerpo con tu personaje visible.")
            : T("Colour the 3D view like the game: your skin tone, lips, face paint, eye and hair colours. Off: the textures as they are.",
                "Colorea la vista 3D como el juego: tu tono de piel, labios, pintura facial y color de ojos y pelo. Desactivado: las texturas tal cual."));
    }

    private void ToggleSlot(BodySlot slot)
    {
        if (!Cfg.HiddenWireSlots.Remove(slot))
            Cfg.HiddenWireSlots.Add(slot);
        plugin.SaveConfig();
    }

    private const string CameraMenu = "##camera";

    /// <summary>The camera's menu, over the 3D view as the zoom is over the texture.</summary>
    private void DrawCameraControls(Vector2 origin, Vector2 avail)
    {
        var label = T("Camera", "Cámara");
        using (PluginTheme.OverDark())
        using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.06f, 0.06f, 0.06f, 0.75f)))
        {
            ImGui.SetCursorScreenPos(new Vector2(Math.Max(origin.X + S(4), origin.X + avail.X - Ui.MenuButtonWidth(FontAwesomeIcon.Video, label) - S(8)), origin.Y + S(6)));
            if (Ui.MenuButton("camera", FontAwesomeIcon.Video, label, T("See your body from one side, or the face up close. Dragging turns it too.",
                                                                       "Ver tu cuerpo desde un lado, o la cara de cerca. Arrastrar también lo gira.")))
                ImGui.OpenPopup(CameraMenu);
        }
        using var menu = Ui.Menu(CameraMenu);
        if (!menu)
            return;
        void Side(FontAwesomeIcon icon, string name, float yaw)
        {
            if (!Ui.MenuRow(icon, name, string.Empty, Ui.Accent))
                return;
            cam.Yaw = yaw;
            cam.Pitch = 0;
        }
        Side(FontAwesomeIcon.ArrowDown, T("Front", "Delante"), 0f);
        Side(FontAwesomeIcon.ArrowUp, T("Back", "Detrás"), MathF.PI);
        Side(FontAwesomeIcon.ArrowLeft, T("Left", "Izquierda"), -MathF.PI / 2);
        Side(FontAwesomeIcon.ArrowRight, T("Right", "Derecha"), MathF.PI / 2);
        ImGui.Separator();
        if (Ws.Scan?.Face != null && Ui.MenuRow(FontAwesomeIcon.Smile, T("The face up close", "La cara de cerca"), string.Empty, Ui.Accent))
            FocusFace();
        if (Ui.MenuRow(FontAwesomeIcon.Expand, T("The whole body", "El cuerpo entero"), T("Double-click on the view does it too.", "También con doble clic en la vista."), Ui.Accent))
            ResetCamera();
    }

    /// <summary>What the mouse does here: in the line at the bottom of the main window, or over the view where there is none.</summary>
    private void ShowViewHelp(ImDrawListPtr dl, Vector2 origin, Vector2 avail, string help)
    {
        if (inFaceEditor)
            Ui.OverlayText(dl, origin + new Vector2(S(10), avail.Y - ImGui.GetTextLineHeight() - S(8)), Fit(help, avail.X - S(24)));
        else
            viewHelp = help;
    }
}
