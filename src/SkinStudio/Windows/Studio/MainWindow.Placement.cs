using System;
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

/// <summary>Where the selected layer goes. What is used all the time is in sight; exact numbers and rare things are folded.</summary>
internal sealed partial class MainWindow
{
    private const string OverlayDialog = "###overlayToBody";
    private (Guid, Vector3, bool, object)? reachKey;
    private bool reachOnFace;

    private void DrawPlacement(Layer l)
    {
        var start = ImGui.GetCursorScreenPos();
        if (!l.Fixed)
        {
            DrawPlacementMode(l);
            if (l.Mode == PlacementMode.Projected)
                DrawReach(l);
            else
                DrawSkinChoice(l);
        }
        if (l.Fixed && !l.Painted)
        {
            DrawFixedPlacement(l);
            Spot("inspector.placement", start);
            return;
        }
        TransformControls(l);
        if (l.Fixed)
        {
            Spot("inspector.placement", start);
            return;
        }

        if (l.Mode == PlacementMode.Projected)
        {
            Ui.Section(T("On the body", "En el cuerpo"), FontAwesomeIcon.Cube);
            DrawBodyOptions(l);
        }
        else
        {
            Ui.Section(T("On the texture", "En la textura"), FontAwesomeIcon.BorderAll);
            DrawTextureOptions(l);
        }
        Ui.Section(T("Other side of the body", "Otro lado del cuerpo"), FontAwesomeIcon.ExchangeAlt);
        DrawOtherSide(l);

        if (Fold("exact", FontAwesomeIcon.Ruler, T("Exact numbers", "Números exactos")))
            DrawExactPlacement(l);
        if (l.Mode == PlacementMode.Projected && Fold("tilt", FontAwesomeIcon.Cube, T("Tilt and distance to the skin", "Inclinación y distancia a la piel")))
            DrawTilt(l);
        Spot("inspector.placement", start);
    }

