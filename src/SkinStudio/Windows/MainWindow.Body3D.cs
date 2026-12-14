using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using ModCurator.Fixes;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The body in 3D: drawn on the CPU in the background (latest request wins) and shown as an image. Layers placed on
/// the body are put with a click and dragged over the surface; the view turns, moves and zooms.
/// </summary>
internal sealed partial class MainWindow
{
    private const int MaxRender = 1400;

    private enum View { Texture, Body }
    private View view = View.Texture;

    private RenderScene? scene;
    private BodyScan? sceneScan;
    private OrbitCamera cam;
    private RenderFrame? frame;
    private Task<RenderFrame>? renderTask;
    private CancellationTokenSource? renderCts;
    private string? frameKey, requestedKey;
    private IDalamudTextureWrap? frameWrap;
    private RenderFrame? wrapFrame;

    private enum Drag3D { None, Orbit, Pan, MoveLayer, Paint }
    private Drag3D drag3D;
    private Vector2 lastMouse3D;
    private DateTime lastWheelEdit;
    private DateTime lastCameraWheel;

    private void DisposeBody3D()
    {
        renderCts?.Cancel();
        frameWrap?.Dispose();
    }

    private void DrawViewTabs()
    {
        if (ImGui.RadioButton(T("Texture", "Textura"), view == View.Texture))
            view = View.Texture;
        Tooltip(T("The skin texture with its UV layout: place layers flat on it.", "La textura de la piel con su mapa UV: coloca capas planas sobre ella."));
        ImGui.SameLine();
        if (ImGui.RadioButton(T("Body (3D)", "Cuerpo (3D)"), view == View.Body))
            view = View.Body;
        Tooltip(T("Your body in 3D: click on it to place layers like stickers, and see the result from every side.",
                  "Tu cuerpo en 3D: haz clic en él para poner capas como calcomanías y ver el resultado desde todos los lados."));
        if (view == View.Body)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, "|");
            foreach (var (label, yaw) in new[] { (T("Front", "Delante"), 0f), (T("Back", "Detrás"), MathF.PI), (T("Left", "Izquierda"), -MathF.PI / 2), (T("Right", "Derecha"), MathF.PI / 2) })
            {
                ImGui.SameLine();
                if (ImGui.SmallButton(label))
                {
                    cam.Yaw = yaw;
                    cam.Pitch = 0;
                }
            }
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Reset view", "Restablecer vista")))
                ResetCamera();
        }
    }

    private void ResetCamera()
    {
        if (scene != null)
            cam = OrbitCamera.Fit(scene.Min, scene.Max);
    }

    private void EnsureScene()
    {
        var scan = Ws.Scan;
        if (scan == null || ReferenceEquals(scan, sceneScan))
            return;
        sceneScan = scan;
        scene = RenderScene.Of(scan.Groups.Select((g, i) => (g.Surfaces, i)));
        ResetCamera();
        frame = null;
        frameKey = requestedKey = null;
    }

    private void DrawBody3D()
    {
        EnsureScene();
        var avail = ImGui.GetContentRegionAvail();
        var origin = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(origin, origin + avail, 0xFF262420);
        if (scene == null || Ws.Scan == null || scene.Meshes.Count == 0)
        {
            ImGui.SetCursorScreenPos(origin + new Vector2(S(16), S(16)));
            ImGui.TextColored(Muted, T("Press “Read my body” to start.", "Pulsa “Leer mi cuerpo” para empezar."));
            return;
        }

        // Render at most MaxRender pixels on the long side; the image is stretched to the canvas.
        var scale = MathF.Min(1f, MaxRender / MathF.Max(avail.X, avail.Y));
        // While the view moves, half resolution keeps it smooth; full again once it stops.
        if (drag3D is Drag3D.Orbit or Drag3D.Pan || DateTime.UtcNow - lastCameraWheel < TimeSpan.FromMilliseconds(250))
            scale *= 0.5f;
        int w = Math.Max(16, (int)(avail.X * scale)), h = Math.Max(16, (int)(avail.Y * scale));
        RequestRender(w, h);

        if (frame != null)
        {
            if (!ReferenceEquals(wrapFrame, frame))
            {
                frameWrap?.Dispose();
                frameWrap = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(frame.Width, frame.Height), frame.Rgba, "SkinStudio 3D");
                wrapFrame = frame;
            }
            dl.AddImage(frameWrap!.Handle, origin, origin + avail);
        }

        // Outlines of the projected layers (the selected one highlighted), with the live camera.
        ImGui.PushClipRect(origin, origin + avail, true);
        foreach (var l in Cfg.Layers.Where(l => l.Visible && l.Mode == PlacementMode.Projected && l.WorldSize != Vector2.Zero))
        {
            var corners = Projection.WorldCorners(l);
            var pts = new Vector2[4];
            var ok = true;
            for (var i = 0; i < 4; i++)
            {
                ok &= cam.ToScreen(corners[i], w, h, out var sp, out _);
                pts[i] = origin + sp / scale;
            }
            if (!ok)
                continue;
            var selected = l.Id == selectedLayer;
            var off = Ws.OffSkin.Contains(l.Id) && !Ws.Pending;
            var col = off ? 0xFF3FA0FFu : selected ? 0xFFFFD27Fu : 0x70FFFFFFu;
            dl.AddPolyline(ref pts[0], 4, col, ImDrawFlags.Closed, selected ? S(2) : S(1));
            if (selected)
            {
                var top = (pts[0] + pts[1]) / 2;
                dl.AddLine(top, top + Vector2.Normalize(pts[0] - pts[3] + new Vector2(1e-4f)) * S(14), col, S(2)); // "up" of the picture
            }
        }
        ImGui.PopClipRect();

        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##body3d", Vector2.Max(avail, Vector2.One), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        HandleInput3D(origin, avail, scale, w, h);

        if (renderTask is { IsCompleted: false } || Ws.Pending)
        {
            ImGui.SetCursorScreenPos(origin + new Vector2(avail.X - S(90), S(6)));
            ImGui.TextColored(Muted, T("drawing…", "dibujando…"));
        }
        ImGui.SetCursorScreenPos(origin + new Vector2(S(8), avail.Y - ImGui.GetTextLineHeightWithSpacing() * 2 - S(4)));
        ImGui.TextColored(Muted, T("Drag: turn · Right or middle drag: move · Wheel: zoom · Double-click: reset",
                                   "Arrastrar: girar · Arrastrar con botón derecho o central: mover · Rueda: zoom · Doble clic: restablecer"));
        ImGui.SetCursorScreenPos(origin + new Vector2(S(8), avail.Y - ImGui.GetTextLineHeightWithSpacing() - S(4)));
        ImGui.TextColored(Muted, T("Layers on the body: drag to move over the skin · Ctrl+wheel: size · Alt+wheel: rotate",
                                   "Capas sobre el cuerpo: arrastrar para moverlas por la piel · Ctrl+rueda: tamaño · Alt+rueda: girar"));
    }

    // ------------------------------------------------------------------ rendering in the background

    private void RequestRender(int w, int h)
    {
        var scan = Ws.Scan!;
        var key = $"{w}x{h}|{cam.Target}|{cam.Yaw:F4}|{cam.Pitch:F4}|{cam.Distance:F4}|{Ws.Revision}|{Cfg.GameNormalGreenDown}|{scan.GetHashCode()}";
        if (renderTask is { IsCompleted: true } done)
        {
            if (done.IsCompletedSuccessfully)
            {
                frame = done.Result;
                frameKey = requestedKey;
            }
            renderTask = null;
        }
        if (renderTask != null || key == frameKey)
            return;
        var colors = scan.Groups.Select(g => g.Diffuse != null ? Ws.Display(g.Diffuse) : null).ToArray();
        var normals = scan.Groups.Select(g => g.Normal != null ? Ws.Display(g.Normal) : null).ToArray();
        var s = scene!;
        var c = cam;
        var green = Cfg.GameNormalGreenDown;
        renderCts?.Cancel();
        var cts = renderCts = new CancellationTokenSource();
        requestedKey = key;
        renderTask = Task.Run(() => SoftRenderer.Render(s, colors, normals, green, c, w, h, cts.Token), cts.Token);
    }

    // ------------------------------------------------------------------ input

    private bool PickAt(Vector2 mouse, Vector2 origin, Vector2 avail, out Vector3 position, out Vector3 normal)
    {
        position = normal = default;
        if (frame == null)
            return false;
        var px = (mouse - origin) / avail * new Vector2(frame.Width, frame.Height);
        return frame.Pick((int)px.X, (int)px.Y, out position, out normal);
    }

    private void HandleInput3D(Vector2 origin, Vector2 avail, float scale, int w, int h)
    {
        var io = ImGui.GetIO();
        var mouse = io.MousePos;
        var hovered = ImGui.IsItemHovered();
        var sel = SelectedLayer is { Mode: PlacementMode.Projected } l ? l : null;

        if (hovered && io.MouseWheel != 0)
        {
            if (sel != null && (io.KeyCtrl || io.KeyAlt))
            {
                if (DateTime.UtcNow - lastWheelEdit > TimeSpan.FromSeconds(0.8))
                    Remember();
                lastWheelEdit = DateTime.UtcNow;
                if (io.KeyCtrl)
                {
                    sel.WorldSize *= MathF.Pow(1.08f, io.MouseWheel);
                    sel.Depth = Placement.DefaultDepth(sel.WorldSize);
                }
                else
                    sel.Rotation = MathF.IEEERemainder(sel.Rotation + io.MouseWheel * 5f * MathF.PI / 180f, MathF.PI * 2);
                Ws.Save();
            }
            else
            {
                cam.Distance = Math.Clamp(cam.Distance * MathF.Pow(0.88f, io.MouseWheel), 0.15f, 20f);
                lastCameraWheel = DateTime.UtcNow;
            }
        }
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && drag3D != Drag3D.MoveLayer)
        {
            ResetCamera();
            return;
        }

        if (hovered && (ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)))
        {
            drag3D = Drag3D.Pan;
            lastMouse3D = mouse;
        }
        // The eraser or the brush: on the selected layer where the mouse is on it; elsewhere a drag turns the view.
        var brush = Painting ? SelectedLayer : null;
        if (brush != null && (hovered || drag3D == Drag3D.Paint))
        {
            var dl = ImGui.GetWindowDrawList();
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                var projection = BodyProjection(brush);
                if (BrushOnBody(brush, projection, mouse, origin, avail, out var st0, out var r0))
                {
                    BeginStroke(brush, projection);
                    StrokeTo(st0, r0);
                    lastMouse3D = mouse;
                    drag3D = Drag3D.Paint;
                }
            }
            if (drag3D == Drag3D.Paint)
            {
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || strokeLayer != brush)
                {
                    EndStroke();
                    drag3D = Drag3D.None;
                }
                else if (mouse != lastMouse3D && BrushOnBody(brush, strokeProjection, mouse, origin, avail, out var st, out var r))
                {
                    StrokeTo(st, r);
                    lastMouse3D = mouse;
                }
                DrawBrushCursor(dl, mouse);
                return;
            }
            DrawBrushCursor(dl, mouse);
        }

        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            lastMouse3D = mouse;
            drag3D = Drag3D.Orbit;
            if (brush == null && PickAt(mouse, origin, avail, out var p, out var n))
            {
                // The selected layer first, then the topmost projected layer under the mouse.
                var under = sel != null && Covers(sel, p, n) ? sel
                          : Cfg.Layers.LastOrDefault(x => x.Visible && x.Mode == PlacementMode.Projected && x.WorldSize != Vector2.Zero && Covers(x, p, n));
                if (under != null)
                {
                    selectedLayer = under.Id;
                    Remember();
                    drag3D = Drag3D.MoveLayer;
                }
            }
        }

        switch (drag3D)
        {
            case Drag3D.Orbit when ImGui.IsMouseDown(ImGuiMouseButton.Left):
                cam.Orbit(mouse - lastMouse3D);
                lastMouse3D = mouse;
                break;
            case Drag3D.Pan when ImGui.IsMouseDown(ImGuiMouseButton.Right) || ImGui.IsMouseDown(ImGuiMouseButton.Middle):
                cam.Pan((mouse - lastMouse3D) * scale, h);
                lastMouse3D = mouse;
                break;
            case Drag3D.MoveLayer when ImGui.IsMouseDown(ImGuiMouseButton.Left):
                if (SelectedLayer is { Mode: PlacementMode.Projected } moving && mouse != lastMouse3D && PickAt(mouse, origin, avail, out var mp, out var mn))
                {
                    Placement.Aim(moving, mp, mn, moving.Up);
                    Ws.MarkDirty();
                    lastMouse3D = mouse;
                }
                break;
            case Drag3D.MoveLayer:
                Ws.Save();
                drag3D = Drag3D.None;
                break;
            case Drag3D.Orbit:
                // A click without dragging on an empty part: nothing selected there.
                drag3D = Drag3D.None;
                break;
            default:
                drag3D = Drag3D.None;
                break;
        }

        if (hovered && drag3D == Drag3D.None && PickAt(mouse, origin, avail, out var hp, out var hn) && sel != null && Covers(sel, hp, hn))
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
    }

    private static bool Covers(Layer l, Vector3 p, Vector3 n) => new Projection(l).Map(default, p, n, out _, out _);

    // ------------------------------------------------------------------ placing new layers

    /// <summary>Puts a new layer on the body at the middle of the 3D view (or the front of the torso).</summary>
    private void PlaceOnBody(Layer layer)
    {
        layer.Mode = PlacementMode.Projected;
        layer.WorldSize = Vector2.Zero; // sized from the picture once loaded
        Vector3 p, n;
        if (frame == null || !frame.Pick(frame.Width / 2, frame.Height / 2, out p, out n))
        {
            var c = scene != null ? (scene.Min + scene.Max) / 2 : Vector3.Zero;
            p = c + new Vector3(0, 0, scene != null ? scene.Max.Z - c.Z : 0);
            n = Vector3.UnitZ;
        }
        Placement.Aim(layer, p, n, cam.Up);
    }
}
