using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// Transform buttons over the view (texture and 3D), on its right edge, like a picture editor's transform tools: move,
/// turn (15°, 90° or a typed angle), flip, straighten, size and proportions of the selected layer, flat on the texture
/// or on the body (greyed out, with why, for a layer that can't be moved). Held buttons repeat; Shift takes fine steps. Quick clicks are one undo step.
/// </summary>
internal sealed partial class MainWindow
{
    private enum TransformOp { Move, Turn, FlipH, FlipV, Straighten, Size, Proportions }

    /// <summary>
    /// The bar for the selected layer, drawn over the view whose top left is <paramref name="origin"/>. Call it before
    /// the view's own input, so the buttons keep the mouse over them.
    /// </summary>
    private void DrawTransformBar(Vector2 origin, Vector2 avail)
    {
        // Shown for any selected layer, also with the brush in hand (the buttons don't paint). A layer that can't be
        // moved (painted, repeated over the body, a material) shows it greyed out, with why.
        if (Ed.Selected is not { } l)
            return;
        var fixedLayer = l.Fixed || (l.Mode == PlacementMode.Uv ? l.Size == Vector2.Zero : l.WorldSize == Vector2.Zero);
        var dl = ImGui.GetWindowDrawList();
        var b = MathF.Round(ImGui.GetFrameHeight() * 1.1f);
        var gap = S(3);
        var pad = S(6);
        var top = origin.Y + S(44); // below the zoom buttons and the status

        if (!Cfg.TransformBarOpen)
        {
            var at = new Vector2(origin.X + avail.X - b - pad * 2 - S(6), MathF.Max(top, origin.Y + (avail.Y - b) / 2));
            dl.AddRectFilled(at, at + new Vector2(b + pad * 2), 0xB0101010, S(5));
            ImGui.SetCursorScreenPos(at + new Vector2(pad));
            if (ToolButton("tfOpen", FontAwesomeIcon.ObjectGroup, T("Transform the selected layer: move, turn, flip and size it with buttons.",
                                                                       "Transformar la capa seleccionada: moverla, girarla, voltearla y cambiar su tamaño con botones."), b))
                SetTransformBar(true);
            Backdrop(at, new Vector2(b + pad * 2));
            return;
        }

        var width = b * 3 + gap * 2;
        var rows = 7;
        var height = b * rows + gap * (rows - 1);
        var pos = new Vector2(origin.X + avail.X - width - pad * 2 - S(6), MathF.Max(top, origin.Y + (avail.Y - height - pad * 2) / 2));
        dl.AddRectFilled(pos, pos + new Vector2(width, height) + new Vector2(pad * 2), 0xB0101010, S(5));
        var inner = pos + new Vector2(pad);
        Vector2 Cell(int col, int row) => inner + new Vector2(col * (b + gap), row * (b + gap));
        var fine = ImGui.GetIO().KeyShift;
        var onBody = l.Mode == PlacementMode.Projected;

        // Title row: what the bar is, and closing it.
        ImGui.SetCursorScreenPos(Cell(0, 0) + new Vector2(S(2), (b - ImGui.GetTextLineHeight()) / 2));
        Ui.Icon(FontAwesomeIcon.ObjectGroup, Muted);
        ImGui.SetCursorScreenPos(Cell(2, 0));
        if (ToolButton("tfClose", FontAwesomeIcon.ChevronRight, T("Hide the transform buttons", "Ocultar los botones de transformar"), b))
            SetTransformBar(false);

        var disabled = ImRaii.Disabled(fixedLayer);
        // Move: a cross of arrows.
        var moveTip = onBody
            ? T(" 1 cm (Shift: 1 mm). Held: keeps moving.", " 1 cm (Mayús: 1 mm). Mantenido: sigue moviéndose.")
            : T(" 8 texels (Shift: 1). Held: keeps moving.", " 8 téxeles (Mayús: 1). Mantenido: sigue moviéndose.");
        ImGui.SetCursorScreenPos(Cell(1, 1));
        if (ToolButton("tfUp", FontAwesomeIcon.ArrowUp, T("Move up", "Mover arriba") + moveTip, b, repeat: true))
            Transform(l, TransformOp.Move, new Vector2(0, -1), fine);
        ImGui.SetCursorScreenPos(Cell(0, 2));
        if (ToolButton("tfLeft", FontAwesomeIcon.ArrowLeft, T("Move left", "Mover a la izquierda") + moveTip, b, repeat: true))
            Transform(l, TransformOp.Move, new Vector2(-1, 0), fine);
        ImGui.SetCursorScreenPos(Cell(1, 2));
        if (ToolButton("tfDown", FontAwesomeIcon.ArrowDown, T("Move down", "Mover abajo") + moveTip, b, repeat: true))
            Transform(l, TransformOp.Move, new Vector2(0, 1), fine);
        ImGui.SetCursorScreenPos(Cell(2, 2));
        if (ToolButton("tfRight", FontAwesomeIcon.ArrowRight, T("Move right", "Mover a la derecha") + moveTip, b, repeat: true))
            Transform(l, TransformOp.Move, new Vector2(1, 0), fine);

        // Turn: 15° each way (Shift: 1°) and a quarter turn.
        var turnTip = T(" 15° (Shift: 1°). Held: keeps turning.", " 15° (Mayús: 1°). Mantenido: sigue girando.");
        ImGui.SetCursorScreenPos(Cell(0, 3));
        if (ToolButton("tfTurnL", FontAwesomeIcon.UndoAlt, T("Turn left", "Girar a la izquierda") + turnTip, b, repeat: true))
            Transform(l, TransformOp.Turn, new Vector2(fine ? -1 : -15, 0), false);
        ImGui.SetCursorScreenPos(Cell(1, 3));
        if (ToolButton("tfQuarter", FontAwesomeIcon.SyncAlt, T("Turn 90° to the right", "Girar 90° a la derecha"), b))
            Transform(l, TransformOp.Turn, new Vector2(90, 0), false);
        ImGui.SetCursorScreenPos(Cell(2, 3));
        if (ToolButton("tfTurnR", FontAwesomeIcon.RedoAlt, T("Turn right", "Girar a la derecha") + turnTip, b, repeat: true))
            Transform(l, TransformOp.Turn, new Vector2(fine ? 1 : 15, 0), false);

        // The angle, to type or drag.
        ImGui.SetCursorScreenPos(Cell(0, 4));
        var deg = l.Rotation * 180f / MathF.PI;
        ImGui.SetNextItemWidth(width);
        if (ImGui.DragFloat("##tfAngle", ref deg, 0.5f, -180f, 180f, "%.0f°"))
            l.Rotation = MathF.IEEERemainder(deg, 360f) * MathF.PI / 180f;
        TrackEdit();
        Tooltip(T("Angle: drag, or double-click to type it.", "Ángulo: arrastra, o haz doble clic para escribirlo."));

        // Flip and straighten.
        ImGui.SetCursorScreenPos(Cell(0, 5));
        if (ToolButton("tfFlipH", FontAwesomeIcon.ArrowsAltH, T("Flip left to right (mirror)", "Voltear de izquierda a derecha (espejo)"), b, active: l.Mirror))
            Transform(l, TransformOp.FlipH, Vector2.Zero, false);
        ImGui.SetCursorScreenPos(Cell(1, 5));
        if (ToolButton("tfFlipV", FontAwesomeIcon.ArrowsAltV, T("Flip upside down", "Voltear de arriba abajo"), b))
            Transform(l, TransformOp.FlipV, Vector2.Zero, false);
        ImGui.SetCursorScreenPos(Cell(2, 5));
        if (ToolButton("tfStraight", FontAwesomeIcon.GripLines, onBody ? T("Straighten: no rotation, upright", "Enderezar: sin giro, derecha") : T("Straighten: no rotation", "Enderezar: sin giro"), b))
            Transform(l, TransformOp.Straighten, Vector2.Zero, false);

        // Size.
        var sizeTip = T(" 5% (Shift: 1%). Held: keeps changing.", " 5% (Mayús: 1%). Mantenido: sigue cambiando.");
        ImGui.SetCursorScreenPos(Cell(0, 6));
        if (ToolButton("tfSmaller", FontAwesomeIcon.SearchMinus, T("Smaller", "Más pequeña") + sizeTip, b, repeat: true))
            Transform(l, TransformOp.Size, new Vector2(-1, 0), fine);
        ImGui.SetCursorScreenPos(Cell(1, 6));
        using (ImRaii.Disabled(l.Image == null))
            if (ToolButton("tfAspect", FontAwesomeIcon.Expand, T("Back to the picture's own proportions", "Volver a las proporciones de la imagen"), b))
                Transform(l, TransformOp.Proportions, Vector2.Zero, false);
        ImGui.SetCursorScreenPos(Cell(2, 6));
        if (ToolButton("tfBigger", FontAwesomeIcon.SearchPlus, T("Bigger", "Más grande") + sizeTip, b, repeat: true))
            Transform(l, TransformOp.Size, new Vector2(1, 0), fine);
        disabled.Dispose();
        var backdrop = new Vector2(width, height) + new Vector2(pad * 2);
        if (fixedLayer)
        {
            // Why it is greyed out, under the bar.
            var note = l.Painted
                ? T("Layers painted with the brush (scar, glow, shine, paint) can't be moved or turned yet.",
                    "Las capas pintadas con el pincel (cicatriz, resplandor, brillo, pintura) aún no se pueden mover ni girar.")
                : T("This layer covers the whole skin: it can't be moved or turned.",
                    "Esta capa cubre toda la piel: no se puede mover ni girar.");
            var noteWidth = MathF.Max(backdrop.X, S(170));
            var noteAt = new Vector2(pos.X + backdrop.X - noteWidth, pos.Y + backdrop.Y + S(4));
            var noteSize = ImGui.CalcTextSize(note, false, noteWidth - pad * 2);
            dl.AddRectFilled(noteAt, noteAt + new Vector2(noteWidth, noteSize.Y + pad * 2), 0xB0101010, S(5));
            ImGui.SetCursorScreenPos(noteAt + new Vector2(pad));
            using (ImRaii.TextWrapPos(noteAt.X + noteWidth - pad - ImGui.GetWindowPos().X))
                ImGui.TextColored(Muted, note);
            Backdrop(noteAt, new Vector2(noteWidth, noteSize.Y + pad * 2), "##tfNoteBack");
        }
        Backdrop(pos, backdrop);
    }

