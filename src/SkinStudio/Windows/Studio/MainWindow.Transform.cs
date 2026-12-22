using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The transform panel: a small window of its own beside the main one, stuck to its right edge, for the selected layer
/// in any view. Buttons to move, flip and straighten it, and sliders to turn it, size it, make it thinner
/// (<see cref="Knob.Thickness"/>) and bend it (<see cref="Bender"/>). It works on pictures and stickers, and on what is
/// painted (<see cref="PaintedTransform"/>). A slider's drag, or quick clicks, are one undo step.
/// </summary>
internal sealed partial class MainWindow
{
    private enum TransformOp { Move, Turn, FlipH, FlipV, Straighten }

    /// <summary>What a slider of the panel changes.</summary>
    private enum Knob { Turn, Size, Thickness, Bend }

    private const float Deg = MathF.PI / 180f;
    private const float PanelWidth = 236f;

    // Where the main window is this frame, for the panel beside it (null: collapsed or closed, no panel).
    private (Vector2 Pos, Vector2 Size, float ViewTop, bool InGame)? mainPlace;
    private bool mainFocused, mainWasFocused, panelFocused, panelWasShown;
    private Vector2 panelSize;

    /// <summary>Notes where the window is, at the end of its drawing: the panel is drawn beside it afterwards.</summary>
    private void PlacePanel(float viewTop)
    {
        // Taken out of the game's window (a system window of its own), it can always have the panel on its right.
        var inGame = ImGui.GetWindowViewport().ID == ImGui.GetMainViewport().ID;
        mainPlace = (ImGui.GetWindowPos(), ImGui.GetWindowSize(), viewTop, inGame);
        mainFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
    }

    /// <summary>After the main window: the transform panel is a window of its own, outside its border.</summary>
    public override void PostDraw()
    {
        var place = mainPlace;
        mainPlace = null;
        panelFocused = false;
        if (place is not { } main || Ws.Scan == null || Ed.Selected is not { } l)
        {
            panelWasShown = false;
            FlushPainted(true);
            return;
        }
        FlushPainted(!Cfg.TransformBarOpen);
        DrawTransformPanel(l, main.Pos, main.Size, main.ViewTop, main.InGame);
    }

