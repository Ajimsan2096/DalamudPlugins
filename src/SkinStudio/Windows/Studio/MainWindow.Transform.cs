using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private enum TransformOp { Move, Turn, FlipH, FlipV, Straighten }

    private enum Knob { Turn, Size, Thickness, Bend }

    private const float Deg = MathF.PI / 180f;

    private (Guid Id, Vector2 Size, float Depth) sizeStart;

    private PaintedTransform? paintedTransform;
    private Guid paintedLayerId;
    private List<Layer> paintedLayers = new();
    private List<RgbaImage?> paintedShown = new();
    private (Guid Id, PaintedTransform.Problem Problem, RgbaImage? Image)? paintedProblem;
    private bool paintedWaiting;
    private Task<RgbaImage[]>? paintedTask;
    private bool paintedUnsaved;

    public override void PostDraw()
    {
        if (mainPlace == null)
            PrepareFrame();
        showBefore = false;
        DrawMakeupWindow();
        viewDrawn = false;
        var place = mainPlace;
        mainPlace = null;
        if (place == null || !AnyMouseDown)
            FinishDrags();
        FlushPainted();
        if (place != null || makeupOpen)
            DrawPanels(place);
        if (place == null)
            mainFocused = false;
        DrawEyedropper();
    }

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

        ImGui.Dummy(Ui.S(0, 2));
        using (ImRaii.Disabled(fixedLayer || problem != null))
        {
            var gap = S(3);
            var b = MathF.Round(ImGui.GetFrameHeight() * 1.15f);
            var top = ImGui.GetCursorScreenPos();
            Vector2 Cell(int col, int row) => top + new Vector2(col * (b + gap), row * (b + gap));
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

            var from = (b + gap) * 3 + S(8);
            var wide = MathF.Floor((full - from - gap) / 2);
            void Act(string id, FontAwesomeIcon icon, string text, string tip, int col, int row, bool active, TransformOp op, Vector2 d)
            {
                ImGui.SetCursorScreenPos(top + new Vector2(from + col * (wide + gap), row * (b + gap)));
                if (LabelButton(id, icon, text, tip, new Vector2(wide, b), active))
                    Transform(l, op, d, false);
            }
            Act("tfFlipH", FontAwesomeIcon.ArrowsAltH, T("Flip H", "Voltear H"), T("Flip left to right (mirror)", "Voltear de izquierda a derecha (espejo)"), 0, 0,
                painted ? session?.Flip == true : l.Mirror, TransformOp.FlipH, Vector2.Zero);
            Act("tfFlipV", FontAwesomeIcon.ArrowsAltV, T("Flip V", "Voltear V"), T("Flip upside down", "Voltear de arriba abajo"), 1, 0, false, TransformOp.FlipV, Vector2.Zero);
            Act("tfQuarter", FontAwesomeIcon.RedoAlt, "90°", T("Turn 90° to the right", "Girar 90° a la derecha"), 0, 1, false, TransformOp.Turn, new Vector2(90, 0));
            Act("tfStraight", FontAwesomeIcon.GripLines, T("Straighten", "Enderezar"),
                painted ? T("Straighten: back to its first turn", "Enderezar: vuelve a su giro del principio") : onBody ? T("Straighten: no rotation, upright", "Enderezar: sin giro, derecha") : T("Straighten: no rotation", "Enderezar: sin giro"),
                1, 1, false, TransformOp.Straighten, Vector2.Zero);
            ImGui.SetCursorScreenPos(top);
            ImGui.Dummy(new Vector2(full, b * 2 + gap + S(4)));

            var hold = T(" − and +: small steps (Shift: smaller). Ctrl+click the slider: type it.", " − y +: pasos pequeños (Mayús: más pequeños). Ctrl+clic en el deslizador: escribirlo.");
            KnobRow(l, Knob.Turn, FontAwesomeIcon.RedoAlt, T("Rotation", "Rotación"), T("Turns it around its middle.", "La gira alrededor de su centro.") + hold,
                    -180f, 180f, "%.0f°", ImGuiSliderFlags.None, 0f, fine);
            var (min, max, format) = painted ? (10f, 400f, "%.0f%%") : onBody ? (0.5f, 100f, "%.1f cm") : (1f, 200f, "%.1f%%");
            KnobRow(l, Knob.Size, FontAwesomeIcon.ExpandAlt, T("Size", "Tamaño"),
                    (painted ? T("Bigger or smaller, keeping its shape: 100% is as it was painted.", "Más grande o más pequeña, sin cambiar su forma: 100% es como se pintó.")
                     : onBody ? T("Bigger or smaller, keeping its shape: its length on the body.", "Más grande o más pequeña, sin cambiar su forma: su largo en el cuerpo.")
                     : T("Bigger or smaller, keeping its shape: its length, as a part of the texture.", "Más grande o más pequeña, sin cambiar su forma: su largo, como parte de la textura.")) + hold,
                    min, max, format, ImGuiSliderFlags.Logarithmic, painted ? 100f : null, fine);

            var across = painted ? session?.Across == true : l.IsTall;
            var way = across ? 1 : 0;
            var side = ImGui.GetCursorPosX();
            ImGui.AlignTextToFramePadding();
            Ui.Icon(FontAwesomeIcon.RulerHorizontal, Muted);
            LineAt(side + S(25));
            ImGui.TextUnformatted(Fit(T("Long side", "Lado largo"), full * KnobColumn - S(28)));
            LineAt(side + MathF.Floor(full * KnobColumn));
            if (Ui.Segmented("tfAcross", new (FontAwesomeIcon?, string, string?)[]
                {
                    (FontAwesomeIcon.ArrowsAltH, T("Width", "Ancho"), painted
                        ? T("Shrink and bend it along its longest way", "Encoger y doblar a lo largo de su lado más largo")
                        : T("Its width is its length: that side bends, and its height shrinks", "Su ancho es su largo: ese lado se dobla y su alto se encoge")),
                    (FontAwesomeIcon.ArrowsAltV, T("Height", "Alto"), painted
                        ? T("Shrink and bend it the other way, across", "Encoger y doblar en el otro sentido, a lo ancho")
                        : T("Its height is its length: that side bends, and its width shrinks", "Su alto es su largo: ese lado se dobla y su ancho se encoge")),
                }, ref way, fill: true))
                SetAcross(l, way == 1);
            using (ImRaii.Disabled(!painted && l.Image == null))
                KnobRow(l, Knob.Thickness, FontAwesomeIcon.CompressAlt, T("Thickness", "Grosor"),
                        T("Below 100% it gets thinner, above it thicker; its length stays. 100% is its own proportions.",
                          "Por debajo del 100% se hace más fina y por encima más gruesa; su largo no cambia. 100% son sus propias proporciones.") + hold,
                        10f, 400f, "%.0f%%", ImGuiSliderFlags.Logarithmic, 100f, fine);
            KnobRow(l, Knob.Bend, FontAwesomeIcon.Rainbow, T("Bend", "Doblar"),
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
        if (note != null)
            Ui.Status(note, fixedLayer || problem != null ? StatusKind.Warning : StatusKind.Info, true);
    }

    private bool LabelButton(string id, FontAwesomeIcon icon, string text, string tooltip, Vector2 size, bool active)
    {
        var at = ImGui.GetCursorScreenPos();
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Ui.Accent, 0.55f), active)
                     .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Ui.Accent, 0.70f), active))
            clicked = ImGui.Button("##" + id, size);
        var dl = ImGui.GetWindowDrawList();
        var iconW = Ui.IconWidth(icon);
        var gap = S(5);
        var label = Fit(text, MathF.Max(S(10), size.X - iconW - gap - S(8)));
        var x = at.X + (size.X - iconW - gap - ImGui.CalcTextSize(label).X) / 2;
        var y = at.Y + (size.Y - ImGui.GetTextLineHeight()) / 2;
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            dl.AddText(new Vector2(x, y), colour, icon.ToIconString());
        dl.AddText(new Vector2(x + iconW + gap, y), colour, label);
        Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Where the controls of the placement rows begin, as a part of the width.</summary>
    private const float KnobColumn = 0.36f;

    /// <summary>One line: the name, a step less, the slider and a step more. When it was changed, its icon is the way back.</summary>
    private void KnobRow(Layer l, Knob knob, FontAwesomeIcon icon, string label, string tip, float min, float max, string format,
                         ImGuiSliderFlags flags, float? neutral, bool fine)
    {
        using var id = ImRaii.PushId((int)knob);
        var full = ImGui.GetContentRegionAvail().X;
        var value = KnobValue(l, knob);
        var b = MathF.Round(ImGui.GetFrameHeight());
        var gap = S(3);
        var column = MathF.Floor(full * KnobColumn);
        var x = ImGui.GetCursorPosX();
        if (neutral is { } zero && MathF.Abs(value - zero) >= 0.5f)
        {
            // In the place of the icon, so the row stays as wide as the others.
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##reset", new Vector2(S(22), b)))
                KnobStep(l, knob, zero);
            using (ImRaii.PushFont(UiBuilder.IconFont))
                ImGui.GetWindowDrawList().AddText(at + new Vector2(0, (b - ImGui.GetTextLineHeight()) / 2),
                                                  ImGui.GetColorU32(ImGui.IsItemHovered() ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Ui.Accent), FontAwesomeIcon.UndoAlt.ToIconString());
            Tooltip(T("Back to how it was", "Volver a como estaba"));
        }
        else
        {
            ImGui.AlignTextToFramePadding();
            Ui.Icon(icon, Muted);
        }
        LineAt(x + S(25));
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Fit(label, column - S(28)));
        Tooltip(tip);
        LineAt(x + column);
        if (ToolButton("less", FontAwesomeIcon.Minus, tip, b, repeat: true))
            KnobStep(l, knob, Stepped(-1));
        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(full - column - (b + gap) * 2 - S(6));
        value = KnobValue(l, knob);
        var changed = Ui.Slider("##value", ref value, min, max, format, flags | ImGuiSliderFlags.AlwaysClamp | ImGuiSliderFlags.NoRoundToFormat);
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
            Ed.End();
        }
        Tooltip(tip);
        LineAt(x + full - b);
        if (ToolButton("more", FontAwesomeIcon.Plus, tip, b, repeat: true))
            KnobStep(l, knob, Stepped(1));

        float Stepped(int way) => knob switch
        {
            Knob.Turn => MathF.IEEERemainder(KnobValue(l, knob) + way * (fine ? 1f : 5f), 360f),
            Knob.Bend => Math.Clamp(KnobValue(l, knob) + way * (fine ? 1f : 5f), min, max),
            _ => KnobValue(l, knob) * MathF.Pow(fine ? 1.01f : 1.05f, way),
        };
    }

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

    private float OwnThickness(Layer l)
    {
        if (l.Image is not { } img)
            return 1f;
        var tall = img.Height / (float)img.Width * (l.Mode == PlacementMode.Uv ? TextureAspect(l) : 1f);
        return l.IsTall ? 1f / tall : tall;
    }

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

    private bool ToolButton(string id, FontAwesomeIcon icon, string tooltip, float size, bool repeat = false, bool active = false)
    {
        bool clicked;
        var at = ImGui.GetCursorScreenPos();
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Ui.Accent, 0.55f), active)
                     .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(Ui.Accent, 0.70f), active))
            clicked = ImGui.Button("##" + id, new Vector2(size));
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            ImGui.GetWindowDrawList().AddText(at + (new Vector2(size) - ImGui.CalcTextSize(glyph)) / 2, ImGui.GetColorU32(ImGuiCol.Text), glyph);
        }
        Tooltip(tooltip);
        return repeat ? HeldDown() : clicked;
    }

    private bool HeldDown()
    {
        var now = DateTime.UtcNow;
        if (ImGui.IsItemActivated())
        {
            repeatNext = now + TimeSpan.FromMilliseconds(400);
            return true;
        }
        if (!ImGui.IsItemActive() || now < repeatNext)
            return false;
        repeatNext = now + TimeSpan.FromMilliseconds(50);
        return true;
    }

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
                Ed.Burst(() => l.Rotation = MathF.IEEERemainder(l.Rotation + d.X * Deg, MathF.PI * 2));
                break;
            case TransformOp.FlipH:
                Edit(() =>
                {
                    l.Bend = l.FlippedBend;
                    l.Mirror = !l.Mirror;
                    l.Rotation = MathF.IEEERemainder(-l.Rotation, MathF.PI * 2);
                });
                break;
            case TransformOp.FlipV:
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

    private bool PaintedMovable(Layer l) => l.Painted && l.Image != null && SurfacePaints(l);

    private List<Layer> PaintedTogether(Layer l)
    {
        var list = new List<Layer> { l };
        if (l.LinkId.Length > 0)
            list.AddRange(Layers.Where(o => o != l && o.Painted && o.Image != null && o.LinkId == l.LinkId && o.GroupKey == l.GroupKey));
        return list;
    }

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

    private void PaintedStep(Layer l, Action<PaintedTransform> change, bool live = false)
    {
        var t = PaintedSession(l);
        if (t == null)
        {
            SettlePainted();
            var layers = PaintedTogether(l);
            if (FootprintOf(l.GroupKey) is not { } skin)
                return;
            t = PaintedTransform.Start(skin, UvToPicture(new Projection(l)), layers.Select(x => (x.Image!, x.Kind == LayerKind.Normal)).ToList(),
                                       Vector3.UnitY, out var problem);
            if (t == null)
            {
                paintedProblem = (l.Id, problem, l.Image);
                return;
            }
            paintedProblem = null;
            paintedTransform = t;
            paintedLayerId = l.Id;
            paintedLayers = layers;
            paintedShown = layers.Select(x => x.Image).ToList();
        }
        if (live)
            Apply();
        else
            Ed.Burst(Apply);

        void Apply()
        {
            change(t);
            paintedWaiting = true;
            FlushPainted();
        }
    }

    /// <summary>Moves what is painted in the background, always from the last position asked for.</summary>
    private void FlushPainted()
    {
        if (paintedTask is { IsCompleted: true } done)
        {
            paintedTask = null;
            if (done.IsCompletedSuccessfully)
                ShowPainted(done.Result);
            else
                DiagLog.Warning(done.Exception!, "Body Studio: could not move the painting");
        }
        if (paintedTask != null)
            return;
        if (paintedWaiting)
        {
            paintedWaiting = false;
            if (paintedTransform is not { } t || Ed.Find(paintedLayerId) is not { } l || PaintedSession(l) == null)
                return;
            var copy = t.Copy();
            paintedTask = Task.Run(copy.Apply);
        }
        else if (paintedUnsaved && !AnyMouseDown)
        {
            paintedUnsaved = false;
            Ws.Save();
        }
    }

    private void ShowPainted(RgbaImage[] images)
    {
        if (Ed.Find(paintedLayerId) is not { } l || PaintedSession(l) == null)
            return;
        for (var i = 0; i < paintedLayers.Count; i++)
            paintedLayers[i].Image = images[i];
        paintedShown = images.Cast<RgbaImage?>().ToList();
        paintedUnsaved = true;
        Ed.Live();
    }

    private void SettlePainted()
    {
        while (paintedTask != null || paintedWaiting)
        {
            if (paintedTask is { } running)
                Task.WhenAny(running).Wait();
            FlushPainted();
        }
    }
}