    /// <summary>The bar's background takes the mouse too (after its buttons), so a click between them doesn't reach the view.</summary>
    private static void Backdrop(Vector2 at, Vector2 size, string id = "##tfBackdrop")
    {
        ImGui.SetCursorScreenPos(at);
        ImGui.InvisibleButton(id, size);
    }

    private void SetTransformBar(bool open)
    {
        Cfg.TransformBarOpen = open;
        plugin.SaveConfig();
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
    /// and y down (−1, 0 or 1); for a turn, x in degrees (clockwise on screen); for a size, x +1 bigger or −1 smaller.
    /// Quick steps in a row are one undo step.
    /// </summary>
    private void Transform(Layer l, TransformOp op, Vector2 d, bool fine)
    {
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
                Edit(() => l.Mirror = !l.Mirror);
                break;
            case TransformOp.FlipV:
                // Upside down is a left–right flip turned half round.
                Edit(() =>
                {
                    l.Mirror = !l.Mirror;
                    l.Rotation = MathF.IEEERemainder(l.Rotation + MathF.PI, MathF.PI * 2);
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
            case TransformOp.Size:
                var k = MathF.Pow(fine ? 1.01f : 1.05f, d.X);
                Ed.Burst(() =>
                {
                    if (l.Mode == PlacementMode.Projected)
                    {
                        l.WorldSize = Vector2.Max(l.WorldSize * k, new Vector2(0.005f));
                        l.Depth = Math.Clamp(l.Depth * k, 0.005f, 0.4f);
                    }
                    else
                        l.Size = Vector2.Max(l.Size * k, new Vector2(0.002f));
                });
                break;
            case TransformOp.Proportions:
                if (l.Image == null)
                    break;
                Edit(() =>
                {
                    if (l.Mode == PlacementMode.Projected)
                        l.WorldSize = new Vector2(l.WorldSize.X, l.WorldSize.X * l.Image.Height / l.Image.Width);
                    else
                        FitAspect(l, l.Size.X);
                });
                break;
        }
    }
}
