using System.Collections.Generic;
using DalamudPlugins.Shared.Textures;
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
    private bool sceneHair;
    private int scenePart;
    /// <summary>What is drawn around the skin in the scene (after the skins, in this order).</summary>
    private List<LookPart> sceneLook = new();
    // Used by the render task only (one at a time).
    private readonly Dictionary<(LookMaterial, EyeSide, bool), RgbaImage> lookCache = new();
    private readonly Dictionary<int, (RgbaImage Color, RgbaImage? Normal, CharacterColors Tones, RgbaImage? Paint, RgbaImage Result)> tintCache = new();
    private OrbitCamera cam;
    private RenderFrame? frame;
    private Task<RenderFrame>? renderTask;
    private CancellationTokenSource? renderCts;
    private string? frameKey, requestedKey;
    private IDalamudTextureWrap? frameWrap;
    private RenderFrame? wrapFrame;

    private enum Drag3D { None, Orbit, Pan, MoveLayer, SlideLayer, Paint, ScaleLayer, TurnLayer }
    private Drag3D drag3D;

    // The selected sticker's handles on screen this frame (corners, the turn handle and its centre); null when not shown.
    private Vector2[]? gizmoCorners;
    private Vector2 gizmoTurn, gizmoCenter;
    // At the start of a handle drag.
    private Vector2 gizmoStartMouse, gizmoStartSize;
    private float gizmoStartDepth, gizmoStartRotation, gizmoTurnSign;
    private Vector2 lastMouse3D;
    // Where the sticker was grabbed: the mouse's offset from its centre on screen, and the same point on the sticker
    // (along its right and down sides, in metres), so it follows the mouse without jumping.
    private Vector2 grabScreenOffset, grabLocal;
    private DateTime lastCameraWheel;
    // The 3D canvas as last drawn (for the buttons that put a sticker back on the skin).
    private Vector2 canvasOrigin, canvasAvail;
    private float canvasScale;
    private int canvasW, canvasH;
    private DateTime canvasShown;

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
            var k = (int)viewKind;
            if (Ui.Segmented("kind", new (FontAwesomeIcon?, string, string?)[]
                {
                    (null, T("Colour", "Color"), T("Show the skin's colour texture (where pictures are painted).", "Muestra la textura de color de la piel (donde se pintan las imágenes).")),
                    (null, T("Normal map", "Normal map"), T("Show the skin's normal map (where relief layers are painted).", "Muestra el normal map de la piel (donde se pintan las capas de relieve).")),
                    (null, T("Shine", "Brillo"), T("Show one channel of the skin's mask texture in grey (where shine layers are painted): the selected shine layer's channel, else red.",
                                                   "Muestra en gris un canal de la textura de máscara de la piel (donde se pintan las capas de brillo): el de la capa de brillo seleccionada o, si no, el rojo.")),
                }, ref k, true))
                viewKind = (LayerKind)k;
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
        if (Ws.Scan?.Face != null)
        {
            ImGui.SameLine();
            if (Ui.GhostButton("camFace", FontAwesomeIcon.SearchPlus, T("The face up close", "La cara de cerca")))
                FocusFace();
        }
        if (Ws.Scan == null)
            return;
        ImGui.SameLine();
        ImGui.TextColored(Muted, "|");
        if (Ws.Scan.Look.Any(l => l.Source != LookSource.Face))
        {
            ChipLine(T("Hair", "Pelo"));
            if (Ui.ChipToggle("look3dHair", T("Hair", "Pelo"), Ui.Ink, Cfg.Show3DHair,
                              T("Show your hair, tail and ears (hide them to see and paint the skin under them).",
                                "Muestra tu pelo, cola y orejas (ocúltalos para ver y pintar la piel que tapan).")))
            {
                Cfg.Show3DHair = !Cfg.Show3DHair;
                plugin.SaveConfig();
            }
        }
        ChipLine(T("Colours", "Colores"));
        if (Ui.ChipToggle("look3dColors", T("Colours", "Colores"), Ui.Ink, Cfg.Show3DColors,
                          Ws.Scan.Colors == null
                              ? T("Your character's colours could not be read: read the body again with your character drawn.",
                                  "No se pudieron leer los colores de tu personaje: vuelve a leer el cuerpo con tu personaje visible.")
                              : T("Colour the 3D view like the game: your skin tone, lips, face paint, eye and hair colours. Off: the textures as they are.",
                                  "Colorea la vista 3D como el juego: tu tono de piel, labios, pintura facial y color de ojos y pelo. Desactivado: las texturas tal cual.")))
        {
            Cfg.Show3DColors = !Cfg.Show3DColors;
            plugin.SaveConfig();
        }
        if (Ws.Scan.Face == null)
            return;
        ChipLine(T("Whole", "Entero") + T("Body", "Cuerpo") + T("Head", "Cabeza"));
        var part = Math.Clamp(Cfg.Show3DPart, 0, 2);
        if (Ui.Segmented("look3dPart", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Whole", "Entero"), T("Your whole character.", "Tu personaje entero.")),
                (null, T("Body", "Cuerpo"), T("The body without the head: paint the neck and chest without the chin or hair in the way.",
                                              "El cuerpo sin la cabeza: pinta el cuello y el pecho sin la barbilla ni el pelo en medio.")),
                (null, T("Head", "Cabeza"), T("The head alone, close up: paint the face without the body in the way.",
                                              "La cabeza sola, de cerca: pinta la cara sin el cuerpo en medio.")),
            }, ref part, true))
        {
            Cfg.Show3DPart = part;
            plugin.SaveConfig();
        }
    }

    /// <summary>Next to the last item, or on a new line when a chip with this text would not fit.</summary>
    private static void ChipLine(string text)
    {
        ImGui.SameLine();
        var need = ImGui.CalcTextSize(text).X + ImGui.GetTextLineHeight() + S(20);
        if (ImGui.GetContentRegionAvail().X < need)
            ImGui.NewLine();
    }

        private void ResetCamera()
    {
        if (scene != null)
            cam = OrbitCamera.Fit(scene.Min, scene.Max);
    }

    private void EnsureScene()
    {
        var scan = Ws.Scan;
        var hair = Cfg.Show3DHair;
        // Without a face there is no head to show apart.
        var part = scan?.Face != null ? Math.Clamp(Cfg.Show3DPart, 0, 2) : 0;
        if (scan == null || ReferenceEquals(scan, sceneScan) && hair == sceneHair && part == scenePart)
            return;
        var fresh = !ReferenceEquals(scan, sceneScan);
        var refit = fresh || part != scenePart;
        sceneScan = scan;
        sceneHair = hair;
        scenePart = part;
        // The body alone: no face, nor what sits on the head; the head alone: the face, its eyes and hair, no tail.
        sceneLook = scan.Look.Where(l => (hair || l.Source == LookSource.Face)
                                         && (part != 1 || l.Source == LookSource.Tail)
                                         && (part != 2 || l.Source != LookSource.Tail)).ToList();
        scene = RenderScene.Of(scan.Groups.Select((g, i) => (g, i)).Where(x => part == 0 || x.g.IsFace == (part == 2)).Select(x => (x.g.Surfaces, x.i)),
                               sceneLook.Select((l, i) => ((IEnumerable<BakeSurface>)l.Surfaces, scan.Groups.Count + i)));
        if (fresh)
        {
            lookCache.Clear();
            tintCache.Clear();
        }
        if (refit)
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
        (canvasOrigin, canvasAvail, canvasScale, canvasW, canvasH, canvasShown) = (origin, avail, scale, w, h, DateTime.UtcNow);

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
        gizmoCorners = null;
        foreach (var l in Layers.Where(l => l.Visible && l.Mode == PlacementMode.Projected && l.WorldSize != Vector2.Zero))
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
            var selected = l.Id == Ed.SelectedId;
            var off = Ws.Painter.OffSkin.Contains(l.Id) && !Ws.Painter.Pending;
            var col = off ? Ui.OffBodyColor : selected ? Ui.HandleColor : 0x70FFFFFFu;
            var bent = l.Bender.Active;
            dl.AddPolyline(ref pts[0], 4, bent ? (col & 0x00FFFFFF) | 0x60000000 : col, ImDrawFlags.Closed, selected && !bent ? S(2) : S(1));
            if (bent && !l.Wrap)
            {
                // Bent: what it paints is outlined, its box (with the handles) stays faint.
                Outline3D(Projection.BentWorldOutline(l), col, selected ? S(2) : S(1));
                if (l.Symmetric)
                    Outline3D(Projection.BentWorldOutline(Symmetry.Mirrored(l)), (col & 0x00FFFFFF) | 0x90000000, S(1));
            }
            if (l.Symmetric && Projection.WorldCorners(Symmetry.Mirrored(l)) is var mc)
            {
                // Its mirrored copy on the other side, dashed-looking (thin and faint).
                var mp = new Vector2[4];
                var mok = true;
                for (var i = 0; i < 4; i++)
                {
                    mok &= cam.ToScreen(mc[i], w, h, out var sp, out _);
                    mp[i] = origin + sp / scale;
                }
                if (mok)
                    dl.AddPolyline(ref mp[0], 4, selected ? (Ui.HandleColor & 0x00FFFFFF) | 0x90000000 : 0x40FFFFFFu, ImDrawFlags.Closed, S(1));
            }
            if (l.Wrap)
            {
                // Where a band paints: round the limb under it (the box keeps the handles).
                foreach (var ring in new[] { WrapOutline(l, false), l.Symmetric ? WrapOutline(l, true) : null })
                {
                    if (ring != null)
                        Outline3D(ring, (col & 0x00FFFFFF) | 0xB0000000, S(1.5f));
                }
            }
            if (selected && !Painting)
                DrawGizmo3D(dl, pts, col);
        }
        ImGui.PopClipRect();

        void Outline3D(Vector3[] line, uint color, float thickness)
        {
            var points = new Vector2[line.Length];
            for (var i = 0; i < line.Length; i++)
            {
                if (!cam.ToScreen(line[i], w, h, out var sp, out _))
                    return;
                points[i] = origin + sp / scale;
            }
            dl.AddPolyline(ref points[0], points.Length, color, ImDrawFlags.Closed, thickness);
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##body3d", Vector2.Max(avail, Vector2.One), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        HandleInput3D(origin, avail, scale, w, h);

        if (renderTask is { IsCompleted: false } || Ws.Painter.Pending)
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
            : T("Layers on the body: drag inside the box to move (Alt: without sticking to the skin) · Arrows: nudge (Ctrl: tilt) · Corners or Ctrl+wheel: size · Circle or Alt+wheel: turn · Shift+drag: turn the view",
                "Capas sobre el cuerpo: arrastra dentro del recuadro para moverla (Alt: sin pegarla a la piel) · Flechas: mover poco a poco (Ctrl: inclinar) · Esquinas o Ctrl+rueda: tamaño · Círculo o Alt+rueda: giro · Mayús+arrastrar: girar la vista"), avail.X - S(24)));
    }

    // ------------------------------------------------------------------ rendering in the background

    private void RequestRender(int w, int h)
    {
        var scan = Ws.Scan!;
        var key = $"{w}x{h}|{cam.Target}|{cam.Yaw:F4}|{cam.Pitch:F4}|{cam.Distance:F4}|{Ws.Painter.Revision}|{Cfg.GameNormalGreenDown}|{scan.GetHashCode()}|{Cfg.Show3DColors}|{sceneHair}|{scenePart}";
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
        var colors = scan.Groups.Select(g => g.Diffuse != null ? Ws.Painter.Display(g.Diffuse) : null).ToArray();
        var normals = scan.Groups.Select(g => g.Normal != null ? Ws.Painter.Display(g.Normal) : null).ToArray();
        var plainNormals = scan.Groups.Select(g => g.Normal?.Image).ToArray();
        var masks = scan.Groups.Select(g => g.Mask != null ? Ws.Painter.Display(g.Mask) : null).ToArray();
        var s = scene!;
        var c = cam;
        var green = Cfg.GameNormalGreenDown;
        var tones = Cfg.Show3DColors ? scan.Colors : null;
        var look = sceneLook;
        renderCts?.Cancel();
        var cts = renderCts = new CancellationTokenSource();
        requestedKey = key;
        renderTask = Task.Run(() =>
        {
            var allColors = new List<RgbaImage?>(colors.Length + look.Count);
            var allNormals = new List<RgbaImage?>(normals);
            for (var i = 0; i < colors.Length; i++)
                allColors.Add(Tinted(scan, i, colors[i], normals[i], tones));
            foreach (var l in look)
            {
                allColors.Add(LookColor(l, tones));
                allNormals.Add(l.Material.Normal);
            }
            return SoftRenderer.Render(s, allColors, allNormals, green, c, w, h, cts.Token, masks, s.Seams(plainNormals, green));
        }, cts.Token);
    }

    /// <summary>A skin's colour as the game shows it (your skin tone, lips and face paint); kept while its texture stays the same.</summary>
    private RgbaImage? Tinted(BodyScan scan, int index, RgbaImage? color, RgbaImage? normal, CharacterColors? tones)
    {
        if (color == null)
            return color;
        var group = scan.Groups[index];
        // The face paint as painted now (one side of the face, FacePaintSkin), else as worn.
        var paint = scan.FacePaintSkin?.Diffuse is { } paintTex && Ws.Painter.Baked.TryGetValue(paintTex.GamePath, out var painted) ? painted : scan.FacePaint;
        if (tones == null)
        {
            // Without the character's colours, only what was painted on one side of the face is laid on, untinted.
            if (group.Key != scan.MainFaceKey || ReferenceEquals(paint, scan.FacePaint) || paint == null)
                return color;
            tones = new CharacterColors { Skin = Vector3.One, LipOpacity = 0, FacePaint = Vector4.One,
                                          FacePaintScaleU = scan.Colors?.FacePaintScaleU ?? 1f, FacePaintOffsetU = scan.Colors?.FacePaintOffsetU ?? 0f };
        }
        if (tintCache.TryGetValue(index, out var known) && ReferenceEquals(known.Color, color) && ReferenceEquals(known.Normal, normal) &&
            known.Tones == tones && ReferenceEquals(known.Paint, paint))
            return known.Result;
        var tinted = CharacterLook.Skin(color, normal, tones, group.Key == scan.MainFaceKey, paint, group.Surfaces);
        tintCache[index] = (color, normal, tones, paint, tinted);
        return tinted;
    }

    /// <summary>The colour of something drawn around the skin (eyes, hair…), worked out once per set of colours.</summary>
    private RgbaImage LookColor(LookPart l, CharacterColors? tones)
    {
        var key = (l.Material, l.Side, tones != null);
        if (lookCache.TryGetValue(key, out var known))
            return known;
        return lookCache[key] = CharacterLook.Albedo(l.Material, tones ?? CharacterColors.Neutral, l.Side);
    }

    // ------------------------------------------------------------------ handles of the selected sticker

    /// <summary>Corner handles (size) and a circle above the top edge (turn), like on the flat texture.</summary>
    private readonly Dictionary<(Guid, bool), (object Key, Vector3[]? Ring)> wrapOutlines = new();

    /// <summary>A wrapped layer's outline round its limb (or its mirror copy's), kept while it stays in place.</summary>
    private Vector3[]? WrapOutline(Layer l, bool mirrored)
    {
        if (Ws.Scan is not { } scan)
            return null;
        var key = (object)(l.Origin, l.Direction, l.Up, l.WorldSize, l.Rotation, l.Mirror, l.Bend, l.IsTall, scan);
        if (wrapOutlines.TryGetValue((l.Id, mirrored), out var known) && Equals(known.Key, key))
            return known.Ring;
        var placed = mirrored ? Symmetry.Mirrored(l) : l;
        var limb = LimbFit.Fit(placed.Origin, placed.Direction, scan.Groups.SelectMany(g => g.Surfaces));
        var ring = limb == null ? null : new Projection(placed, limb).WrappedOutline();
        wrapOutlines[(l.Id, mirrored)] = (key, ring);
        return ring;
    }

    private void DrawGizmo3D(ImDrawListPtr dl, Vector2[] pts, uint col)
    {
        var center = (pts[0] + pts[1] + pts[2] + pts[3]) / 4;
        var top = (pts[0] + pts[1]) / 2;
        var up = top - (pts[2] + pts[3]) / 2;
        up = up.LengthSquared() > 1e-6f ? Vector2.Normalize(up) : new Vector2(0, -1);
        var turn = top + up * S(22);
        dl.AddLine(top, turn, col, S(1.5f));
        dl.AddCircleFilled(turn, S(6), 0xC0000000);
        dl.AddCircle(turn, S(6), col, 0, S(2));
        foreach (var p in pts)
        {
            dl.AddCircleFilled(p, S(6), 0xC0000000);
            dl.AddCircleFilled(p, S(4.5f), col);
        }
        gizmoCorners = pts;
        gizmoTurn = turn;
        gizmoCenter = center;
    }

    private bool OnTurnHandle(Vector2 mouse) => gizmoCorners != null && Vector2.Distance(mouse, gizmoTurn) <= S(9);

    private bool OnCornerHandle(Vector2 mouse) => gizmoCorners != null && gizmoCorners.Any(p => Vector2.Distance(mouse, p) <= S(8));

    /// <summary>
    /// True when the mouse is inside the selected sticker's box on screen: anywhere in it grabs it, also over a gap
    /// between the legs or a part of the skin the picture does not reach.
    /// </summary>
    private bool InGizmoBox(Vector2 mouse)
    {
        if (gizmoCorners is not { } q)
            return false;
        float? sign = null;
        for (var i = 0; i < 4; i++)
        {
            var a = q[i];
            var b = q[(i + 1) % 4];
            var cross = (b.X - a.X) * (mouse.Y - a.Y) - (b.Y - a.Y) * (mouse.X - a.X);
            if (MathF.Abs(cross) < 1e-3f)
                continue;
            var sg = MathF.Sign(cross);
            if (sign is { } prev && prev != sg)
                return false;
            sign = sg;
        }
        return sign != null;
    }

    /// <summary>The mouse's place on the selected sticker's box, from its centre along its sides (−0.5 to 0.5 each).</summary>
    private Vector2 BoxLocal(Vector2 mouse)
    {
        var q = gizmoCorners!;
        var ex = (q[1] - q[0] + q[2] - q[3]) / 2;
        var ey = (q[3] - q[0] + q[2] - q[1]) / 2;
        var d = mouse - gizmoCenter;
        var det = ex.X * ey.Y - ex.Y * ey.X;
        if (MathF.Abs(det) < 1e-4f)
            return Vector2.Zero;
        return new Vector2((d.X * ey.Y - d.Y * ey.X) / det, (ex.X * d.Y - ex.Y * d.X) / det);
    }

    /// <param name="hit">The body point under the mouse, when there is one.</param>
    private void BeginMoveLayer(Layer l, Vector2 mouse, Vector3? hit, Vector2 origin, float scale, int w, int h)
    {
        var inBox = Ed.SelectedId == l.Id && InGizmoBox(mouse);
        Ed.SelectedId = l.Id;
        grabScreenOffset = cam.ToScreen(l.Origin, w, h, out var c, out _) ? origin + c / scale - mouse : Vector2.Zero;
        if (hit is { } p)
        {
            var axes = Projection.Axes(l);
            grabLocal = new Vector2(Vector3.Dot(p - l.Origin, axes.Right), Vector3.Dot(p - l.Origin, axes.Down));
        }
        else
            grabLocal = inBox ? BoxLocal(mouse) * l.WorldSize : Vector2.Zero;
        Ed.Begin();
        drag3D = Drag3D.MoveLayer;
    }

    /// <summary>
    /// Moves the sticker with the mouse, keeping the point that was grabbed under it: its centre goes where it lands on
    /// the skin; when the centre would be off the body, the grabbed point is put under the mouse instead.
    /// </summary>
    private void MoveLayerTo(Layer l, Vector2 mouse, Vector2 origin, Vector2 avail)
    {
        if (PickAt(mouse + grabScreenOffset, origin, avail, out var p, out var n))
        {
            Placement.Aim(l, p, n, l.Up);
            return;
        }
        if (!PickAt(mouse, origin, avail, out p, out n))
            return;
        Placement.Aim(l, p, n, l.Up);
        var pr = Projection.Axes(l);
        l.Origin = p - pr.Right * grabLocal.X - pr.Down * grabLocal.Y;
    }

    /// <summary>
    /// Which way the sticker turns on screen when its rotation grows: +1 or −1, found by turning it a little and seeing
    /// where its top goes (it depends on which side of the body it is seen from).
    /// </summary>
    private float TurnSign(Layer l, Vector2 origin, float scale, int w, int h)
    {
        Vector2? TopAt(float rotation)
        {
            var probe = l.Snapshot();
            probe.Rotation = rotation;
            var c = Projection.WorldCorners(probe);
            if (!cam.ToScreen((c[0] + c[1]) / 2, w, h, out var a, out _) || !cam.ToScreen((c[0] + c[1] + c[2] + c[3]) / 4, w, h, out var m, out _))
                return null;
            return (a - m) / scale;
        }
        var t0 = TopAt(l.Rotation);
        var t1 = TopAt(l.Rotation + 0.05f);
        if (t0 is not { } a0 || t1 is not { } a1)
            return 1f;
        var cross = a0.X * a1.Y - a0.Y * a1.X; // > 0: clockwise on screen (y points down)
        return cross >= 0 ? 1f : -1f;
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
        var sel = Ed.Selected is { Mode: PlacementMode.Projected } l ? l : null;

        if (hovered && io.MouseWheel != 0)
        {
            if (sel != null && (io.KeyCtrl || io.KeyAlt))
            {
                // Painted at once, one undo step and one write once the wheel stops.
                var wheel = io.MouseWheel;
                var ctrl = io.KeyCtrl;
                Ed.Burst(() =>
                {
                    if (ctrl)
                    {
                        // The depth grows with the size, keeping any depth set by hand in proportion.
                        var k = MathF.Pow(1.08f, wheel);
                        sel.WorldSize = Vector2.Max(sel.WorldSize * k, new Vector2(0.005f));
                        sel.Depth = Math.Clamp(sel.Depth * k, 0.005f, 0.4f);
                    }
                    else
                        sel.Rotation = MathF.IEEERemainder(sel.Rotation + wheel * 5f * MathF.PI / 180f, MathF.PI * 2);
                });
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
        var brush = Painting ? Ed.Selected : null;
        if (brush != null && (hovered || drag3D == Drag3D.Paint))
        {
            var dl = ImGui.GetWindowDrawList();
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                var projection = BodyProjection(brush);
                var hit0 = BrushOnBody(brush, projection, mouse, origin, avail);
                if (hit0.Any && !(tool == Tool.Brush && hit0.St is { } pick && PickColor(brush, pick)))
                {
                    BeginStroke(brush, projection);
                    StrokeAt(hit0);
                    lastSurfacePoint = hit0.Dab?.Point;
                    lastMouse3D = mouse;
                    drag3D = Drag3D.Paint;
                }
            }
            // While painting: where the stroke goes. Otherwise only to show where a mirror image would paint.
            var hit = drag3D == Drag3D.Paint ? BrushOnBody(brush, strokeProjection, mouse, origin, avail)
                : Cfg.BrushMirror || brush.Symmetric ? BrushOnBody(brush, BodyProjection(brush), mouse, origin, avail) : default;
            if (drag3D == Drag3D.Paint)
            {
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || strokeLayer != brush)
                {
                    EndStroke();
                    drag3D = Drag3D.None;
                }
                else if (mouse != lastMouse3D)
                {
                    if (hit.Dab != null || SurfacePaints(brush))
                        SurfaceStrokeAlong(brush, lastMouse3D, mouse, origin, avail);
                    else
                        StrokeAt(hit);
                    lastMouse3D = mouse;
                }
                DrawBrushCursor(dl, mouse);
                DrawMirrorCursor3D(dl, hit, origin, avail);
                return;
            }
            DrawBrushCursor(dl, mouse);
            DrawMirrorCursor3D(dl, hit, origin, avail);
        }

        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && brush == null && sel != null && (OnTurnHandle(mouse) || OnCornerHandle(mouse)))
        {
            drag3D = OnTurnHandle(mouse) ? Drag3D.TurnLayer : Drag3D.ScaleLayer;
            gizmoStartMouse = lastMouse3D = mouse;
            gizmoStartSize = sel.WorldSize;
            gizmoStartDepth = sel.Depth;
            gizmoStartRotation = sel.Rotation;
            gizmoTurnSign = TurnSign(sel, origin, scale, w, h);
            Ed.Begin();
        }
        else if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            lastMouse3D = mouse;
            drag3D = Drag3D.Orbit;
            // Shift+drag always turns the view, also over a sticker.
            if (brush == null && !io.KeyShift)
            {
                // The selected layer first (anywhere in its box), then the topmost projected layer under the mouse.
                var picked = PickAt(mouse, origin, avail, out var p, out var n);
                var hit = picked ? p : (Vector3?)null;
                if (sel != null && io.KeyAlt && (InGizmoBox(mouse) || picked && Covers(sel, p, n)))
                {
                    // Alt: slide it with the mouse without putting it back on the skin.
                    Ed.Begin();
                    drag3D = Drag3D.SlideLayer;
                }
                else if (sel != null && InGizmoBox(mouse))
                    BeginMoveLayer(sel, mouse, hit, origin, scale, w, h);
                else if (picked)
                {
                    var onFace = SkinUnder(mouse, origin, avail)?.IsFace;
                    var under = sel != null && Covers(sel, p, n) && Reaches(sel, onFace) ? sel
                              : Layers.LastOrDefault(x => x.Visible && x.Mode == PlacementMode.Projected && x.WorldSize != Vector2.Zero && Covers(x, p, n) && Reaches(x, onFace));
                    if (under != null)
                        BeginMoveLayer(under, mouse, hit, origin, scale, w, h);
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
                if (Ed.Selected is { Mode: PlacementMode.Projected } moving && mouse != lastMouse3D)
                {
                    MoveLayerTo(moving, mouse, origin, avail);
                    Ed.Live();
                    lastMouse3D = mouse;
                }
                break;
            case Drag3D.SlideLayer when ImGui.IsMouseDown(ImGuiMouseButton.Left):
                if (Ed.Selected is { Mode: PlacementMode.Projected } sliding && mouse != lastMouse3D
                    && cam.ToScreen(sliding.Origin, w, h, out _, out var depth))
                {
                    // Follows the mouse exactly in the view plane, at the sticker's distance.
                    var px = (mouse - lastMouse3D) * scale;
                    sliding.Origin += (cam.Right * px.X - cam.Up * px.Y) * (depth / cam.Focal(h));
                    Ed.Live();
                    lastMouse3D = mouse;
                }
                break;
            case Drag3D.ScaleLayer when ImGui.IsMouseDown(ImGuiMouseButton.Left) && sel != null:
            {
                var start = Vector2.Distance(gizmoCenter, gizmoStartMouse);
                if (start > 1)
                {
                    // Bigger or smaller by how far the mouse is from the centre; the depth follows in proportion.
                    var k = Vector2.Distance(gizmoCenter, mouse) / start;
                    sel.WorldSize = Vector2.Max(gizmoStartSize * k, new Vector2(0.005f));
                    sel.Depth = Math.Clamp(gizmoStartDepth * k, 0.005f, 0.4f);
                    Ed.Live();
                }
                break;
            }
            case Drag3D.TurnLayer when ImGui.IsMouseDown(ImGuiMouseButton.Left) && sel != null:
            {
                var a0 = MathF.Atan2(gizmoStartMouse.Y - gizmoCenter.Y, gizmoStartMouse.X - gizmoCenter.X);
                var a1 = MathF.Atan2(mouse.Y - gizmoCenter.Y, mouse.X - gizmoCenter.X);
                var angle = gizmoStartRotation + gizmoTurnSign * MathF.IEEERemainder(a1 - a0, MathF.PI * 2);
                if (io.KeyShift) // steps of 15°
                    angle = MathF.Round(angle / (MathF.PI / 12)) * (MathF.PI / 12);
                sel.Rotation = MathF.IEEERemainder(angle, MathF.PI * 2);
                Ed.Live();
                break;
            }
            case Drag3D.MoveLayer or Drag3D.SlideLayer or Drag3D.ScaleLayer or Drag3D.TurnLayer:
                Ed.End();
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

        if (hovered && drag3D == Drag3D.None && sel != null && brush == null)
        {
            if (OnTurnHandle(mouse))
                ImGui.SetTooltip(T("Turn (Shift: steps of 15°)", "Girar (Mayús: pasos de 15°)"));
            else if (OnCornerHandle(mouse))
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNwse);
                ImGui.SetTooltip(T("Size", "Tamaño"));
            }
            else if (!io.KeyShift && (InGizmoBox(mouse) || PickAt(mouse, origin, avail, out var hp, out var hn) && Covers(sel, hp, hn)))
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
    }

    // ------------------------------------------------------------------ fine placement (keys and buttons)

    /// <summary>
    /// The arrow keys in the 3D view, for the selected sticker, a small step each press (held: repeats; Shift: bigger).
    /// Arrows: slide · Ctrl+arrows: tilt · Alt+left/right: turn · Alt+up/down: size · Page up/down: out of / into the skin.
    /// None of them puts it back on the skin. One undo step per burst.
    /// </summary>
    private bool Nudge3DShortcuts()
    {
        if (view != View.Body || Painting || Ed.Selected is not { Mode: PlacementMode.Projected } l || l.WorldSize == Vector2.Zero)
            return false;
        var io = ImGui.GetIO();
        var d = Vector2.Zero;
        if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow)) d.X -= 1;
        if (ImGui.IsKeyPressed(ImGuiKey.RightArrow)) d.X += 1;
        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow)) d.Y += 1;
        if (ImGui.IsKeyPressed(ImGuiKey.DownArrow)) d.Y -= 1;
        var inOut = (ImGui.IsKeyPressed(ImGuiKey.PageUp) ? 1 : 0) - (ImGui.IsKeyPressed(ImGuiKey.PageDown) ? 1 : 0);
        if (d == Vector2.Zero && inOut == 0)
            return false;
        var big = io.KeyShift;
        if (inOut != 0)
            Nudge3D(l, NudgeKind.Push, new Vector2(inOut, 0), big);
        if (d == Vector2.Zero)
            return true;
        if (io.KeyCtrl)
            Nudge3D(l, NudgeKind.Tilt, d, big);
        else if (io.KeyAlt)
        {
            if (d.X != 0)
                Nudge3D(l, NudgeKind.Turn, new Vector2(d.X, 0), big);
            if (d.Y != 0)
                Nudge3D(l, NudgeKind.Size, new Vector2(d.Y, 0), big);
        }
        else
            Nudge3D(l, NudgeKind.Slide, d, big);
        return true;
    }

    private enum NudgeKind { Slide, Push, Tilt, Turn, Size }

    /// <summary>
    /// One small step of a sticker: slide 1 mm (Shift: 1 cm), in/out 1 mm (Shift: 1 cm), tilt 1° (Shift: 5°), turn 1°
    /// (Shift: 15°), size 1% (Shift: 10%). <paramref name="d"/>: x right/left, y up/down, each −1, 0 or 1.
    /// </summary>
    private void Nudge3D(Layer l, NudgeKind kind, Vector2 d, bool big)
    {
        const float Deg = MathF.PI / 180f;
        Ed.Burst(() =>
        {
            switch (kind)
            {
                case NudgeKind.Slide:
                    Placement.Slide(l, d.X * (big ? 0.01f : 0.001f), d.Y * (big ? 0.01f : 0.001f));
                    break;
                case NudgeKind.Push:
                    Placement.Push(l, d.X * (big ? 0.01f : 0.001f));
                    break;
                case NudgeKind.Tilt:
                    // Up: its top comes towards you; right: its face turns to the right.
                    Placement.Tilt(l, d.Y * (big ? 5f : 1f) * Deg, d.X * (big ? 5f : 1f) * Deg);
                    break;
                case NudgeKind.Turn:
                    l.Rotation = MathF.IEEERemainder(l.Rotation + d.X * (big ? 15f : 1f) * Deg, MathF.PI * 2);
                    break;
                case NudgeKind.Size:
                    var k = MathF.Pow(big ? 1.1f : 1.01f, d.X);
                    l.WorldSize = Vector2.Max(l.WorldSize * k, new Vector2(0.005f));
                    l.Depth = Math.Clamp(l.Depth * k, 0.005f, 0.4f);
                    break;
            }
        });
    }

    /// <summary>True while the 3D view is on screen, so a sticker can be put back on the skin under it.</summary>
    private bool CanStickToSkin => view == View.Body && frame != null && DateTime.UtcNow - canvasShown < TimeSpan.FromSeconds(1);

    /// <summary>Puts a sticker back on the skin seen under its centre, facing it straight (undoes sliding and tilting).</summary>
    private bool StickToSkin(Layer l)
    {
        if (!CanStickToSkin || !cam.ToScreen(l.Origin, canvasW, canvasH, out var sp, out _))
            return false;
        if (!PickAt(canvasOrigin + sp / canvasScale, canvasOrigin, canvasAvail, out var p, out var n))
            return false;
        Ed.Edit(() => Placement.Aim(l, p, n, l.Up));
        return true;
    }

    /// <summary>Turns a sticker to face the view as it is now (undoes a tilt; it stays where it is).</summary>
    private void FaceView(Layer l)
    {
        var c = cam;
        Ed.Edit(() =>
        {
            l.Direction = c.Forward;
            l.Up = c.Up;
        });
    }

    private bool Covers(Layer l, Vector3 p, Vector3 n) => BodyProjection(l).Map(default, p, n, out _, out _);

    /// <summary>The skin under the mouse in the 3D view (null off the body).</summary>
    private SkinGroup? SkinUnder(Vector2 mouse, Vector2 origin, Vector2 avail)
    {
        if (frame == null || Ws.Scan is not { } scan || !FramePixel(mouse, origin, avail, out var x, out var y))
            return null;
        var i = frame.Skin[y * frame.Width + x];
        return i >= 0 && i < scan.Groups.Count ? scan.Groups[i] : null;
    }

    /// <summary>True when a sticker paints the face (<paramref name="onFace"/>) or the body under the mouse (<see cref="Layer.Reach"/>).</summary>
    private bool Reaches(Layer l, bool? onFace)
    {
        if (onFace is not { } face || Ws.Scan is not { Face: not null } scan)
            return true;
        return l.Reach switch
        {
            SkinReach.Both => true,
            SkinReach.Face => face,
            SkinReach.Body => !face,
            _ => Services.TextureJob.CentreOnFace(l, scan.Groups) == face,
        };
    }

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
