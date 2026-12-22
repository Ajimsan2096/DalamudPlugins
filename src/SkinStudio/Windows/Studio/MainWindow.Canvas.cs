using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Textures.TextureWraps;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private static readonly Dictionary<BodySlot, uint> SlotColors = new()
    {
        [BodySlot.Body] = 0xC0FFC070,  // ABGR in bytes: light blue
        [BodySlot.Hands] = 0xC070E0FF, // orange
        [BodySlot.Legs] = 0xC090FF90,  // green
        [BodySlot.Feet] = 0xC0FF90E0,  // pink
        [BodySlot.Other] = 0xC0C0C0C0,
        [BodySlot.Face] = 0xC070F0F0,  // yellow
        [BodySlot.FacePaint] = 0xC0F080F0, // violet
    };

    // Displayed texture and UV layout, rebuilt when the skin, the view or the painted result changes.
    private IDalamudTextureWrap? display;
    private (string? Group, LayerKind Kind, MaskChannel Channel, object? Source) displayKey;
    private IDalamudTextureWrap? wire;
    private string? wireKey;
    private readonly Dictionary<Guid, (RgbaImage Image, LayerMask? Mask, int MaskRevision, IDalamudTextureWrap Wrap)> pictures = new();

    // View: zoom 1 = the texture fits; pan = texture point at the centre of the canvas.
    private float zoom = 1f;
    private Vector2 pan = new(0.5f, 0.5f);

    private enum Drag { None, Move, Scale, Rotate, Pan, Paint }
    private Drag drag;
    private Vector2 dragStartUv, dragStartCenter, dragStartSize, dragStartMouse;
    private float dragStartRotation;
    /// <summary>The handle being dragged to resize (see <see cref="UvBox.HandleSigns"/>).</summary>
    private int dragHandle;

    /// <summary>How close (screen pixels) a layer must come to a snap line to jump onto it.</summary>
    private static float SnapPixels => S(8);
    /// <summary>Lines (texture coordinates) the layer being dragged has snapped to: drawn while dragging.</summary>
    private readonly List<(bool Vertical, float At)> snapGuides = new();

    // Canvas geometry of the current frame.
    private Vector2 canvasCenter, texScreenSize;

    private void DisposeCanvas()
    {
        display?.Dispose();
        wire?.Dispose();
        colourTop?.Dispose();
        foreach (var p in pictures.Values)
            p.Wrap.Dispose();
        pictures.Clear();
    }

    private Vector2 ToScreen(Vector2 uv) => canvasCenter + (uv - pan) * texScreenSize;
    private Vector2 ToUv(Vector2 screen) => pan + (screen - canvasCenter) / texScreenSize;

    /// <summary>The texture point at the middle of the canvas (where new layers go).</summary>
    private Vector2 ViewCenter() => Vector2.Clamp(pan, new Vector2(0.1f), new Vector2(0.9f));

    private void DrawCanvas()
    {
        var group = CurrentGroup;
        var avail = ImGui.GetContentRegionAvail();
        var origin = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, origin + avail, 0xFF202020);
        if (group == null)
        {
            DrawEmptyView(origin, avail);
            return;
        }
        PrunePictures();

        var tex = group.TextureFor(viewKind) ?? group.Diffuse ?? group.Normal;
        if (tex == null)
            return;
        UpdateDisplay(group, tex);

        var aspect = tex.Image.Width / (float)tex.Image.Height;
        var fit = MathF.Min(avail.X / aspect, avail.Y);
        texScreenSize = new Vector2(fit * aspect, fit) * zoom;
        UpdateWire(group);
        canvasCenter = origin + avail / 2;

        ImGui.PushClipRect(origin, origin + avail, true);
        var p0 = ToScreen(Vector2.Zero);
        var p1 = ToScreen(Vector2.One);
        if (display != null)
            dl.AddImage(display.Handle, p0, p1);
        // Relief and shine: the colour painted on this skin over them, to trace it; guides in every view.
        if (viewKind != LayerKind.Color && Cfg.ColourOnTop && ColourOverlayFor(group) is { } colourOnTop)
            dl.AddImage(colourOnTop.Handle, p0, p1, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, Math.Clamp(Cfg.ColourOnTopOpacity, 0.1f, 1f))));
        DrawGuides(dl, group);
        if (Cfg.ShowWireframe && wire != null)
            dl.AddImage(wire.Handle, p0, p1, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, Math.Clamp(Cfg.WireOpacity, 0.1f, 1f))));
        dl.AddRect(p0, p1, 0x60FFFFFF);
        // A face with its sides split: which half is which (your character's left and right).
        if (group.SidesSplit)
        {
            var middle = ToScreen(new Vector2(0.5f, 0));
            dl.AddLine(middle, ToScreen(new Vector2(0.5f, 1)), 0x60FFFFFF);
            Side(p0.X, middle.X, T("Left side", "Lado izquierdo"));
            Side(middle.X, p1.X, T("Right side", "Lado derecho"));

            void Side(float from, float to, string text)
            {
                var x = (from + to - ImGui.CalcTextSize(text).X) / 2;
                Ui.OverlayText(dl, new Vector2(x, MathF.Max(p0.Y, origin.Y) + S(36)), text);
            }
        }

        // Layers on this skin: outlines; the selected one with handles. While the painted result is behind, the
        // selected picture (with what the eraser hid taken out) is drawn on top so moving it feels immediate. Not
        // while the eraser or the brush is in hand: the stroke itself is what changes, and the whole picture drawn
        // over it would bring back, while painting, every part already erased.
        var behind = Ws.Painter.Pending && tool == Tool.Move && drag != Drag.Paint;
        // Layers covering the whole skin (wet skin, repeated patterns) have no outline: they are not moved by hand.
        foreach (var l in Layers.Where(l => l.Visible && l.Mode == PlacementMode.Uv && l.GroupKey == group.Key && l.Size != Vector2.Zero && !l.Fixed))
        {
            var c = Projection.UvCorners(l).Select(ToScreen).ToArray();
            var selected = l.Id == Ed.SelectedId;
            if (selected && (behind || drag is Drag.Move or Drag.Scale or Drag.Rotate) && Picture(l) is { } wrap)
            {
                DrawPlaced(dl, wrap, l, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.55f)));
            }
            var off = Ws.Painter.OffSkin.Contains(l.Id) && !Ws.Painter.Pending;
            var outline = off ? Ui.OffBodyColor : selected ? Ui.HandleColor : 0x90FFFFFFu;
            if (l.Bender.Active)
            {
                // Bent: what it paints is outlined, its box (with the handles) stays faint.
                var bent = Projection.BentUvOutline(l).Select(ToScreen).ToArray();
                dl.AddPolyline(ref bent[0], bent.Length, outline, ImDrawFlags.Closed, selected ? S(2) : S(1));
                if (selected)
                    dl.AddPolyline(ref c[0], 4, (outline & 0x00FFFFFF) | 0x60000000, ImDrawFlags.Closed, S(1));
            }
            else
                dl.AddPolyline(ref c[0], 4, outline, ImDrawFlags.Closed, selected ? S(2) : S(1));
            if (selected)
            {
                foreach (var corner in c)
                {
                    dl.AddCircleFilled(corner, S(6), 0xC0000000);
                    dl.AddCircleFilled(corner, S(4.5f), Ui.HandleColor);
                }
                // Edge handles: one side at a time.
                for (var e = 0; e < 4; e++)
                {
                    var m = (c[e] + c[(e + 1) % 4]) / 2;
                    dl.AddRectFilled(m - new Vector2(S(4.5f)), m + new Vector2(S(4.5f)), 0xC0000000, S(1.5f));
                    dl.AddRectFilled(m - new Vector2(S(3)), m + new Vector2(S(3)), Ui.HandleColor, S(1));
                }
                var (handle, top) = RotationHandle(c);
                dl.AddLine(top, handle, Ui.HandleColor, S(1.5f));
                dl.AddCircleFilled(handle, S(6), 0xC0000000);
                dl.AddCircle(handle, S(6), Ui.HandleColor, 0, S(2));
            }
        }
        if (drag is Drag.Move or Drag.Scale)
            foreach (var (vertical, at) in snapGuides)
            {
                var a = ToScreen(vertical ? new Vector2(at, 0) : new Vector2(0, at));
                var b = ToScreen(vertical ? new Vector2(at, 1) : new Vector2(1, at));
                dl.AddLine(a, b, 0xFFFF7FE0, S(1.5f));
            }
        ImGui.PopClipRect();

        // Legend, zoom and help, on translucent boxes so they read on any skin.
        ImGui.SetCursorScreenPos(origin + new Vector2(S(8), S(8)));
        DrawWireControls(group);
        ImGui.NewLine();
        DrawZoomControls(origin, avail);

        // Input: after the controls drawn over the canvas, so they (submitted first) keep the mouse over them.
        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##canvasInput", Vector2.Max(avail, Vector2.One), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        HandleInput(group);
        var help = tool != Tool.Move && Ed.Selected is { Image: not null }
            ? T("Paint over the selected layer · [ ]: brush size · V: back to moving", "Pinta sobre la capa seleccionada · [ ]: tamaño del pincel · V: volver a mover")
            : T("Wheel: zoom · Right/middle drag: move the view · Drag a layer: move (Alt: no snapping) · Corners: size (Shift: free, Ctrl: centre) · Circle: turn · Double-click: fit",
                "Rueda: zoom · Arrastrar con derecho/central: mover la vista · Arrastrar una capa: moverla (Alt: sin ajustar) · Esquinas: tamaño (Mayús: libre, Ctrl: centro) · Círculo: girar · Doble clic: encajar");
        Ui.OverlayText(dl, origin + new Vector2(S(10), avail.Y - ImGui.GetTextLineHeight() - S(8)), Fit(help, avail.X - S(24)));
    }

    /// <summary>
    /// Over the texture: the UV layout on or off (G), its strength, and each part's layout ticked on or off in the
    /// legend, so a tattoo can be seen without the lines over it.
    /// </summary>
    private void DrawWireControls(SkinGroup group)
    {
        var on = Cfg.ShowWireframe;
        if (Ui.ChipToggle("wireAll", T("Grid", "Malla"), Ui.Ink, on,
                          T("Show or hide the UV layout over the texture (G). Right-click: how strong it shows.",
                            "Muestra u oculta el mapa UV sobre la textura (G). Clic derecho: con qué intensidad se ve.")))
            ToggleWire();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("wireOpacity");
        using (var popup = ImRaii.Popup("wireOpacity"))
            if (popup)
            {
                var opacity = Cfg.WireOpacity;
                ImGui.SetNextItemWidth(S(160));
                if (ImGui.SliderFloat(T("Grid strength", "Intensidad de la malla"), ref opacity, 0.1f, 1f, "%.2f"))
                    Cfg.WireOpacity = opacity;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
            }
        if (viewKind != LayerKind.Color && group.Diffuse != null)
        {
            ImGui.SameLine(0, S(4));
            if (Ui.ChipToggle("colourTop", T("Colour on top", "Color encima"), Ui.Ink, Cfg.ColourOnTop,
                              T("Show what the colour layers paint on this skin over its relief or shine, to trace it (a tattoo, a photo of a wound, a scar's colour). Only in this window. Right-click: how strong it shows.",
                                "Muestra lo que pintan las capas de color en esta piel encima de su relieve o brillo, para calcarlo (un tatuaje, la foto de una herida, el color de una cicatriz). Solo en esta ventana. Clic derecho: con qué intensidad se ve.")))
            {
                Cfg.ColourOnTop = !Cfg.ColourOnTop;
                plugin.SaveConfig();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                ImGui.OpenPopup("colourTopOpacity");
            using var popup = ImRaii.Popup("colourTopOpacity");
            if (popup)
            {
                var opacity = Cfg.ColourOnTopOpacity;
                ImGui.SetNextItemWidth(S(160));
                if (ImGui.SliderFloat(T("Colour strength", "Intensidad del color"), ref opacity, 0.1f, 1f, "%.2f"))
                    Cfg.ColourOnTopOpacity = opacity;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
            }
        }
        if (!on)
            return;
        foreach (var slot in group.Slots)
        {
            ImGui.SameLine(0, S(4));
            var shown = !Cfg.HiddenWireSlots.Contains(slot);
            if (Ui.ChipToggle("wire" + slot, SlotName(slot), SlotColor(slot), shown,
                              T("Click to show or hide this part's lines.", "Haz clic para mostrar u ocultar las líneas de esta parte.")))
            {
                if (shown)
                    Cfg.HiddenWireSlots.Add(slot);
                else
                    Cfg.HiddenWireSlots.Remove(slot);
                plugin.SaveConfig();
            }
        }
    }

    // The colour painted on the skin in hand, drawn over its relief or shine (see ColourOverlay): made in the
    // background each time the painted colour changes; the last one stays shown meanwhile.
    private IDalamudTextureWrap? colourTop;
    private object? colourTopKey;
    private System.Threading.Tasks.Task<RgbaImage>? colourTopTask;
    private object? colourTopTaskKey;

    private IDalamudTextureWrap? ColourOverlayFor(SkinGroup group)
    {
        if (group.Diffuse is not { } diffuse || Ws.Painter.PaintedDisplay(diffuse) is not { } painted)
            return null;
        if (ReferenceEquals(colourTopKey, painted))
            return colourTop;
        if (colourTopTask is { IsCompleted: true } done)
        {
            if (done.IsCompletedSuccessfully)
            {
                var img = done.Result;
                colourTop?.Dispose();
                colourTop = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio colour on top");
                colourTopKey = colourTopTaskKey;
            }
            colourTopTask = null;
            if (ReferenceEquals(colourTopKey, painted))
                return colourTop;
        }
        if (colourTopTask == null)
        {
            var before = Ws.Painter.Original(diffuse);
            colourTopTaskKey = painted;
            colourTopTask = System.Threading.Tasks.Task.Run(() => ColourOverlay.Changes(before, painted));
        }
        // Still the overlay of another skin: nothing until this one is ready.
        return colourTopKey is RgbaImage shown && shown.Width == painted.Width && shown.Height == painted.Height ? colourTop : null;
    }

    /// <summary>Guide layers (<see cref="Layer.Guide"/>) on this skin: drawn over the texture only, never painted.</summary>
    private void DrawGuides(ImDrawListPtr dl, SkinGroup group)
    {
        foreach (var l in Layers.Where(l => l.Visible && l.IsGuide && l.GroupKey == group.Key && l.Size != Vector2.Zero))
        {
            if (Picture(l) is not { } wrap)
                continue;
            DrawPlaced(dl, wrap, l, ImGui.GetColorU32(l.Tint with { W = Math.Clamp(l.Opacity * l.Tint.W, 0.05f, 1f) }));
        }
    }

    /// <summary>A flat layer's picture where it is on the texture: in one piece, or in strips along its bend.</summary>
    private void DrawPlaced(ImDrawListPtr dl, IDalamudTextureWrap wrap, Layer l, uint col)
    {
        var projection = new Projection(l);
        var strips = l.Bender.Active ? 32 : 1;
        for (var i = 0; i < strips; i++)
        {
            float a = i / (float)strips, b = (i + 1) / (float)strips;
            Vector2 t0 = l.IsTall ? new(0, a) : new(a, 0), t1 = l.IsTall ? new(1, a) : new(b, 0),
                    t2 = l.IsTall ? new(1, b) : new(b, 1), t3 = l.IsTall ? new(0, b) : new(a, 1);
            dl.AddImageQuad(wrap.Handle, At(t0), At(t1), At(t2), At(t3), t0, t1, t2, t3, col);
        }

        Vector2 At(Vector2 st) => ToScreen(projection.ToUv(st));
    }

    private void ToggleWire()
    {
        Cfg.ShowWireframe = !Cfg.ShowWireframe;
        plugin.SaveConfig();
    }

    /// <summary>Zoom out, the zoom in percent (click: fit) and zoom in, at the top right of the canvas.</summary>
    private void DrawZoomControls(Vector2 origin, Vector2 avail)
    {
        var label = $"{zoom * 100:F0}%";
        var bw = Ui.IconButtonWidth(FontAwesomeIcon.SearchMinus);
        var lw = ImGui.CalcTextSize("2400%").X + ImGui.GetStyle().FramePadding.X * 2;
        var spacing = S(2);
        ImGui.SetCursorScreenPos(new Vector2(origin.X + avail.X - bw * 2 - lw - spacing * 2 - S(8), origin.Y + S(6)));
        using var sp = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(spacing, 0));
        using var bg = ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.06f, 0.06f, 0.06f, 0.75f));
        if (Ui.IconButton("zoomOut", FontAwesomeIcon.SearchMinus, T("Zoom out", "Alejar")))
            ZoomAround(canvasCenter, 1 / 1.25f);
        ImGui.SameLine();
        if (ImGui.Button(label + "##zoom", new Vector2(lw, 0)))
        {
            zoom = 1f;
            pan = new Vector2(0.5f, 0.5f);
        }
        Tooltip(T("Fit the texture (double-click on an empty spot does it too)", "Encajar la textura (también con doble clic en un sitio vacío)"));
        ImGui.SameLine();
        if (Ui.IconButton("zoomIn", FontAwesomeIcon.SearchPlus, T("Zoom in", "Acercar")))
            ZoomAround(canvasCenter, 1.25f);
    }

    private void ZoomAround(Vector2 screen, float factor)
    {
        var before = ToUv(screen);
        var newZoom = Math.Clamp(zoom * factor, 0.5f, 24f);
        texScreenSize *= newZoom / zoom;
        zoom = newZoom;
        pan = before - (screen - canvasCenter) / texScreenSize;
    }

    /// <summary>The canvas before a body is read: what to do, centred.</summary>
    private void DrawEmptyView(Vector2 origin, Vector2 avail)
    {
        var lines = Ws.Scanning
            ? new[] { T("Reading your body…", "Leyendo tu cuerpo…") }
            : new[]
            {
                T("Start by reading your body", "Empieza leyendo tu cuerpo"),
                T("Take off your gear (or wear your body mod's smallclothes),", "Quítate el equipo (o ponte la ropa interior de tu mod de cuerpo)"),
                T("then press “Read my body” at the top.", "y pulsa “Leer mi cuerpo” arriba."),
            };
        var icon = Ws.Scanning ? FontAwesomeIcon.HourglassHalf : FontAwesomeIcon.Child;
        var dl = ImGui.GetWindowDrawList();
        var y = origin.Y + avail.Y / 2 - S(60);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var iconText = icon.ToIconString();
            var size = ImGui.CalcTextSize(iconText);
            dl.AddText(UiBuilder.IconFont, UiBuilder.IconFont.FontSize * 2.5f, new Vector2(origin.X + avail.X / 2 - size.X * 1.25f, y), ImGui.GetColorU32(Ui.Accent with { W = 0.8f }), iconText);
        }
        y += S(60);
        for (var i = 0; i < lines.Length; i++)
        {
            var size = ImGui.CalcTextSize(lines[i]);
            dl.AddText(new Vector2(origin.X + (avail.X - size.X) / 2, y), ImGui.GetColorU32(i == 0 ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted), lines[i]);
            y += ImGui.GetTextLineHeightWithSpacing();
        }
    }

    /// <summary>Picture textures of layers that are gone (deleted, undone) are released.</summary>
    private void PrunePictures()
    {
        if (pictures.Count <= Layers.Count)
            return;
        foreach (var id in pictures.Keys.Where(id => Layers.All(l => l.Id != id)).ToList())
            if (pictures.Remove(id, out var p))
                p.Wrap.Dispose();
    }

    private (Vector2 Handle, Vector2 Top) RotationHandle(Vector2[] c)
    {
        var top = (c[0] + c[1]) / 2;
        var dir = top - (c[2] + c[3]) / 2;
        dir = dir.LengthSquared() > 1e-6f ? Vector2.Normalize(dir) : new Vector2(0, -1);
        return (top + dir * S(22), top);
    }

    private void HandleInput(SkinGroup group)
    {
        var io = ImGui.GetIO();
        var mouse = io.MousePos;
        var hovered = ImGui.IsItemHovered();
        var sel = Ed.Selected;
        if (sel != null && (sel.Mode != PlacementMode.Uv || sel.GroupKey != group.Key || sel.Size == Vector2.Zero))
            sel = null;
        // A layer covering the whole skin can be painted with the eraser and brush, but not moved.
        var movable = sel is { Fixed: false } ? sel : null;

        if (hovered && io.MouseWheel != 0)
            ZoomAround(mouse, MathF.Pow(1.15f, io.MouseWheel)); // the texture point under the mouse stays under it
        // Double-click on an empty spot (not on a layer): fit the texture.
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && tool == Tool.Move &&
            !Layers.Any(l => l.Visible && l.Mode == PlacementMode.Uv && l.GroupKey == group.Key && l.Size != Vector2.Zero && !l.Fixed && UvBox.Inside(l, ToUv(mouse))))
        {
            zoom = 1f;
            pan = new Vector2(0.5f, 0.5f);
        }

        if (hovered && (ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)))
        {
            drag = Drag.Pan;
            dragStartMouse = mouse;
            dragStartUv = pan;
        }
        if (drag == Drag.Pan)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Right) || ImGui.IsMouseDown(ImGuiMouseButton.Middle))
                pan = dragStartUv - (mouse - dragStartMouse) / texScreenSize;
            else
                drag = Drag.None;
            return;
        }

        if (tool != Tool.Move && (sel is { Image: not null } || drag == Drag.Paint))
        {
            if (sel is { Image: not null } painted)
                PaintOnCanvas(painted, hovered, mouse, ImGui.GetWindowDrawList());
            else
            {
                EndStroke();
                drag = Drag.None;
            }
            return;
        }

        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var uv = ToUv(mouse);
            drag = Drag.None;
            sel = movable;
            if (sel != null)
            {
                var c = Projection.UvCorners(sel).Select(ToScreen).ToArray();
                var (handle, _) = RotationHandle(c);
                var resize = HandleAt(sel, mouse);
                if (Vector2.Distance(mouse, handle) <= S(9))
                    drag = Drag.Rotate;
                else if (resize >= 0)
                {
                    drag = Drag.Scale;
                    dragHandle = resize;
                }
                else if (UvBox.Inside(sel, uv))
                    drag = Drag.Move;
            }
            if (drag == Drag.None)
            {
                // Pick the topmost layer under the mouse.
                var hit = Layers.LastOrDefault(l => l.Visible && l.Mode == PlacementMode.Uv && l.GroupKey == group.Key && l.Size != Vector2.Zero && !l.Fixed && UvBox.Inside(l, uv));
                if (hit != null)
                {
                    Ed.SelectedId = hit.Id;
                    sel = hit;
                    drag = Drag.Move;
                }
            }
            if (drag != Drag.None && sel != null)
            {
                Ed.Begin();
                dragStartUv = uv;
                dragStartMouse = mouse;
                dragStartCenter = sel.Center;
                dragStartSize = sel.Size;
                dragStartRotation = sel.Rotation;
            }
        }

        if (drag is Drag.Move or Drag.Scale or Drag.Rotate)
        {
            if (sel == null)
            {
                drag = Drag.None;
                return;
            }
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                drag = Drag.None;
                Ed.End();
                return;
            }
            var uv = ToUv(mouse);
            var snap = Cfg.Snap && !io.KeyAlt;
            snapGuides.Clear();
            switch (drag)
            {
                case Drag.Move:
                    sel.Center = dragStartCenter + (uv - dragStartUv);
                    if (snap)
                        SnapMove(sel, group);
                    break;
                case Drag.Scale:
                {
                    var mode = io.KeyCtrl ? (io.KeyShift ? ScaleMode.CenteredFree : ScaleMode.Centered) : io.KeyShift ? ScaleMode.Free : ScaleMode.Anchored;
                    if (mode == ScaleMode.Centered && UvBox.IsCorner(dragHandle))
                    {
                        // Ctrl on a corner: both sides grow alike around the centre, by the distance from it.
                        var start = Vector2.Distance(ToScreen(dragStartCenter), dragStartMouse);
                        var now = Vector2.Distance(ToScreen(dragStartCenter), mouse);
                        if (start > 1)
                        {
                            var k = now / start;
                            if (snap)
                                k = SnapScale(sel, group, k);
                            sel.Size = Vector2.Max(dragStartSize * k, new Vector2(UvBox.MinSize));
                        }
                        break;
                    }
                    var (center, size) = UvBox.Resize(dragStartCenter, dragStartSize, sel.Rotation, dragHandle, uv, mode);
                    if (snap)
                        snapGuides.AddRange(UvBox.SnapResize(ref center, ref size, sel.Rotation, dragHandle, mode, x => SnapLines(sel, group, x),
                                                             new Vector2(SnapPixels) / Vector2.Max(texScreenSize, Vector2.One)));
                    sel.Center = center;
                    sel.Size = size;
                    break;
                }
                case Drag.Rotate:
                {
                    var centre = ToScreen(dragStartCenter);
                    var a0 = MathF.Atan2(dragStartMouse.Y - centre.Y, dragStartMouse.X - centre.X);
                    var a1 = MathF.Atan2(mouse.Y - centre.Y, mouse.X - centre.X);
                    var angle = dragStartRotation + (a1 - a0);
                    if (io.KeyShift) // steps of 15°
                        angle = MathF.Round(angle / (MathF.PI / 12)) * (MathF.PI / 12);
                    else if (snap) // straight within 3°
                    {
                        var right = MathF.Round(angle / (MathF.PI / 2)) * (MathF.PI / 2);
                        if (MathF.Abs(angle - right) < 3f * MathF.PI / 180f)
                            angle = right;
                    }
                    sel.Rotation = MathF.IEEERemainder(angle, MathF.PI * 2);
                    break;
                }
            }
            Ed.Live();
        }

        if (hovered && drag == Drag.None && sel != null)
        {
            var c = Projection.UvCorners(sel).Select(ToScreen).ToArray();
            var (handle, _) = RotationHandle(c);
            if (Vector2.Distance(mouse, handle) <= S(9))
                ImGui.SetTooltip(T("Turn (Shift: steps of 15°)", "Girar (Mayús: pasos de 15°)"));
            else if (HandleAt(sel, mouse) is var h and >= 0)
            {
                ImGui.SetMouseCursor(ResizeCursor(sel, h));
                ImGui.SetTooltip(UvBox.IsCorner(h)
                    ? T("Size (keeps its proportions) · Shift: free · Ctrl: around the centre", "Tamaño (mantiene sus proporciones) · Mayús: libre · Ctrl: desde el centro")
                    : T("Width or height · Ctrl: around the centre", "Ancho o alto · Ctrl: desde el centro"));
            }
            else if (UvBox.Inside(sel, ToUv(mouse)))
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
    }

    // ------------------------------------------------------------------ snapping

    private static Vector2 HalfBox(Layer l, Vector2 size) => UvBox.HalfBox(l.Rotation, size);

    /// <summary>The resize handle under the mouse (corners first), or −1.</summary>
    private int HandleAt(Layer l, Vector2 mouse)
    {
        var h = UvBox.Handles(l.Center, l.Size, l.Rotation);
        for (var i = 0; i < h.Length; i++)
            if (Vector2.Distance(mouse, ToScreen(h[i])) <= S(i < 4 ? 8 : 7))
                return i;
        return -1;
    }

    /// <summary>The arrow cursor that points the way a handle drags, on screen.</summary>
    private ImGuiMouseCursor ResizeCursor(Layer l, int handle)
    {
        var d = ToScreen(UvBox.Handles(l.Center, l.Size, l.Rotation)[handle]) - ToScreen(l.Center);
        var angle = MathF.Atan2(d.Y, d.X) * 180f / MathF.PI;
        var a = ((angle % 180f) + 180f) % 180f; // 0–180, direction without its sign
        return a < 22.5f || a >= 157.5f ? ImGuiMouseCursor.ResizeEw
             : a < 67.5f ? ImGuiMouseCursor.ResizeNwse
             : a < 112.5f ? ImGuiMouseCursor.ResizeNs
             : ImGuiMouseCursor.ResizeNesw;
    }

    /// <summary>Lines a layer snaps to along one axis: the texture's edges and centre, and the edges and centres of the other layers on the skin.</summary>
    private List<float> SnapLines(Layer sel, SkinGroup group, bool x)
    {
        var lines = new List<float> { 0f, 0.5f, 1f };
        foreach (var l in Layers)
        {
            if (l.Id == sel.Id || !l.Visible || l.Mode != PlacementMode.Uv || l.GroupKey != group.Key || l.Size == Vector2.Zero)
                continue;
            var h = HalfBox(l, l.Size);
            var c = x ? l.Center.X : l.Center.Y;
            var e = x ? h.X : h.Y;
            lines.Add(c - e);
            lines.Add(c);
            lines.Add(c + e);
        }
        return lines;
    }

    /// <summary>Moves the layer so its nearest edge or centre lies on a snap line, on each axis, when one is close.</summary>
    private void SnapMove(Layer sel, SkinGroup group)
    {
        var h = HalfBox(sel, sel.Size);
        for (var axis = 0; axis < 2; axis++)
        {
            var x = axis == 0;
            var pixels = x ? texScreenSize.X : texScreenSize.Y;
            var centre = x ? sel.Center.X : sel.Center.Y;
            var half = x ? h.X : h.Y;
            float best = SnapPixels / Math.Max(pixels, 1f), shift = 0, line = 0;
            var found = false;
            foreach (var t in SnapLines(sel, group, x))
                foreach (var o in new[] { -half, 0f, half })
                {
                    var d = t - (centre + o);
                    if (MathF.Abs(d) < best)
                    {
                        best = MathF.Abs(d);
                        shift = d;
                        line = t;
                        found = true;
                    }
                }
            if (!found)
                continue;
            sel.Center = x ? sel.Center with { X = centre + shift } : sel.Center with { Y = centre + shift };
            snapGuides.Add((x, line));
        }
    }

    /// <summary>The size factor (from the size at the start of the drag) that puts an edge on a snap line, when one is close.</summary>
    private float SnapScale(Layer sel, SkinGroup group, float k)
    {
        var h0 = HalfBox(sel, dragStartSize);
        float bestPixels = SnapPixels, result = k;
        (bool, float)? guide = null;
        for (var axis = 0; axis < 2; axis++)
        {
            var x = axis == 0;
            var pixels = x ? texScreenSize.X : texScreenSize.Y;
            var centre = x ? sel.Center.X : sel.Center.Y;
            var half = x ? h0.X : h0.Y;
            if (half <= 1e-6f)
                continue;
            foreach (var t in SnapLines(sel, group, x))
            {
                var dist = MathF.Abs(t - centre);
                if (dist <= 1e-6f)
                    continue;
                var kk = dist / half;
                var off = MathF.Abs(kk - k) * half * pixels;
                if (off < bestPixels)
                {
                    bestPixels = off;
                    result = kk;
                    guide = (x, t);
                }
            }
        }
        if (guide is { } g)
        {
            snapGuides.Add(g);
            // The opposite edge, the same distance from the centre.
            var c = g.Item1 ? sel.Center.X : sel.Center.Y;
            snapGuides.Add((g.Item1, 2 * c - g.Item2));
        }
        return result;
    }

    // ------------------------------------------------------------------ textures shown

    private void UpdateDisplay(SkinGroup group, SkinTexture tex)
    {
        if (tex.Role == Formats.TextureRole.Mask)
        {
            // One channel of the mask texture, in grey (its alpha would not show otherwise).
            var channel = Ed.Selected is { Kind: LayerKind.Mask } m ? m.Channel : MaskChannel.Red;
            var source = Ws.Painter.Baked.TryGetValue(tex.GamePath, out var painted) ? painted : tex.Image;
            if (display != null && ReferenceEquals(displayKey.Source, source) && displayKey.Channel == channel)
                return;
            var grey = Channel(Shrink(source, Services.Painter.DisplaySize), channel);
            display?.Dispose();
            display = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(grey.Width, grey.Height), grey.Pixels, "SkinStudio canvas");
            displayKey = (group.Key, viewKind, channel, source);
            return;
        }
        var img = Ws.Painter.Display(tex);
        if (display != null && ReferenceEquals(displayKey.Source, img))
            return;
        display?.Dispose();
        display = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio canvas");
        displayKey = (group.Key, viewKind, MaskChannel.Red, img);
    }

    /// <summary>One channel of a picture as an opaque grey picture.</summary>
    private static RgbaImage Channel(RgbaImage src, MaskChannel channel)
    {
        var px = new byte[src.Pixels.Length];
        var c = (int)channel;
        for (var i = 0; i < px.Length; i += 4)
        {
            var v = src.Pixels[i + c];
            px[i] = px[i + 1] = px[i + 2] = v;
            px[i + 3] = 255;
        }
        return new RgbaImage { Width = src.Width, Height = src.Height, Pixels = px };
    }

    /// <summary>The UV layout at a size that keeps its lines visible: 1024 when the texture is small on screen, 2048 zoomed in.</summary>
    private void UpdateWire(SkinGroup group)
    {
        var size = texScreenSize.X > 1300 ? Services.Painter.DisplaySize : 1024;
        var hidden = Cfg.HiddenWireSlots;
        var key = group.Key + "|" + size + "|" + string.Join(",", hidden.OrderBy(s => s));
        if (wireKey == key && wire != null)
            return;
        wire?.Dispose();
        var img = Wireframe.Draw(size, group.Parts.Where(p => !hidden.Contains(p.Slot)).Select(p => ((IEnumerable<BakeSurface>)p.Surfaces, SlotColors[p.Slot])));
        wire = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio UV");
        wireKey = key;
    }

    private IDalamudTextureWrap? Picture(Layer l)
    {
        if (l.Image == null)
            return null;
        // The mask of a layer repeated over the body covers its skin's texture, not its picture.
        var mask = l.Tiled ? null : l.Mask;
        var revision = mask?.Revision ?? 0;
        if (pictures.TryGetValue(l.Id, out var p) && ReferenceEquals(p.Image, l.Image) && ReferenceEquals(p.Mask, mask) && p.MaskRevision == revision)
            return p.Wrap;
        if (pictures.Remove(l.Id, out var old))
            old.Wrap.Dispose();
        var img = Shrink(l.Image, 1024);
        if (mask != null && !mask.IsFull)
            img = Masked(img, mask);
        var wrap = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio layer");
        pictures[l.Id] = (l.Image, mask, revision, wrap);
        return wrap;
    }

    /// <summary>A copy of a picture with what its mask hides taken out (as the painting does).</summary>
    private static RgbaImage Masked(RgbaImage src, LayerMask mask)
    {
        var px = (byte[])src.Pixels.Clone();
        for (var y = 0; y < src.Height; y++)
            for (var x = 0; x < src.Width; x++)
            {
                var o = (y * src.Width + x) * 4 + 3;
                px[o] = (byte)MathF.Round(px[o] * mask.Sample(new Vector2((x + 0.5f) / src.Width, (y + 0.5f) / src.Height)));
            }
        return new RgbaImage { Width = src.Width, Height = src.Height, Pixels = px };
    }

    /// <summary>A copy no bigger than <paramref name="max"/> (halved until it fits).</summary>
    private static RgbaImage Shrink(RgbaImage src, int max)
    {
        byte[] px = src.Pixels;
        int w = src.Width, h = src.Height;
        while (w > max || h > max)
            (px, w, h) = Formats.TexWriter.Downsample(px, w, h);
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }
}
