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
using Dalamud.Interface.Utility.Raii;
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
        var v = (int)view;
        if (Ui.Segmented("view", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.Image, T("Texture", "Textura"), T("The skin texture with its UV layout: place layers flat on it (Tab switches).",
                                                                   "La textura de la piel con su mapa UV: coloca capas planas sobre ella (Tab cambia).")),
                (FontAwesomeIcon.Cube, T("Body (3D)", "Cuerpo (3D)"), T("Your body in 3D: click on it to place layers like stickers, and see the result from every side (Tab switches).",
                                                                       "Tu cuerpo en 3D: haz clic en él para poner capas como calcomanías y ver el resultado desde todos los lados (Tab cambia).")),
            }, ref v))
            view = (View)v;
        ImGui.SameLine();
        ImGui.TextColored(Muted, "|");
        ImGui.SameLine();
        if (view == View.Texture)
        {
            var start = ImGui.GetCursorScreenPos();
            var k = viewNormal ? 1 : 0;
            if (Ui.Segmented("kind", new (FontAwesomeIcon?, string, string?)[]
                {
                    (null, T("Colour", "Color"), T("Show the skin's colour texture (where pictures are painted).", "Muestra la textura de color de la piel (donde se pintan las imágenes).")),
                    (null, T("Normal map", "Normal map"), T("Show the skin's normal map (where relief layers are painted).", "Muestra el normal map de la piel (donde se pintan las capas de relieve).")),
                }, ref k, true))
                viewNormal = k == 1;
            if (Ws.Scan != null)
                Tut.AnchorRect("view.kind", start, ImGui.GetItemRectMax());
            return;
        }
        foreach (var (label, yaw, icon) in new[]
                 {
                     (T("Front", "Delante"), 0f, FontAwesomeIcon.User), (T("Back", "Detrás"), MathF.PI, FontAwesomeIcon.UserAlt),
                     (T("Left", "Izquierda"), -MathF.PI / 2, FontAwesomeIcon.ArrowLeft), (T("Right", "Derecha"), MathF.PI / 2, FontAwesomeIcon.ArrowRight),
                 })
        {
            if (Ui.GhostButton("cam" + label, icon, label))
            {
                cam.Yaw = yaw;
                cam.Pitch = 0;
            }
            ImGui.SameLine();
        }
        if (Ui.GhostButton("camReset", FontAwesomeIcon.Expand, T("Reset view: the whole body (double-click does it too)", "Restablecer vista: el cuerpo entero (también con doble clic)")))
            ResetCamera();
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
            DrawEmptyView(origin, avail);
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
            var col = off ? Ui.OffBodyColor : selected ? Ui.HandleColor : 0x70FFFFFFu;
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
            var text = T("drawing…", "dibujando…");
            var tw = ImGui.CalcTextSize(text).X + ImGui.GetTextLineHeight() + S(8);
            var pos = origin + new Vector2(avail.X - tw - S(10), S(8));
            dl.AddRectFilled(pos - Ui.S(6, 3), pos + new Vector2(tw, ImGui.GetTextLineHeight()) + Ui.S(6, 3), 0xB0101010, S(4));
            ImGui.SetCursorScreenPos(pos);
            Ui.Status(text, StatusKind.Busy);
        }
        var line = ImGui.GetTextLineHeight() + S(10);
        Ui.OverlayText(dl, origin + new Vector2(S(10), avail.Y - line * 2), Fit(T("Drag: turn · Right/middle drag: move · Wheel: zoom · Double-click: reset",
                                                                              "Arrastrar: girar · Arrastrar con derecho/central: mover · Rueda: zoom · Doble clic: restablecer"), avail.X - S(24)));
        Ui.OverlayText(dl, origin + new Vector2(S(10), avail.Y - line), Fit(Painting
            ? T("Paint over the selected layer · [ ]: brush size · V: back to moving", "Pinta sobre la capa seleccionada · [ ]: tamaño del pincel · V: volver a mover")
            : T("Layers on the body: drag over the skin · Ctrl+wheel: size · Alt+wheel: turn · adding a layer here puts it where you look",
                "Capas sobre el cuerpo: arrastrar por la piel · Ctrl+rueda: tamaño · Alt+rueda: giro · una capa añadida aquí va donde miras"), avail.X - S(24)));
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
                    // The depth grows with the size, keeping any depth set by hand in proportion.
                    var k = MathF.Pow(1.08f, io.MouseWheel);
                    sel.WorldSize = Vector2.Max(sel.WorldSize * k, new Vector2(0.005f));
                    sel.Depth = Math.Clamp(sel.Depth * k, 0.005f, 0.4f);
                }
                else
                    sel.Rotation = MathF.IEEERemainder(sel.Rotation + io.MouseWheel * 5f * MathF.PI / 180f, MathF.PI * 2);
                // Painted at once, written to disk once the wheel stops.
                Ws.MarkDirty();
                pendingWheelSave = true;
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
