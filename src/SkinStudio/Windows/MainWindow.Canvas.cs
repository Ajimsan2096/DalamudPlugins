using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using ModCurator.Fixes;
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
    };

    // Displayed texture and UV layout, rebuilt when the skin, the view or the painted result changes.
    private IDalamudTextureWrap? display;
    private (string? Group, bool Normal, int Revision, object? Source) displayKey;
    private IDalamudTextureWrap? wire;
    private string? wireKey;
    private readonly Dictionary<Guid, (RgbaImage Image, IDalamudTextureWrap Wrap)> pictures = new();

    // View: zoom 1 = the texture fits; pan = texture point at the centre of the canvas.
    private float zoom = 1f;
    private Vector2 pan = new(0.5f, 0.5f);

    private enum Drag { None, Move, Scale, Rotate, Pan, Paint }
    private Drag drag;
    private Vector2 dragStartUv, dragStartCenter, dragStartSize, dragStartMouse;
    private float dragStartRotation;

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
            ImGui.SetCursorScreenPos(origin + new Vector2(S(16), S(16)));
            ImGui.TextColored(Muted, Ws.Scanning ? T("Reading your body…", "Leyendo tu cuerpo…")
                                                  : T("Press “Read my body” to start.", "Pulsa “Leer mi cuerpo” para empezar."));
            return;
        }

        var tex = viewNormal ? group.Normal ?? group.Diffuse : group.Diffuse ?? group.Normal;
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
        if (Cfg.ShowWireframe && wire != null)
            dl.AddImage(wire.Handle, p0, p1);
        dl.AddRect(p0, p1, 0x60FFFFFF);

        // Layers on this skin: outlines; the selected one with handles. While the painted result is behind, the
        // selected picture is drawn on top so moving it feels immediate.
        var behind = Ws.Pending;
        foreach (var l in Cfg.Layers.Where(l => l.Visible && l.Mode == PlacementMode.Uv && l.GroupKey == group.Key && l.Size != Vector2.Zero))
        {
            var c = Projection.UvCorners(l).Select(ToScreen).ToArray();
            var selected = l.Id == selectedLayer;
            if (selected && (behind || drag is Drag.Move or Drag.Scale or Drag.Rotate) && Picture(l) is { } wrap)
            {
                var col = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.55f));
                if (l.Mirror)
                    dl.AddImageQuad(wrap.Handle, c[0], c[1], c[2], c[3], new Vector2(1, 0), new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), col);
                else
                    dl.AddImageQuad(wrap.Handle, c[0], c[1], c[2], c[3], new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), col);
            }
            var off = Ws.OffSkin.Contains(l.Id) && !Ws.Pending;
            var outline = off ? 0xFF3FA0FFu : selected ? 0xFFFFD27Fu : 0x90FFFFFFu;
            dl.AddPolyline(ref c[0], 4, outline, ImDrawFlags.Closed, selected ? S(2) : S(1));
            if (selected)
            {
                foreach (var corner in c)
                    dl.AddCircleFilled(corner, S(5), 0xFFFFD27F);
                var (handle, top) = RotationHandle(c);
                dl.AddLine(top, handle, 0xFFFFD27F, S(1.5f));
                dl.AddCircle(handle, S(6), 0xFFFFD27F, 0, S(2));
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

        // Input
        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##canvasInput", Vector2.Max(avail, Vector2.One), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        HandleInput(group);

        // Legend and help
        ImGui.SetCursorScreenPos(origin + new Vector2(S(8), S(6)));
        if (Cfg.ShowWireframe)
            foreach (var slot in group.Slots)
            {
                var col = SlotColors[slot];
                ImGui.TextColored(new Vector4((col & 0xFF) / 255f, (col >> 8 & 0xFF) / 255f, (col >> 16 & 0xFF) / 255f, 1f), SlotName(slot));
                ImGui.SameLine();
            }
        ImGui.NewLine();
        ImGui.SetCursorScreenPos(origin + new Vector2(S(8), avail.Y - ImGui.GetTextLineHeightWithSpacing() - S(4)));
        ImGui.TextColored(Muted, T("Wheel: zoom · Right or middle drag: move the view · Drag a layer: move (it snaps; Alt: freely) · Corners: size · Circle: rotate · Double-click: fit",
                                   "Rueda: zoom · Arrastrar con botón derecho o central: mover la vista · Arrastrar una capa: moverla (se ajusta; Alt: libre) · Esquinas: tamaño · Círculo: girar · Doble clic: encajar"));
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
        var sel = SelectedLayer;
        if (sel != null && (sel.Mode != PlacementMode.Uv || sel.GroupKey != group.Key || sel.Size == Vector2.Zero))
            sel = null;

        if (hovered && io.MouseWheel != 0)
        {
            // Zoom around the mouse: the texture point under it stays under it.
            var before = ToUv(mouse);
            var newZoom = Math.Clamp(zoom * MathF.Pow(1.15f, io.MouseWheel), 0.5f, 24f);
            texScreenSize *= newZoom / zoom;
            zoom = newZoom;
            pan = before - (mouse - canvasCenter) / texScreenSize;
        }
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && sel == null)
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
            if (sel != null)
            {
                var c = Projection.UvCorners(sel).Select(ToScreen).ToArray();
                var (handle, _) = RotationHandle(c);
                if (Vector2.Distance(mouse, handle) <= S(9))
                    drag = Drag.Rotate;
                else if (c.Any(p => Vector2.Distance(mouse, p) <= S(8)))
                    drag = Drag.Scale;
                else if (Inside(sel, uv))
                    drag = Drag.Move;
            }
            if (drag == Drag.None)
            {
                // Pick the topmost layer under the mouse.
                var hit = Cfg.Layers.LastOrDefault(l => l.Visible && l.Mode == PlacementMode.Uv && l.GroupKey == group.Key && l.Size != Vector2.Zero && Inside(l, uv));
                if (hit != null)
                {
                    selectedLayer = hit.Id;
                    sel = hit;
                    drag = Drag.Move;
                }
            }
            if (drag != Drag.None && sel != null)
            {
                Remember();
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
                Ws.Save();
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
                    var start = Vector2.Distance(ToScreen(dragStartCenter), dragStartMouse);
                    var now = Vector2.Distance(ToScreen(dragStartCenter), mouse);
                    if (start > 1)
                    {
                        var k = now / start;
                        if (snap)
                            k = SnapScale(sel, group, k);
                        sel.Size = Vector2.Max(dragStartSize * k, new Vector2(0.002f));
                    }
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
            Ws.MarkDirty();
        }

        if (hovered && drag == Drag.None && sel != null)
        {
            var c = Projection.UvCorners(sel).Select(ToScreen).ToArray();
            var (handle, _) = RotationHandle(c);
            if (Vector2.Distance(mouse, handle) <= S(9))
                ImGui.SetTooltip(T("Turn (Shift: steps of 15°)", "Girar (Mayús: pasos de 15°)"));
            else if (c.Any(p => Vector2.Distance(mouse, p) <= S(8)))
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNwse);
            else if (Inside(sel, ToUv(mouse)))
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
    }

    // ------------------------------------------------------------------ snapping

    /// <summary>Half the width and height of the box around a (turned) layer, in texture coordinates.</summary>
    private static Vector2 HalfBox(Layer l, Vector2 size)
    {
        float c = MathF.Abs(MathF.Cos(l.Rotation)), s = MathF.Abs(MathF.Sin(l.Rotation));
        return new Vector2(c * size.X + s * size.Y, s * size.X + c * size.Y) / 2;
    }

    /// <summary>Lines a layer snaps to along one axis: the texture's edges and centre, and the edges and centres of the other layers on the skin.</summary>
    private List<float> SnapLines(Layer sel, SkinGroup group, bool x)
    {
        var lines = new List<float> { 0f, 0.5f, 1f };
        foreach (var l in Cfg.Layers)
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

    private static bool Inside(Layer l, Vector2 uv)
    {
        float c = MathF.Cos(l.Rotation), s = MathF.Sin(l.Rotation);
        var d = uv - l.Center;
        var x = Vector2.Dot(d, new Vector2(c, s));
        var y = Vector2.Dot(d, new Vector2(-s, c));
        return MathF.Abs(x) <= l.Size.X / 2 && MathF.Abs(y) <= l.Size.Y / 2;
    }

    // ------------------------------------------------------------------ textures shown

    private void UpdateDisplay(SkinGroup group, SkinTexture tex)
    {
        var img = Ws.Display(tex);
        if (display != null && ReferenceEquals(displayKey.Source, img))
            return;
        display?.Dispose();
        display = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio canvas");
        displayKey = (group.Key, viewNormal, Ws.Revision, img);
    }

    /// <summary>The UV layout at a size that keeps its lines visible: 1024 when the texture is small on screen, 2048 zoomed in.</summary>
    private void UpdateWire(SkinGroup group)
    {
        var size = texScreenSize.X > 1300 ? Services.Workspace.DisplaySize : 1024;
        var key = group.Key + "|" + size;
        if (wireKey == key && wire != null)
            return;
        wire?.Dispose();
        var img = Wireframe.Draw(size, group.Parts.Select(p => ((IEnumerable<BakeSurface>)p.Surfaces, SlotColors[p.Slot])));
        wire = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio UV");
        wireKey = key;
    }

    private IDalamudTextureWrap? Picture(Layer l)
    {
        if (l.Image == null)
            return null;
        if (pictures.TryGetValue(l.Id, out var p) && ReferenceEquals(p.Image, l.Image))
            return p.Wrap;
        if (pictures.Remove(l.Id, out var old))
            old.Wrap.Dispose();
        var img = Shrink(l.Image, 1024);
        var wrap = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(img.Width, img.Height), img.Pixels, "SkinStudio layer");
        pictures[l.Id] = (l.Image, wrap);
        return wrap;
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
