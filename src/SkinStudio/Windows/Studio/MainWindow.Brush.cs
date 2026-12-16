using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The eraser and the brush: they paint the selected layer's mask (what part of its picture shows), on the flat
/// texture or on the body in 3D. The picture itself is never changed; "Show all again" undoes every stroke at once.
/// </summary>
internal sealed partial class MainWindow
{
    private enum Tool { Move, Erase, Restore }
    private Tool tool = Tool.Move;

    private MaskStroke? stroke;
    private Layer? strokeLayer;
    private Projection strokeProjection;
    private Vector2 lastBrushMouse = new(float.NaN);

    /// <summary>The eraser or the brush is in hand and the selected layer has a picture to paint on.</summary>
    private bool Painting => tool != Tool.Move && Ed.Selected is { Image: not null };

    private float BrushPixels => S(Cfg.BrushSize);

    // ------------------------------------------------------------------ panel

    private void DrawTools(Layer l)
    {
        var toolsStart = ImGui.GetCursorScreenPos();
        Ui.Section(T("Eraser and brush", "Borrador y pincel"), FontAwesomeIcon.PaintBrush,
                   right: l.Mask is { IsFull: false } ? T("· part hidden", "· parte oculta") : null);
        ToolButton(Tool.Move, FontAwesomeIcon.ArrowsAlt, T("Move and place (V)", "Mover y colocar (V)"));
        ImGui.SameLine();
        ToolButton(Tool.Erase, FontAwesomeIcon.Eraser, T("Eraser (E): hides part of the picture. Nothing is lost: the brush brings it back.",
                                                         "Borrador (E): oculta parte de la imagen. No se pierde nada: el pincel la recupera."));
        ImGui.SameLine();
        ToolButton(Tool.Restore, FontAwesomeIcon.PaintBrush, T("Brush (B): brings back what the eraser hid.",
                                                               "Pincel (B): recupera lo que ocultó el borrador."));
        if (l.Mask is { } m && !m.IsFull)
        {
            ImGui.SameLine();
            if (Ui.Button(FontAwesomeIcon.Undo, T("Show all again", "Mostrar todo")))
            {
                Ed.Begin();
                l.Mask = null;
                Ed.End();
            }
            Tooltip(T("Brings back everything the eraser hid on this layer.", "Recupera todo lo que el borrador ocultó en esta capa."));
        }

        if (tool != Tool.Move)
        {
            var w = S(200);
            var size = Cfg.BrushSize;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(T("Brush size", "Tamaño del pincel"), ref size, 2f, 300f, "%.0f px", ImGuiSliderFlags.Logarithmic))
                Cfg.BrushSize = size;
            if (ImGui.IsItemDeactivatedAfterEdit())
                plugin.SaveConfig();
            Tooltip(T("[ and ] also change it.", "[ y ] también lo cambian."));
            var soft = Cfg.BrushSoftness;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(T("Softness", "Suavidad"), ref soft, 0f, 1f, "%.2f"))
                Cfg.BrushSoftness = soft;
            if (ImGui.IsItemDeactivatedAfterEdit())
                plugin.SaveConfig();
            Tooltip(T("0: a hard edge. 1: fades from the centre out.", "0: borde duro. 1: se difumina desde el centro."));
            var strength = Cfg.BrushStrength;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(T("Strength", "Fuerza"), ref strength, 0.05f, 1f, "%.2f"))
                Cfg.BrushStrength = strength;
            if (ImGui.IsItemDeactivatedAfterEdit())
                plugin.SaveConfig();
            Tooltip(T("How much one stroke erases or brings back. Lower it to fade parts of the tattoo little by little.",
                      "Cuánto borra o recupera cada trazo. Bájala para ir desvaneciendo partes del tatuaje poco a poco."));
            Ui.Hint(l.Mode == PlacementMode.Uv
                ? T("Paint over the layer on the texture or on the body.", "Pinta sobre la capa en la textura o en el cuerpo.")
                : T("Paint over the layer on the body (3D view).", "Pinta sobre la capa en el cuerpo (vista 3D)."));
        }
        Spot("left.tools", toolsStart);
    }

    private void ToolButton(Tool t, FontAwesomeIcon icon, string tip)
    {
        if (Ui.IconButton("tool" + (int)t, icon, tip, tool == t))
            tool = t;
    }

    private void BrushShortcuts()
    {
        if (ImGui.IsKeyPressed(ImGuiKey.V))
            tool = Tool.Move;
        else if (ImGui.IsKeyPressed(ImGuiKey.E))
            tool = Tool.Erase;
        else if (ImGui.IsKeyPressed(ImGuiKey.B))
            tool = Tool.Restore;
        else if (ImGui.IsKeyPressed(ImGuiKey.LeftBracket))
        {
            Cfg.BrushSize = MathF.Max(2f, Cfg.BrushSize / 1.2f);
            plugin.SaveConfig();
        }
        else if (ImGui.IsKeyPressed(ImGuiKey.RightBracket))
        {
            Cfg.BrushSize = MathF.Min(300f, Cfg.BrushSize * 1.2f);
            plugin.SaveConfig();
        }
    }

    // ------------------------------------------------------------------ strokes

    private void BeginStroke(Layer l, Projection projection)
    {
        Ed.Begin();
        // A new mask object for the stroke: the one before it stays with the undo step.
        // A layer repeated over the body is erased on its skin's texture, not on its (repeating) picture.
        var size = l.Tiled && Ws.Group(l.GroupKey)?.TextureFor(l.Kind)?.Image is { } tex ? (tex.Width, tex.Height) : (l.Image!.Width, l.Image.Height);
        var mask = l.Mask?.Clone() ?? LayerMask.For(size.Item1, size.Item2);
        l.Mask = mask;
        stroke = new MaskStroke(mask, tool == Tool.Erase, Cfg.BrushStrength, 1f - Cfg.BrushSoftness);
        strokeLayer = l;
        strokeProjection = projection;
        lastBrushMouse = new Vector2(float.NaN);
    }

    private void StrokeTo(Vector2 st, Vector2 radius)
    {
        if (stroke != null && stroke.To(st, radius))
            Ws.Painter.MarkChanged();
    }

    private void EndStroke()
    {
        if (stroke == null)
            return;
        stroke = null;
        strokeLayer = null;
        Ed.End();
    }

    /// <summary>The brush's outline under the mouse.</summary>
    private void DrawBrushCursor(ImDrawListPtr dl, Vector2 mouse)
    {
        var col = tool == Tool.Erase ? 0xFF7F7FFFu : 0xFF7FFF9Fu;
        dl.AddCircle(mouse, BrushPixels, 0xA0000000, 48, S(3));
        dl.AddCircle(mouse, BrushPixels, col, 48, S(1.5f));
        if (Cfg.BrushSoftness > 0.05f)
            dl.AddCircle(mouse, BrushPixels * (1f - Cfg.BrushSoftness), col & 0x80FFFFFF, 48, S(1));
        ImGui.SetMouseCursor(ImGuiMouseCursor.None);
    }

    // ------------------------------------------------------------------ flat texture

    /// <summary>Paints the selected flat layer on the texture view. True when the mouse is the brush's.</summary>
    private bool PaintOnCanvas(Layer sel, bool hovered, Vector2 mouse, ImDrawListPtr dl)
    {
        var projection = new Projection(sel);
        var r = BrushPixels / MathF.Max(texScreenSize.X, 1f);
        var radius = new Vector2(r / MathF.Max(sel.Size.X, 1e-6f), r / MathF.Max(sel.Size.Y, 1e-6f));
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            BeginStroke(sel, projection);
            drag = Drag.Paint;
        }
        if (drag == Drag.Paint)
        {
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || strokeLayer != sel)
            {
                EndStroke();
                drag = Drag.None;
            }
            else if (mouse != lastBrushMouse)
            {
                projection.Map(ToUv(mouse), default, default, out var st, out _);
                StrokeTo(st, radius);
                lastBrushMouse = mouse;
            }
        }
        if (hovered || drag == Drag.Paint)
            DrawBrushCursor(dl, mouse);
        return true;
    }

    // ------------------------------------------------------------------ body

    /// <summary>The frame pixel under the mouse.</summary>
    private bool FramePixel(Vector2 mouse, Vector2 origin, Vector2 avail, out int x, out int y)
    {
        x = y = -1;
        if (frame == null)
            return false;
        var px = (mouse - origin) / avail * new Vector2(frame.Width, frame.Height);
        x = (int)px.X;
        y = (int)px.Y;
        return x >= 0 && y >= 0 && x < frame.Width && y < frame.Height && frame.Hit[y * frame.Width + x];
    }

    /// <summary>The projection a stroke paints through on the body (a wrapped layer finds its limb once).</summary>
    private Projection BodyProjection(Layer l)
    {
        if (l.Mode == PlacementMode.Projected && l.Wrap && Ws.Scan is { } scan)
            return new Projection(l, LimbFit.Fit(l.Origin, l.Direction, scan.Groups.SelectMany(g => g.Surfaces)));
        return new Projection(l);
    }

    /// <summary>Where the brush is on the layer's picture, and its radius there; false when it is not on the layer's skin.</summary>
    private bool BrushOnBody(Layer l, Projection projection, Vector2 mouse, Vector2 origin, Vector2 avail, out Vector2 st, out Vector2 radius)
    {
        st = radius = default;
        if (frame == null || !FramePixel(mouse, origin, avail, out var x, out var y))
            return false;
        var o = y * frame.Width + x;
        var framePixels = BrushPixels * frame.Height / MathF.Max(avail.Y, 1f);
        if (l.Mode == PlacementMode.Projected)
        {
            var p = frame.Position[o];
            if (!projection.Map(default, p, frame.Normal[o], out st, out _))
                return false;
            var depth = MathF.Max(0.01f, Vector3.Dot(p - frame.Camera.Position, frame.Camera.Forward));
            var world = framePixels * depth / frame.Camera.Focal(frame.Height);
            radius = new Vector2(world / MathF.Max(l.WorldSize.X, 1e-6f), world / MathF.Max(l.WorldSize.Y, 1e-6f));
            return true;
        }
        // A flat layer: only on its own skin, through the texture position under the mouse.
        if (Ws.Scan is not { } scan || scan.Groups.FindIndex(g => g.Key == l.GroupKey) != frame.Skin[o])
            return false;
        var uv = frame.Uv[o];
        projection.Map(uv, default, default, out st, out _);
        // Texture units per frame pixel, from a neighbouring pixel on the same part.
        var perPixel = 0f;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            int nx = x + dx, ny = y + dy;
            if (nx < 0 || ny < 0 || nx >= frame.Width || ny >= frame.Height)
                continue;
            var n = ny * frame.Width + nx;
            if (!frame.Hit[n] || frame.Skin[n] != frame.Skin[o])
                continue;
            var d = Vector2.Distance(frame.Uv[n], uv);
            if (d < 0.02f)
                perPixel = MathF.Max(perPixel, d);
        }
        if (perPixel <= 0)
            perPixel = 1f / 2048;
        var r = framePixels * perPixel;
        radius = new Vector2(r / MathF.Max(l.Size.X, 1e-6f), r / MathF.Max(l.Size.Y, 1e-6f));
        return true;
    }
}
