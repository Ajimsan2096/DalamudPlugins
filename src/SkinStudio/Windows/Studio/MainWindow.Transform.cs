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
        // A painted layer (scar, glow, shine, paint) is transformed on the body (<see cref="PaintedTransform"/>).
        var painted = PaintedMovable(l);
        var session = painted ? PaintedSession(l) : null;
        var fixedLayer = !painted && (l.Fixed || (l.Mode == PlacementMode.Uv ? l.Size == Vector2.Zero : l.WorldSize == Vector2.Zero));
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
        var moveTip = onBody || painted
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
        var deg = (painted ? session?.Angle ?? 0f : l.Rotation) * 180f / MathF.PI;
        ImGui.SetNextItemWidth(width);
        if (ImGui.DragFloat("##tfAngle", ref deg, 0.5f, -180f, 180f, "%.0f°"))
        {
            var angle = MathF.IEEERemainder(deg, 360f) * MathF.PI / 180f;
            if (painted)
                PaintedStep(l, t => t.Angle = angle);
            else
                l.Rotation = angle;
        }
        if (!painted)
            TrackEdit();
        Tooltip(T("Angle: drag, or double-click to type it.", "Ángulo: arrastra, o haz doble clic para escribirlo."));

        // Flip and straighten.
        ImGui.SetCursorScreenPos(Cell(0, 5));
        if (ToolButton("tfFlipH", FontAwesomeIcon.ArrowsAltH, T("Flip left to right (mirror)", "Voltear de izquierda a derecha (espejo)"), b, active: painted ? session?.Flip == true : l.Mirror))
            Transform(l, TransformOp.FlipH, Vector2.Zero, false);
        ImGui.SetCursorScreenPos(Cell(1, 5));
        if (ToolButton("tfFlipV", FontAwesomeIcon.ArrowsAltV, T("Flip upside down", "Voltear de arriba abajo"), b))
            Transform(l, TransformOp.FlipV, Vector2.Zero, false);
        ImGui.SetCursorScreenPos(Cell(2, 5));
        if (ToolButton("tfStraight", FontAwesomeIcon.GripLines, painted ? T("Straighten: back to its first turn", "Enderezar: vuelve a su giro del principio") : onBody ? T("Straighten: no rotation, upright", "Enderezar: sin giro, derecha") : T("Straighten: no rotation", "Enderezar: sin giro"), b))
            Transform(l, TransformOp.Straighten, Vector2.Zero, false);

        // Size.
        var sizeTip = T(" 5% (Shift: 1%). Held: keeps changing.", " 5% (Mayús: 1%). Mantenido: sigue cambiando.");
        ImGui.SetCursorScreenPos(Cell(0, 6));
        if (ToolButton("tfSmaller", FontAwesomeIcon.SearchMinus, T("Smaller", "Más pequeña") + sizeTip, b, repeat: true))
            Transform(l, TransformOp.Size, new Vector2(-1, 0), fine);
        ImGui.SetCursorScreenPos(Cell(1, 6));
        using (ImRaii.Disabled(l.Image == null || painted))
            if (ToolButton("tfAspect", FontAwesomeIcon.Expand, T("Back to the picture's own proportions", "Volver a las proporciones de la imagen"), b))
                Transform(l, TransformOp.Proportions, Vector2.Zero, false);
        ImGui.SetCursorScreenPos(Cell(2, 6));
        if (ToolButton("tfBigger", FontAwesomeIcon.SearchPlus, T("Bigger", "Más grande") + sizeTip, b, repeat: true))
            Transform(l, TransformOp.Size, new Vector2(1, 0), fine);
        disabled.Dispose();
        var backdrop = new Vector2(width, height) + new Vector2(pad * 2);
        var note = fixedLayer
            ? l.Painted
                ? T("This painted layer can't be moved here (it is repeated over the body, or on the face paint).",
                    "Esta capa pintada no se puede mover aquí (se repite por el cuerpo o está en la pintura facial).")
                : T("This layer covers the whole skin: it can't be moved or turned.",
                    "Esta capa cubre toda la piel: no se puede mover ni girar.")
            : painted && paintedProblem is { } pp && pp.Id == l.Id ? ProblemText(pp.Problem)
            : painted ? T("Moves what is painted on the body, with the layers painted with it (a scar's colour, relief and shine).",
                          "Mueve lo pintado sobre el cuerpo, junto con las capas pintadas con ella (el color, el relieve y el brillo de una cicatriz).")
            : null;
        if (note != null)
        {
            // What it does or why it is greyed out, under the bar.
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
                    l.Mirror = !l.Mirror;
                    l.Rotation = MathF.IEEERemainder(-l.Rotation, MathF.PI * 2);
                });
                break;
            case TransformOp.FlipV:
                // Upside down is a left–right flip turned half round.
                Edit(() =>
                {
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

    // ------------------------------------------------------------------ painted layers, on the body

    /// <summary>The transform in progress on a painted layer: its layers, the pictures it last wrote, and any problem met.</summary>
    private PaintedTransform? paintedTransform;
    private Guid paintedLayerId;
    private List<Layer> paintedLayers = new();
    private List<RgbaImage?> paintedShown = new();
    private (Guid Id, PaintedTransform.Problem Problem)? paintedProblem;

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
        const float Deg = MathF.PI / 180f;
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
                case TransformOp.Size:
                    t.Scale = Math.Clamp(t.Scale * MathF.Pow(fine ? 1.01f : 1.05f, d.X), 0.05f, 20f);
                    break;
            }
        });
    }

    /// <summary>Changes the transform of a painted layer (starting one when needed) and paints its layers again with it.</summary>
    private void PaintedStep(Layer l, Action<PaintedTransform> change)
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
                paintedProblem = (l.Id, problem);
                Plugin.Notify(ProblemText(problem), true);
                return;
            }
            paintedProblem = null;
            paintedTransform = t;
            paintedLayerId = l.Id;
            paintedLayers = layers;
            paintedShown = layers.Select(x => x.Image).ToList();
        }
        change(t);
        var images = t.Apply();
        Ed.Burst(() =>
        {
            for (var i = 0; i < paintedLayers.Count; i++)
                paintedLayers[i].Image = images[i];
        });
        paintedShown = images.Cast<RgbaImage?>().ToList();
        Ws.Painter.MarkChanged();
    }
}