    private void DrawPlacementMode(Layer l)
    {
        var mode = (int)l.Mode;
        if (Ui.Segmented("placement", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.BorderAll, T("On the texture", "En la textura"),
                 T("Flat: placed on the texture, follows its UV layout. Best for overlays made for your body and anything inside one part.",
                   "Plana: se coloca sobre la textura y sigue su mapa UV. Ideal para overlays hechos para tu cuerpo y para lo que cabe en una parte.")),
                (FontAwesomeIcon.Cube, T("On the body (3D)", "En el cuerpo (3D)"),
                 T("Projected like a sticker from the 3D view, so it can cross from one part to another without cuts.",
                   "Se proyecta como una calcomanía desde la vista 3D, así puede pasar de una parte a otra sin cortes.")),
            }, ref mode, fill: true))
        {
            if (mode == (int)PlacementMode.Projected && l.Size.X * l.Size.Y >= 0.25f)
                ImGui.OpenPopup(OverlayDialog);
            else
                SwitchPlacement(l, (PlacementMode)mode);
        }
        DrawOverlayDialog(l);
    }

    private void DrawOverlayDialog(Layer l)
    {
        if (mainPlace is { } m && !inFaceEditor)
            ImGui.SetNextWindowPos(m.Pos + m.Size / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(new Vector2(S(440), 0), new Vector2(S(440), float.MaxValue));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(14, 12));
        var open = true;
        if (!ImGui.BeginPopupModal(T("Put it on the body?", "¿Ponerla en el cuerpo?") + OverlayDialog, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
            return;
        ImGui.PushTextWrapPos(0);
        Ui.Status(T("This layer covers a large part of the texture.", "Esta capa cubre gran parte de la textura."), StatusKind.Warning);
        ImGui.TextWrapped(T("It looks like an overlay made for your body's texture layout: it belongs flat on the texture. As a sticker on the body, the whole picture is projected onto one spot, every tattoo in it at once.\n\nTo put one tattoo from it on the body, crop that tattoo into its own picture and add it as a new layer.",
                            "Parece un overlay hecho para el mapa de textura de tu cuerpo: va plano sobre la textura. Como calcomanía sobre el cuerpo, la imagen entera se proyecta en un solo sitio, con todos sus tatuajes a la vez.\n\nPara poner en el cuerpo un solo tatuaje de ella, recórtalo en su propia imagen y añádelo como capa nueva."));
        ImGui.PopTextWrapPos();
        var keep = T("Keep it flat", "Dejarla plana");
        var anyway = T("Put it on the body anyway", "Ponerla en el cuerpo igualmente");
        PanelFooter(Ui.ButtonWidth(FontAwesomeIcon.BorderAll, keep) + ImGui.GetStyle().ItemSpacing.X + PlainButtonWidth(anyway));
        if (Ui.Button(FontAwesomeIcon.BorderAll, keep, true))
            ImGui.CloseCurrentPopup();
        ImGui.SameLine();
        if (ImGui.Button(anyway))
        {
            ImGui.CloseCurrentPopup();
            SwitchPlacement(l, PlacementMode.Projected);
        }
        ImGui.EndPopup();
    }

    private void DrawSkinChoice(Layer l)
    {
        if (Ws.Scan is not { } scan || (l.Kind == LayerKind.Color ? scan.Skins : scan.Groups) is not { Count: > 1 } skins || HasNoSkin(l))
            return;
        var gi = Math.Max(0, skins.FindIndex(g => g.Key == l.GroupKey));
        var labels = skins.Select(GroupLabel).ToArray();
        if (ImGui.Combo(Field(T("Skin", "Piel")), ref gi, labels, labels.Length))
            Edit(() =>
            {
                l.GroupKey = skins[gi].Key;
                (l.From, l.CheckPlace) = (string.Empty, false);
            });
    }

    private void DrawBodyOptions(Layer l)
    {
        var wrap = l.Wrap;
        if (ImGui.Checkbox(T("Wrap around", "Envolver"), ref wrap))
            Edit(() => l.Wrap = wrap);
        Tooltip(T("Rolls the picture around the arm, leg or waist under it like a band, so it carries on round the back instead of fading at the sides. Its width goes round the limb (turn it 90° to run it along). A picture wider than the limb's girth is cut where its ends meet.",
                  "Enrolla la imagen alrededor del brazo, la pierna o la cintura que tiene debajo, como una banda, para que siga por detrás en vez de desvanecerse por los lados. Su ancho da la vuelta al miembro (gírala 90° para que vaya a lo largo). Si la imagen es más ancha que el contorno, se corta donde se juntan sus extremos."));
        using (ImRaii.Disabled(l.Wrap))
        {
            SliderEdit(T("Depth (cm)", "Profundidad (cm)"), l.Depth * 100f, 0.5f, 40f, "%.1f", v => l.Depth = v / 100f);
            Tooltip(T("How far in front of and behind its centre it reaches. Lower it if it also paints an arm or the other side.",
                      "Hasta dónde llega por delante y por detrás de su centro. Bájala si también pinta un brazo o el otro lado."));
            SliderEdit(T("Wrap angle", "Ángulo de envoltura"), l.MaxAngle, 10f, 120f, "%.0f°", v => l.MaxAngle = v);
            Tooltip(T("How far around curves it wraps before fading out.", "Cuánto rodea las curvas antes de desvanecerse."));
        }
        if (view != View.Body && !FaceEditing && Ui.Button(FontAwesomeIcon.Cube, T("Show in 3D", "Ver en 3D")))
            view = View.Body;
    }

    private void DrawTextureOptions(Layer l)
    {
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
        Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.StreetView, T("Made for another body…", "Hecha para otro cuerpo…")));
        DrawMadeForAnother(l);
        DrawTiledOption(l);
    }

    private void DrawTiledOption(Layer l)
    {
        var tiled = l.Tiled;
        if (ImGui.Checkbox(T("Repeat over the body in 3D", "Repetir por el cuerpo en 3D"), ref tiled))
            Edit(() => SetTiled(l, tiled));
        Tooltip(T("Repeats the picture over the whole skin in 3D (a pattern: freckles, scales, drops…), with no seams and on any body.",
                  "Repite la imagen por toda la piel en 3D (un patrón: pecas, escamas, gotas…), sin costuras y en cualquier cuerpo."));
    }

    private void DrawExactPlacement(Layer l)
    {
        if (l.Mode == PlacementMode.Projected)
        {
            var cm = l.WorldSize * 100f;
            if (ImGui.DragFloat2(Field(T("Size (cm)", "Tamaño (cm)")), ref cm, 0.1f, 0.5f, 200f, "%.1f"))
                l.WorldSize = Vector2.Max(cm / 100f, new Vector2(0.005f));
            TrackEdit();
            Tooltip(T("Width and height on the body.", "Ancho y alto sobre el cuerpo."));
            return;
        }
        var center = l.Center;
        if (ImGui.DragFloat2(Field(T("Position", "Posición")), ref center, 0.001f, -0.5f, 1.5f, "%.3f"))
            l.Center = center;
        TrackEdit();
        Tooltip(T("Its centre on the texture: 0 is the left or top edge, 1 the right or bottom one.", "Su centro en la textura: 0 es el borde izquierdo o de arriba y 1 el derecho o de abajo."));
        var size = l.Size;
        if (ImGui.DragFloat2(Field(T("Size", "Tamaño")), ref size, 0.001f, 0.002f, 2f, "%.3f"))
            l.Size = Vector2.Max(size, new Vector2(0.002f));
        TrackEdit();
        Tooltip(T("Width and height, as parts of the texture.", "Ancho y alto, como partes de la textura."));
    }

    private void DrawTilt(Layer l)
    {
        var big = ImGui.GetIO().KeyShift;
        var column = MathF.Floor(ImGui.GetContentRegionAvail().X * 0.42f);
        var x = ImGui.GetCursorPosX();
        void Row(string label)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Fit(label, column - S(6)));
            LineAt(x + column);
        }

        Row(T("Tilt", "Inclinar"));
        var tiltTip = T(" (1°; Shift: 5°). Ctrl+arrows in the 3D view.", " (1°; Mayús: 5°). Ctrl+flechas en la vista 3D.");
        if (RepeatButton("tiltL", FontAwesomeIcon.ChevronLeft, T("Face turned left", "Cara hacia la izquierda") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(-1, 0), big);
        ImGui.SameLine();
        if (RepeatButton("tiltU", FontAwesomeIcon.ChevronUp, T("Top towards you", "Parte de arriba hacia ti") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(0, 1), big);
        ImGui.SameLine();
        if (RepeatButton("tiltD", FontAwesomeIcon.ChevronDown, T("Top away from you", "Parte de arriba lejos de ti") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(0, -1), big);
        ImGui.SameLine();
        if (RepeatButton("tiltR", FontAwesomeIcon.ChevronRight, T("Face turned right", "Cara hacia la derecha") + tiltTip)) Nudge3D(l, NudgeKind.Tilt, new Vector2(1, 0), big);

        Row(T("Distance", "Distancia"));
        var pushTip = T(" (1 mm; Shift: 1 cm). Page Up / Page Down in the 3D view.", " (1 mm; Mayús: 1 cm). Re Pág / Av Pág en la vista 3D.");
        if (RepeatButton("pushOut", FontAwesomeIcon.Plus, T("Out of the skin", "Fuera de la piel") + pushTip)) Nudge3D(l, NudgeKind.Push, new Vector2(1, 0), big);
        ImGui.SameLine();
        if (RepeatButton("pushIn", FontAwesomeIcon.Minus, T("Into the skin", "Dentro de la piel") + pushTip)) Nudge3D(l, NudgeKind.Push, new Vector2(-1, 0), big);

        if (Ui.Button(FontAwesomeIcon.Eye, T("Face the view", "Mirar a la vista"),
                      tooltip: T("Undoes the tilt: it projects straight from where you look now, and stays where it is.",
                                 "Deshace la inclinación: se proyecta de frente desde donde miras ahora y se queda donde está.")))
            FaceView(l);
        var back = T("Back onto the skin", "Volver a la piel");
        Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.Magnet, back));
        using (ImRaii.Disabled(!CanStickToSkin))
            if (Ui.Button(FontAwesomeIcon.Magnet, back,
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
        if (Choice(T("Paints on", "Pinta en"), "reach", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Auto", "Auto"), T("The skin under its centre: the face when its centre is on the face, otherwise the body.",
                                            "La piel bajo su centro: la cara si su centro está en la cara y, si no, el cuerpo.")),
                (null, T("Body", "Cuerpo"), T("Only the body, never the face (a big sticker on the chest or neck stops at the chin).",
                                              "Solo el cuerpo, nunca la cara (una calcomanía grande en el pecho o el cuello se para en la barbilla).")),
                (null, T("Face", "Cara"), T("Only the face, never the body.", "Solo la cara, nunca el cuerpo.")),
                (null, T("Both", "Ambos"), T("The face and the body, crossing the neck.", "La cara y el cuerpo, pasando por el cuello.")),
            }, ref reach))
            Edit(() => l.Reach = (SkinReach)reach);
        if (auto != null)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Floor(ImGui.GetContentRegionAvail().X * 0.42f));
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
}