    private void DrawTransformPanel(Layer l, Vector2 mainPos, Vector2 mainSize, float viewTop, bool inGame)
    {
        var open = Cfg.TransformBarOpen;
        var width = open ? S(PanelWidth) : ImGui.GetFrameHeight() * 1.2f + S(12);
        var gap = S(4);
        var at = new Vector2(mainPos.X + mainSize.X + gap, viewTop);
        if (inGame)
        {
            // No room on the right of the screen: on the left; none there either: over the view's right edge.
            var screen = ImGui.GetMainViewport();
            var end = screen.WorkPos + screen.WorkSize;
            if (at.X + width > end.X)
            {
                at.X = mainPos.X - gap - width;
                if (at.X < screen.WorkPos.X)
                    at = new Vector2(MathF.Min(mainPos.X + mainSize.X, end.X) - width - S(8), viewTop + S(40)); // below the zoom buttons
            }
            at.Y = MathF.Max(screen.WorkPos.Y, MathF.Min(at.Y, end.Y - panelSize.Y));
        }
        ImGui.SetNextWindowPos(at);
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, float.MaxValue));
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, open ? Ui.S(10, 8) : Ui.S(6, 6))
                                .Push(ImGuiStyleVar.WindowRounding, S(8))
                                .Push(ImGuiStyleVar.WindowMinSize, Vector2.One)
                                .Push(ImGuiStyleVar.FrameRounding, S(5))
                                .Push(ImGuiStyleVar.GrabRounding, S(5))
                                .Push(ImGuiStyleVar.ItemSpacing, Ui.S(6, 5));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse |
                                       ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar |
                                       ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin("Body Studio transform###SkinStudioTransform", flags))
        {
            if (open)
                TransformControls(l);
            else if (ToolButton("tfOpen", FontAwesomeIcon.ObjectGroup, T("Transform the selected layer: move, turn, size, thin and bend it.",
                                                                         "Transformar la capa seleccionada: moverla, girarla, cambiar su tamaño, afinarla y doblarla."),
                                MathF.Round(ImGui.GetFrameHeight() * 1.2f)))
                SetTransformBar(true);
        }
        panelSize = ImGui.GetWindowSize();
        panelFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        // The main window coming to the front brings the panel with it.
        if ((mainFocused && !mainWasFocused || !panelWasShown) && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
        ImGui.End();
        mainWasFocused = mainFocused;
        panelWasShown = true;
    }

    private void SetTransformBar(bool open)
    {
        Cfg.TransformBarOpen = open;
        plugin.SaveConfig();
    }

    /// <summary>The controls of the panel; greyed out, with why, for a layer that can't be transformed.</summary>
    private void TransformControls(Layer l)
    {
        if (!ImGui.IsAnyItemActive() || sizeStart.Id != l.Id)
            sizeStart = (l.Id, l.Mode == PlacementMode.Uv ? l.Size : l.WorldSize, l.Depth);
        var painted = PaintedMovable(l);
        var problem = painted && paintedProblem is { } pp && pp.Id == l.Id && ReferenceEquals(pp.Image, l.Image) ? pp.Problem : (PaintedTransform.Problem?)null;
        var fixedLayer = !painted && (l.Fixed || (l.Mode == PlacementMode.Uv ? l.Size == Vector2.Zero : l.WorldSize == Vector2.Zero));
        var session = painted ? PaintedSession(l) : null;
        var onBody = l.Mode == PlacementMode.Projected;
        var fine = ImGui.GetIO().KeyShift;
        var full = ImGui.GetContentRegionAvail().X;
        var left = ImGui.GetCursorScreenPos().X;

        // Title, the layer it works on, and closing it.
        ImGui.AlignTextToFramePadding();
        Ui.Icon(FontAwesomeIcon.ObjectGroup, Ui.Accent);
        ImGui.SameLine();
        ImGui.TextUnformatted(T("Transform", "Transformar"));
        RightAlign(left, full, Ui.IconButtonWidth(FontAwesomeIcon.ChevronLeft));
        if (Ui.GhostButton("tfClose", FontAwesomeIcon.ChevronLeft, T("Hide the transform panel", "Ocultar el panel de transformar")))
            SetTransformBar(false);
        if (l.Name.Length > 0)
            ImGui.TextColored(Muted, Fit(l.Name, full));
        ImGui.Separator();

        using (ImRaii.Disabled(fixedLayer || problem != null))
        {
            // Move: a cross of arrows. Beside it, flips, a quarter turn and straightening.
            var gap = S(4);
            var b = MathF.Floor((full - gap * 4 - S(14)) / 5);
            var top = ImGui.GetCursorScreenPos();
            Vector2 Cell(int col, int row) => top + new Vector2(col * (b + gap) + (col > 2 ? S(14) : 0), row * (b + gap));
            var moveTip = onBody || painted
                ? T(" 1 cm (Shift: 1 mm). Held: keeps moving.", " 1 cm (Mayús: 1 mm). Mantenido: sigue moviéndose.")
                : T(" 8 texels (Shift: 1). Held: keeps moving.", " 8 téxeles (Mayús: 1). Mantenido: sigue moviéndose.");
            void Move(string id, FontAwesomeIcon icon, string tip, int col, int row, Vector2 d)
            {
                ImGui.SetCursorScreenPos(Cell(col, row));
                if (ToolButton(id, icon, tip + moveTip, b, repeat: true))
                    Transform(l, TransformOp.Move, d, fine);
            }
            Move("tfUp", FontAwesomeIcon.ArrowUp, T("Move up", "Mover arriba"), 1, 0, new Vector2(0, -1));
            Move("tfLeft", FontAwesomeIcon.ArrowLeft, T("Move left", "Mover a la izquierda"), 0, 1, new Vector2(-1, 0));
            Move("tfDown", FontAwesomeIcon.ArrowDown, T("Move down", "Mover abajo"), 1, 1, new Vector2(0, 1));
            Move("tfRight", FontAwesomeIcon.ArrowRight, T("Move right", "Mover a la derecha"), 2, 1, new Vector2(1, 0));

            ImGui.SetCursorScreenPos(Cell(3, 0));
            if (ToolButton("tfFlipH", FontAwesomeIcon.ArrowsAltH, T("Flip left to right (mirror)", "Voltear de izquierda a derecha (espejo)"), b, active: painted ? session?.Flip == true : l.Mirror))
                Transform(l, TransformOp.FlipH, Vector2.Zero, false);
            ImGui.SetCursorScreenPos(Cell(4, 0));
            if (ToolButton("tfFlipV", FontAwesomeIcon.ArrowsAltV, T("Flip upside down", "Voltear de arriba abajo"), b))
                Transform(l, TransformOp.FlipV, Vector2.Zero, false);
            ImGui.SetCursorScreenPos(Cell(3, 1));
            if (ToolButton("tfQuarter", FontAwesomeIcon.SyncAlt, T("Turn 90° to the right", "Girar 90° a la derecha"), b))
                Transform(l, TransformOp.Turn, new Vector2(90, 0), false);
            ImGui.SetCursorScreenPos(Cell(4, 1));
            if (ToolButton("tfStraight", FontAwesomeIcon.GripLines, painted ? T("Straighten: back to its first turn", "Enderezar: vuelve a su giro del principio") : onBody ? T("Straighten: no rotation, upright", "Enderezar: sin giro, derecha") : T("Straighten: no rotation", "Enderezar: sin giro"), b))
                Transform(l, TransformOp.Straighten, Vector2.Zero, false);
            ImGui.SetCursorScreenPos(top);
            ImGui.Dummy(new Vector2(full, b * 2 + gap + S(2)));

            var hold = T(" − and +: small steps (Shift: smaller). Ctrl+click the slider: type it.", " − y +: pasos pequeños (Mayús: más pequeños). Ctrl+clic en el deslizador: escribirlo.");
            KnobRow(l, Knob.Turn, FontAwesomeIcon.RedoAlt, T("Rotation", "Rotación"), T("Turns it around its middle.", "La gira alrededor de su centro.") + hold,
                    -180f, 180f, "%.0f°", ImGuiSliderFlags.None, 0f, fine);
            var (min, max, format) = painted ? (10f, 400f, "%.0f%%") : onBody ? (0.5f, 100f, "%.1f cm") : (1f, 200f, "%.1f%%");
            KnobRow(l, Knob.Size, FontAwesomeIcon.ExpandAlt, T("Size", "Tamaño"),
                    (painted ? T("Bigger or smaller, keeping its shape: 100% is as it was painted.", "Más grande o más pequeña, sin cambiar su forma: 100% es como se pintó.")
                     : onBody ? T("Bigger or smaller, keeping its shape: its length on the body.", "Más grande o más pequeña, sin cambiar su forma: su largo en el cuerpo.")
                     : T("Bigger or smaller, keeping its shape: its length, as a part of the texture.", "Más grande o más pequeña, sin cambiar su forma: su largo, como parte de la textura.")) + hold,
                    min, max, format, ImGuiSliderFlags.Logarithmic, painted ? 100f : null, fine);

            // The shape: which way it is long, how thick it is across that, and its bend along it.
            ImGui.Spacing();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Ui.Accent, T("Shape", "Forma"));
            var across = painted ? session?.Across == true : l.IsTall;
            var side = MathF.Round(ImGui.GetFrameHeight());
            RightAlign(left, full, side * 2 + S(3));
            if (ToolButton("tfLong", FontAwesomeIcon.ArrowsAltH, painted
                    ? T("Shrink and bend it along its longest way", "Encoger y doblar a lo largo de su lado más largo")
                    : T("Its width is its length: that side bends, and its height shrinks", "Su ancho es su largo: ese lado se dobla y su alto se encoge"), side, active: !across) && across)
                SetAcross(l, false);
            ImGui.SameLine(0, S(3));
            if (ToolButton("tfTall", FontAwesomeIcon.ArrowsAltV, painted
                    ? T("Shrink and bend it the other way, across", "Encoger y doblar en el otro sentido, a lo ancho")
                    : T("Its height is its length: that side bends, and its width shrinks", "Su alto es su largo: ese lado se dobla y su ancho se encoge"), side, active: across) && !across)
                SetAcross(l, true);
            using (ImRaii.Disabled(!painted && l.Image == null))
                KnobRow(l, Knob.Thickness, FontAwesomeIcon.CompressAlt, T("Shrink", "Encoger"),
                        T("Below 100% it gets thinner, above it thicker; its length stays. 100% is its own proportions.",
                          "Por debajo del 100% se hace más fina y por encima más gruesa; su largo no cambia. 100% son sus propias proporciones.") + hold,
                        10f, 400f, "%.0f%%", ImGuiSliderFlags.Logarithmic, 100f, fine);
            KnobRow(l, Knob.Bend, FontAwesomeIcon.BezierCurve, T("Bend", "Doblar"),
                    T("Curves it into an arc, to one side or the other; its middle stays where it is.", "La curva en forma de arco, hacia un lado o hacia el otro; su centro se queda donde está.") + hold,
                    -300f, 300f, "%.0f°", ImGuiSliderFlags.None, 0f, fine);
        }

        var note = fixedLayer
            ? l.Painted
                ? T("This painted layer can't be moved here (it is repeated over the body, or on the face paint).",
                    "Esta capa pintada no se puede mover aquí (se repite por el cuerpo o está en la pintura facial).")
                : T("This layer covers the whole skin: it can't be moved or turned.",
                    "Esta capa cubre toda la piel: no se puede mover ni girar.")
            : problem is { } why ? ProblemText(why)
            : painted ? T("Moves what is painted on the body, with the layers painted with it (a scar's colour, relief and shine).",
                          "Mueve lo pintado sobre el cuerpo, junto con las capas pintadas con ella (el color, el relieve y el brillo de una cicatriz).")
            : null;
        if (note == null)
            return;
        ImGui.Separator();
        using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + full))
            ImGui.TextColored(fixedLayer || problem != null ? Ui.Warning : Muted, note);
    }

    /// <summary>Puts the next item at the right end of the line.</summary>
    private static void RightAlign(float left, float full, float width)
    {
        ImGui.SameLine();
        ImGui.SetCursorScreenPos(new Vector2(left + full - width, ImGui.GetCursorScreenPos().Y));
    }

    /// <summary>
    /// One value: its name (with a button back to <paramref name="neutral"/> once it is changed) over a slider between
    /// − and + buttons.
    /// </summary>
    private void KnobRow(Layer l, Knob knob, FontAwesomeIcon icon, string label, string tip, float min, float max, string format,
                         ImGuiSliderFlags flags, float? neutral, bool fine)
    {
        using var id = ImRaii.PushId((int)knob);
        var left = ImGui.GetCursorScreenPos().X;
        var full = ImGui.GetContentRegionAvail().X;
        var value = KnobValue(l, knob);
        ImGui.AlignTextToFramePadding();
        Ui.Icon(icon, Muted);
        ImGui.SameLine();
        ImGui.TextUnformatted(label);
        Tooltip(tip);
        if (neutral is { } zero && MathF.Abs(value - zero) >= 0.5f)
        {
            RightAlign(left, full, Ui.IconButtonWidth(FontAwesomeIcon.UndoAlt));
            if (Ui.GhostButton("reset", FontAwesomeIcon.UndoAlt, T("Back to how it was", "Volver a como estaba")))
                KnobStep(l, knob, zero);
        }

        var b = MathF.Round(ImGui.GetFrameHeight());
        var gap = S(4);
        if (ToolButton("less", FontAwesomeIcon.Minus, tip, b, repeat: true))
            KnobStep(l, knob, Stepped(-1));
        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(full - (b + gap) * 2);
        // Read again: the button may have just changed it.
        value = KnobValue(l, knob);
        var changed = ImGui.SliderFloat("##value", ref value, min, max, format, flags | ImGuiSliderFlags.AlwaysClamp | ImGuiSliderFlags.NoRoundToFormat);
        var ended = ImGui.IsItemDeactivatedAfterEdit();
        if (ImGui.IsItemActivated())
            Ed.Begin();
        if (changed)
        {
            if (PaintedMovable(l))
                PaintedStep(l, t => Put(t, knob, value), live: true);
            else
            {
                Put(l, knob, value);
                Ed.Live();
            }
        }
        if (ended)
        {
            FlushPainted(true);
            Ed.End();
        }
        Tooltip(tip);
        ImGui.SameLine(0, gap);
        if (ToolButton("more", FontAwesomeIcon.Plus, tip, b, repeat: true))
            KnobStep(l, knob, Stepped(1));

        float Stepped(int way) => knob switch
        {
            Knob.Turn => MathF.IEEERemainder(KnobValue(l, knob) + way * (fine ? 1f : 5f), 360f),
            Knob.Bend => Math.Clamp(KnobValue(l, knob) + way * (fine ? 1f : 5f), min, max),
            _ => KnobValue(l, knob) * MathF.Pow(fine ? 1.01f : 1.05f, way),
        };
    }

    /// <summary>One press of a button for a value; quick ones in a row are one undo step.</summary>
    private void KnobStep(Layer l, Knob knob, float value)
    {
        if (PaintedMovable(l))
            PaintedStep(l, t => Put(t, knob, value));
        else
            Ed.Burst(() => Put(l, knob, value));
    }

    private void SetAcross(Layer l, bool across)
    {
        if (PaintedMovable(l))
            PaintedStep(l, t => t.Across = across);
        else
            Edit(() => l.Tall = across);
    }

    /// <summary>A value as its slider shows it: degrees, centimetres on the body or a percentage.</summary>
    private float KnobValue(Layer l, Knob knob)
    {
        if (PaintedMovable(l))
        {
            var t = PaintedSession(l);
            return knob switch
            {
                Knob.Turn => (t?.Angle ?? 0f) / Deg,
                Knob.Size => (t?.Scale ?? 1f) * 100f,
                Knob.Thickness => (t?.Thickness ?? 1f) * 100f,
                _ => (t?.Bend ?? 0f) / Deg,
            };
        }
        var size = l.Mode == PlacementMode.Uv ? l.Size : l.WorldSize;
        var (length, thick) = l.IsTall ? (size.Y, size.X) : (size.X, size.Y);
        return knob switch
        {
            Knob.Turn => l.Rotation / Deg,
            Knob.Size => length * 100f,
            Knob.Thickness => thick / MathF.Max(length * OwnThickness(l), 1e-6f) * 100f,
            _ => l.Bend / Deg,
        };
    }

    /// <summary>How thick the layer's picture is for its length in its own proportions, on the texture or on the body.</summary>
    private float OwnThickness(Layer l)
    {
        if (l.Image is not { } img)
            return 1f;
        var tall = img.Height / (float)img.Width * (l.Mode == PlacementMode.Uv ? TextureAspect(l) : 1f);
        return l.IsTall ? 1f / tall : tall;
    }

    /// <summary>The layer's size and depth before the slider in hand was grabbed: a drag to very small and back loses nothing.</summary>
    private (Guid Id, Vector2 Size, float Depth) sizeStart;

    private void Put(Layer l, Knob knob, float value)
    {
        var onBody = l.Mode == PlacementMode.Projected;
        var smallest = onBody ? 0.001f : 0.0005f;
        switch (knob)
        {
            case Knob.Turn:
                l.Rotation = MathF.IEEERemainder(value * Deg, MathF.PI * 2);
                break;
            case Knob.Size:
                var from = sizeStart.Id == l.Id ? sizeStart.Size : onBody ? l.WorldSize : l.Size;
                var k = MathF.Max(value / 100f, onBody ? 0.005f : 0.002f) / MathF.Max(l.IsTall ? from.Y : from.X, 1e-6f);
                if (onBody)
                {
                    l.WorldSize = Vector2.Max(from * k, new Vector2(smallest));
                    l.Depth = Math.Clamp((sizeStart.Id == l.Id ? sizeStart.Depth : l.Depth) * k, 0.005f, 0.4f);
                }
                else
                    l.Size = Vector2.Max(from * k, new Vector2(smallest));
                break;
            case Knob.Thickness:
                var size = onBody ? l.WorldSize : l.Size;
                var thick = MathF.Max((l.IsTall ? size.Y : size.X) * OwnThickness(l) * Math.Clamp(value, 2f, 1000f) / 100f, smallest);
                size = l.IsTall ? size with { X = thick } : size with { Y = thick };
                if (onBody)
                    l.WorldSize = size;
                else
                    l.Size = size;
                break;
            case Knob.Bend:
                // The side that bends stays chosen, whatever its proportions become.
                l.Tall ??= l.IsTall;
                l.Bend = Math.Clamp(value * Deg, -Bender.Max, Bender.Max);
                break;
        }
    }

    private static void Put(PaintedTransform t, Knob knob, float value)
    {
        switch (knob)
        {
            case Knob.Turn:
                t.Angle = MathF.IEEERemainder(value * Deg, MathF.PI * 2);
                break;
            case Knob.Size:
                t.Scale = Math.Clamp(value / 100f, 0.05f, 20f);
                break;
            case Knob.Thickness:
                t.Thickness = Math.Clamp(value / 100f, 0.05f, 10f);
                break;
            case Knob.Bend:
                t.Bend = Math.Clamp(value * Deg, -Bender.Max, Bender.Max);
                break;
        }
    }

    /// <summary>A square icon button of side <paramref name="size"/> (repeating while held when asked).</summary>
    private bool ToolButton(string id, FontAwesomeIcon icon, string tooltip, float size, bool repeat = false, bool active = false)
    {
        bool clicked;
        var at = ImGui.GetCursorScreenPos();
        using (ImRaii.PushColor(ImGuiCol.Button, Ui.Accent with { W = 0.55f }, active)
                     .Push(ImGuiCol.ButtonHovered, Ui.Accent with { W = 0.70f }, active))
            clicked = ImGui.Button("##" + id, new Vector2(size));
        string glyph;
        Vector2 glyphSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            glyph = icon.ToIconString();
            glyphSize = ImGui.CalcTextSize(glyph);
            ImGui.GetWindowDrawList().AddText(at + (new Vector2(size) - glyphSize) / 2,
                                              ImGui.GetColorU32(ImGuiCol.Text), glyph);
        }
        Tooltip(tooltip);
        if (!repeat)
            return clicked;
        var now = DateTime.UtcNow;
        if (ImGui.IsItemActivated())
        {
            repeatNext = now + TimeSpan.FromMilliseconds(400);
            return true;
        }
        if (ImGui.IsItemActive() && now >= repeatNext)
        {
            repeatNext = now + TimeSpan.FromMilliseconds(60);
            return true;
        }
        return false;
    }

    /// <summary>
    /// One transform step of a layer, flat on the texture or on the body. <paramref name="d"/>: for a move, x right
    /// and y down (−1, 0 or 1); for a turn, x in degrees (clockwise on screen).
    /// Quick steps in a row are one undo step.
    /// </summary>
    private void Transform(Layer l, TransformOp op, Vector2 d, bool fine)
    {
        if (PaintedMovable(l))
        {
            PaintedTransformStep(l, op, d, fine);
            return;
        }
        switch (op)
        {
            case TransformOp.Move:
                if (l.Mode == PlacementMode.Projected)
                    Nudge3D(l, NudgeKind.Slide, new Vector2(d.X, -d.Y), !fine);
                else
                    Ed.Burst(() => l.Center += d * (fine ? 1f : 8f) / 1024f);
                break;
            case TransformOp.Turn:
                Ed.Burst(() => l.Rotation = MathF.IEEERemainder(l.Rotation + d.X * MathF.PI / 180f, MathF.PI * 2));
                break;
            case TransformOp.FlipH:
                // Flipped across the screen's upright, also when turned: the picture's own flip and the turn mirrored.
                Edit(() =>
                {
                    l.Bend = l.FlippedBend;
                    l.Mirror = !l.Mirror;
                    l.Rotation = MathF.IEEERemainder(-l.Rotation, MathF.PI * 2);
                });
                break;
            case TransformOp.FlipV:
                // Upside down is a left–right flip turned half round.
                Edit(() =>
                {
                    l.Bend = l.FlippedBend;
                    l.Mirror = !l.Mirror;
                    l.Rotation = MathF.IEEERemainder(MathF.PI - l.Rotation, MathF.PI * 2);
                });
                break;
            case TransformOp.Straighten:
                Edit(() =>
                {
                    l.Rotation = 0;
                    if (l.Mode == PlacementMode.Projected)
                        l.Up = Vector3.UnitY;
                });
                break;
        }
    }

    // ------------------------------------------------------------------ painted layers, on the body

    /// <summary>The transform in progress on a painted layer: its layers, the pictures it last wrote, and any problem met.</summary>
    private PaintedTransform? paintedTransform;
    private Guid paintedLayerId;
    private List<Layer> paintedLayers = new();
    private List<RgbaImage?> paintedShown = new();
    /// <summary>Why a painted layer couldn't be transformed, and the painting that was so (another stroke may change it).</summary>
    private (Guid Id, PaintedTransform.Problem Problem, RgbaImage? Image)? paintedProblem;
    /// <summary>The transform was changed and its pictures are not worked out yet (a slider being dragged).</summary>
    private bool paintedWaiting;
    private DateTime paintedNext;

    /// <summary>A painted layer the bar moves on the body: flat on a skin read in 3D (not repeated, not the face paint).</summary>
    private bool PaintedMovable(Layer l) => l.Painted && l.Image != null && SurfacePaints(l);

    /// <summary>The layers painted together with <paramref name="l"/> (a scar's colour, relief and shine), hidden ones too.</summary>
    private List<Layer> PaintedTogether(Layer l)
    {
        var list = new List<Layer> { l };
        if (l.LinkId.Length > 0)
            list.AddRange(Layers.Where(o => o != l && o.Painted && o.Image != null && o.LinkId == l.LinkId && o.GroupKey == l.GroupKey));
        return list;
    }

    /// <summary>The transform in progress on this layer, while its pictures are the ones it wrote (not painted, undone or changed since).</summary>
    private PaintedTransform? PaintedSession(Layer l)
    {
        if (paintedTransform == null || paintedLayerId != l.Id)
            return null;
        var now = PaintedTogether(l);
        if (now.Count != paintedLayers.Count || now.Where((x, i) => x != paintedLayers[i] || !ReferenceEquals(x.Image, paintedShown[i])).Any())
            return null;
        return paintedTransform;
    }

    private static string ProblemText(PaintedTransform.Problem problem) => problem == PaintedTransform.Problem.Spread
        ? T("What is painted on this layer is spread over too much of the body (or all round a part) to move it as one piece. Paint each scar on its own layer to move it.",
            "Lo pintado en esta capa está repartido por demasiado cuerpo (o da la vuelta a una parte) para moverlo como una pieza. Pinta cada cicatriz en su propia capa para poder moverla.")
        : T("Nothing is painted on this layer yet.", "Todavía no hay nada pintado en esta capa.");

    /// <summary>One step of the transform of a painted layer, worked out again from its pictures at the start of the transform.</summary>
    private void PaintedTransformStep(Layer l, TransformOp op, Vector2 d, bool fine)
    {
        PaintedStep(l, t =>
        {
            switch (op)
            {
                case TransformOp.Move:
                    t.Offset += d * (fine ? 0.001f : 0.01f);
                    break;
                case TransformOp.Turn:
                    t.Angle = MathF.IEEERemainder(t.Angle + d.X * Deg, MathF.PI * 2);
                    break;
                case TransformOp.FlipH:
                    t.Flip = !t.Flip;
                    t.Angle = MathF.IEEERemainder(-t.Angle, MathF.PI * 2);
                    break;
                case TransformOp.FlipV:
                    t.Flip = !t.Flip;
                    t.Angle = MathF.IEEERemainder(MathF.PI - t.Angle, MathF.PI * 2);
                    break;
                case TransformOp.Straighten:
                    t.Angle = 0;
                    break;
            }
        });
    }

    /// <summary>
    /// Changes the transform of a painted layer (starting one when needed) and paints its layers again with it.
    /// <paramref name="live"/>: from a slider being dragged, which keeps its own undo step; the painting follows as fast
    /// as it can be worked out, without holding the window up.
    /// </summary>
    private void PaintedStep(Layer l, Action<PaintedTransform> change, bool live = false)
    {
        var t = PaintedSession(l);
        if (t == null)
        {
            var layers = PaintedTogether(l);
            if (FootprintOf(l.GroupKey) is not { } skin)
                return;
            t = PaintedTransform.Start(skin, UvToPicture(new Projection(l)), layers.Select(x => (x.Image!, x.Kind == LayerKind.Normal)).ToList(),
                                       Vector3.UnitY, out var problem);
            if (t == null)
            {
                // The panel says why, and is greyed out until the painting changes.
                paintedProblem = (l.Id, problem, l.Image);
                return;
            }
            paintedProblem = null;
            paintedTransform = t;
            paintedLayerId = l.Id;
            paintedLayers = layers;
            paintedShown = layers.Select(x => x.Image).ToList();
        }
        change(t);
        paintedWaiting = true;
        if (live)
            FlushPainted(false);
        else
            Ed.Burst(() => FlushPainted(true));
    }

    /// <summary>Works out the pictures of a transform that was changed: now, or when it is time for the next ones.</summary>
    private void FlushPainted(bool now)
    {
        if (!paintedWaiting || !now && DateTime.UtcNow < paintedNext)
            return;
        paintedWaiting = false;
        // Painted, undone or deleted since: there is nothing to go on with.
        if (paintedTransform is not { } t || Ed.Find(paintedLayerId) is not { } l || PaintedSession(l) == null)
            return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var images = t.Apply();
        for (var i = 0; i < paintedLayers.Count; i++)
            paintedLayers[i].Image = images[i];
        paintedShown = images.Cast<RgbaImage?>().ToList();
        paintedNext = DateTime.UtcNow + watch.Elapsed * 1.5;
        Ed.Live();
        Ws.Painter.MarkChanged();
    }
}
