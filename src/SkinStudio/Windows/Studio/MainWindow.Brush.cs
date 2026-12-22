using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The brush and the eraser. On a layer painted in Body Studio (<see cref="Layer.Painted"/>) the brush paints colour,
/// relief or shine on its picture and the eraser takes it away. On a picture you added they paint the layer's mask
/// instead (what part of the picture shows): the eraser hides, the brush brings back; the picture file is never
/// changed and "Show all again" undoes every stroke at once. Both work on the flat texture and on the body in 3D,
/// with a choice of tips (round, airbrush, pencil, spray, chalk).
/// </summary>
internal sealed partial class MainWindow
{
    private enum Tool { Move, Erase, Brush }
    private Tool tool = Tool.Move;

    private MaskStroke? stroke;
    /// <summary>The painted layers one brush stroke paints: the selected one and those painted with it (a scar's relief, colour and shine).</summary>
    private readonly List<(Layer Layer, PaintStroke Stroke)> paintStrokes = new();
    private Layer? strokeLayer;
    private Projection strokeProjection;
    private Vector2 lastBrushMouse = new(float.NaN);

    /// <summary>The eraser or the brush is in hand and the selected layer has a picture to paint on.</summary>
    private bool Painting => tool != Tool.Move && Ed.Selected is { Image: not null };

    private float BrushPixels => S(Cfg.BrushSize);

    /// <summary>The thinnest brush: a tenth of a screen pixel of radius. Below a pixel of the picture the line stays
    /// one pixel wide and gets fainter instead (a hairline: fine scars, stitches), zoom in for sharper ones.</summary>
    private const float MinBrushSize = 0.1f;

    /// <summary>The hardest edge a scar's relief is painted with: a rounded ridge.</summary>
    private const float ScarHardness = 0.3f;

    private BrushSettings BrushNow() =>
        new(Cfg.BrushTip, 1f - Cfg.BrushSoftness, Cfg.BrushStrength, Math.Clamp(Cfg.BrushFlow, 0.02f, 1f), Environment.TickCount, CurrentStamp,
            Math.Clamp(Cfg.BrushTaper, 0f, 0.5f));

    private static string TipName(BrushTip t) => t switch
    {
        BrushTip.Airbrush => T("Airbrush", "Aerógrafo"),
        BrushTip.Pencil => T("Pencil", "Lápiz"),
        BrushTip.Spray => T("Spray", "Spray"),
        BrushTip.Chalk => T("Chalk", "Tiza"),
        BrushTip.Image => T("Picture", "Imagen"),
        _ => T("Round", "Redondo"),
    };

    private static string TipHelp(BrushTip t) => t switch
    {
        BrushTip.Airbrush => T("Soft and building up as you go over the same spot: shading, blush, bruises, dirt.",
                               "Suave y se acumula al pasar por el mismo sitio: sombras, rubor, moratones, suciedad."),
        BrushTip.Pencil => T("A hard edge without smoothing: fine lines and small details.", "Borde duro sin suavizar: líneas finas y detalles pequeños."),
        BrushTip.Spray => T("Scattered speckles: freckles, pores, stubble, grime.", "Motitas dispersas: pecas, poros, barba incipiente, mugre."),
        BrushTip.Chalk => T("Grainy and broken, like a dry brush on rough skin: scuffs, worn ink, texture.",
                            "Granulado y roto, como un pincel seco sobre piel rugosa: rozaduras, tinta gastada, textura."),
        BrushTip.Image => T("A picture stamped along the stroke, like Photoshop or Procreate brushes: import your own (.abr, .brushset, .sut, pictures).",
                            "Una imagen estampada a lo largo del trazo, como los pinceles de Photoshop o Procreate: importa los tuyos (.abr, .brushset, .sut, imágenes)."),
        _ => T("Round with the softness you choose: the all-purpose brush.", "Redondo con la suavidad que elijas: el pincel para todo."),
    };

    // ------------------------------------------------------------------ panel

    private void DrawTools(Layer l)
    {
        var toolsStart = ImGui.GetCursorScreenPos();
        Ui.Section(T("Eraser and brush", "Borrador y pincel"), FontAwesomeIcon.PaintBrush,
                   right: !l.Painted && l.Mask is { IsFull: false } ? T("· part hidden", "· parte oculta") : null);
        ToolButton(Tool.Move, FontAwesomeIcon.ArrowsAlt, T("Move and place (V)", "Mover y colocar (V)"));
        ImGui.SameLine();
        ToolButton(Tool.Brush, FontAwesomeIcon.PaintBrush, l.Painted
            ? T("Brush (B): paints on this layer.", "Pincel (B): pinta en esta capa.")
            : T("Brush (B): brings back what the eraser hid. To paint freely, add a paint layer (the brush button above the layers).",
                "Pincel (B): recupera lo que ocultó el borrador. Para pintar libremente, añade una capa de pintura (el botón del pincel encima de las capas)."));
        ImGui.SameLine();
        ToolButton(Tool.Erase, FontAwesomeIcon.Eraser, l.Painted
            ? T("Eraser (E): takes away what you painted.", "Borrador (E): quita lo que pintaste.")
            : T("Eraser (E): hides part of the picture. Nothing is lost: the brush brings it back.",
                "Borrador (E): oculta parte de la imagen. No se pierde nada: el pincel la recupera."));
        ImGui.SameLine();
        MirrorStrokeToggle();
        if (!l.Painted && l.Mask is { } m && !m.IsFull)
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
        if (tool == Tool.Brush && !l.Painted && (l.Mask == null || l.Mask.IsFull))
            Ui.Hint(T("Nothing is hidden on this picture, so the brush has nothing to bring back. To paint, add a paint layer with the brush button above the layers.",
                      "No hay nada oculto en esta imagen, así que el pincel no tiene nada que recuperar. Para pintar, añade una capa de pintura con el botón del pincel encima de las capas."));

        if (tool != Tool.Move)
        {
            var w = FieldWidth;
            if (tool == Tool.Brush && l.Painted)
                DrawPaintValue(l, w);
            if (l.Painted && l.LinkId.Length > 0 && l.Kind == LayerKind.Color && Ws.Group(l.GroupKey) is { Diffuse.Overlay: true })
                DrawScarBrushes(l);
            else if (l.Painted && l.LinkId.Length > 0 && PaintedWith(l).Count > 1)
            {
                Ui.Hint(T("A scar: each stroke paints its relief, colour and shine at once (hide one of them to leave it out). Thin lines: a small, soft brush, zoomed in.",
                          "Una cicatriz: cada trazo pinta a la vez su relieve, su color y su brillo (oculta uno para dejarlo fuera). Líneas finas: pincel pequeño y suave, con zoom."));
                DrawScarBrushes(l);
            }
            var tip = (int)Cfg.BrushTip;
            var tips = Enum.GetValues<BrushTip>();
            if (Ui.Segmented("tip", tips.Select(t => ((FontAwesomeIcon?)null, TipName(t), (string?)TipHelp(t))).ToArray(), ref tip, true))
            {
                Cfg.BrushTip = (BrushTip)tip;
                plugin.SaveConfig();
            }
            if (Cfg.BrushTip == BrushTip.Image)
                DrawStampPicker();
            DrawStrokePreview(ImGui.GetContentRegionAvail().X);
            var size = Cfg.BrushSize;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(T("Brush size", "Tamaño del pincel"), ref size, MinBrushSize, 300f, size < 1 ? "%.2f px" : size < 10 ? "%.1f px" : "%.0f px", ImGuiSliderFlags.Logarithmic))
                Cfg.BrushSize = size;
            if (ImGui.IsItemDeactivatedAfterEdit())
                plugin.SaveConfig();
            Tooltip(T("[ and ] also change it.", "[ y ] también lo cambian."));
            if (Cfg.BrushTip is BrushTip.Round or BrushTip.Chalk)
            {
                var soft = Cfg.BrushSoftness;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Softness", "Suavidad"), ref soft, 0f, 1f, "%.2f"))
                    Cfg.BrushSoftness = soft;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
                Tooltip(T("0: a hard edge. 1: fades from the centre out.", "0: borde duro. 1: se difumina desde el centro."));
            }
            if (Cfg.BrushTip == BrushTip.Airbrush)
            {
                var flow = Cfg.BrushFlow;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Flow", "Flujo"), ref flow, 0.02f, 1f, "%.2f", ImGuiSliderFlags.Logarithmic))
                    Cfg.BrushFlow = flow;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
                Tooltip(T("How much each pass adds: low builds up slowly as you go over the same spot.",
                          "Cuánto añade cada pasada: bajo se acumula poco a poco al pasar por el mismo sitio."));
            }
            if (CurrentStamp is { } stampNow)
                DrawStampSettings(stampNow, w);
            // A picture tip keeps its own shape: no taper.
            if (l.Painted && !(Cfg.BrushTip == BrushTip.Image && CurrentStamp is { Loaded: true }))
            {
                var taper = Cfg.BrushTaper * 100f;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Taper", "Afinar puntas"), ref taper, 0f, 50f, "%.0f %%"))
                    Cfg.BrushTaper = taper / 100f;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
                Tooltip(T("How much of each stroke narrows to a point at both ends, like a cut or a scar. It is applied when you lift the brush. 0: the same width all along.",
                          "Cuánto de cada trazo se estrecha hasta acabar en punta por los dos extremos, como un corte o una cicatriz. Se aplica al levantar el pincel. 0: el mismo ancho en todo el trazo."));
            }
            var strength = Cfg.BrushStrength;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(T("Strength", "Fuerza"), ref strength, 0.05f, 1f, "%.2f"))
                Cfg.BrushStrength = strength;
            if (ImGui.IsItemDeactivatedAfterEdit())
                plugin.SaveConfig();
            Tooltip(l.Painted
                ? T("How much one stroke paints or erases (its opacity). Going over the same spot in one stroke doesn't add up; a new stroke does.",
                    "Cuánto pinta o borra cada trazo (su opacidad). Pasar por el mismo sitio en un trazo no suma; un trazo nuevo sí.")
                : T("How much one stroke erases or brings back. Lower it to fade parts of the tattoo little by little.",
                    "Cuánto borra o recupera cada trazo. Bájala para ir desvaneciendo partes del tatuaje poco a poco."));
            Ui.Hint(l.Mode == PlacementMode.Uv
                ? T("Paint over the layer on the texture or on the body.", "Pinta sobre la capa en la textura o en el cuerpo.")
                : T("Paint over the layer on the body (3D view).", "Pinta sobre la capa en el cuerpo (vista 3D)."));
            if (SidesShared(l))
            {
                Ui.Callout(FontAwesomeIcon.InfoCircle, Ui.Accent, T("Both sides share this texture", "Los dos lados comparten esta textura"),
                           T("The game draws this skin's texture on both halves (its texture holds only one half), so whatever you paint shows on both sides, with or without mirror strokes.",
                             "El juego dibuja la textura de esta piel en las dos mitades (su textura solo tiene una mitad), así que lo que pintes se ve en los dos lados, con o sin trazos en espejo."));
                if (!Cfg.SplitFaceSides && l.GroupKey == Ws.Scan?.MainFaceKey && !Ws.Scanning &&
                    Ui.Button(FontAwesomeIcon.Columns, T("Paint each side on its own", "Pintar cada lado por separado"), true))
                    SetFaceSides(true);
            }
            if (Ws.Group(l.GroupKey) is { SidesSplit: true } && !Cfg.BrushMirror)
                Ui.Hint(T("Paints only the side you paint on. For both at once: mirror strokes (M).",
                          "Pinta solo el lado donde pintas. Para los dos a la vez: trazos en espejo (M)."));
            if (SidesShared(l) && Ws.Scan?.FacePaintSkin != null && l.Kind == LayerKind.Color)
                Ui.Hint(T("For colour on one side only, choose the skin “Face paint · one side” and paint there.",
                          "Para color en un solo lado, elige la piel “Pintura facial · un lado” y pinta ahí."));
            else if (Cfg.BrushMirror)
                Ui.Hint(l.Mode == PlacementMode.Uv
                    ? T("Mirror strokes: the faint circle shows where the other side is painted. It only paints this layer, so the other side has to be on it too.",
                        "Trazos en espejo: el círculo tenue muestra dónde se pinta el otro lado. Solo pinta esta capa, así que el otro lado también tiene que estar en ella.")
                    : T("Mirror strokes: the faint circle shows where the other side is painted, where this sticker reaches it (on a sticker painted on both sides, always).",
                        "Trazos en espejo: el círculo tenue muestra dónde se pinta el otro lado, donde esta calcomanía llega (en una calcomanía en ambos lados, siempre)."));
        }
        Spot("left.tools", toolsStart);
    }

    /// <summary>What the brush paints on a painted layer: a colour, raised or sunk relief, or how shiny.</summary>
    private void DrawPaintValue(Layer l, float w)
    {
        switch (l.Kind)
        {
            case LayerKind.Color when l.PaintValue is { } ownColour:
            {
                var c = ownColour;
                ImGui.SetNextItemWidth(w);
                if (ImGui.ColorEdit4(T("Colour", "Color") + "##own", ref c, ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.AlphaBar))
                    l.PaintValue = c;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
                Tooltip(T("This layer's own colour (its alpha is how strongly a stroke tints).", "El color propio de esta capa (su alfa es cuánto tiñe cada trazo)."));
                break;
            }
            case LayerKind.Color:
            {
                var c = Cfg.BrushColor;
                ImGui.SetNextItemWidth(w);
                if (ImGui.ColorEdit4(T("Colour", "Color"), ref c, ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.AlphaBar))
                    Cfg.BrushColor = c;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
                Tooltip(T("The colour the brush paints. Alt+click on the layer picks a colour from it.",
                          "El color que pinta el pincel. Alt+clic sobre la capa toma un color de ella."));
                break;
            }
            case LayerKind.Normal:
            {
                var raise = Cfg.BrushRaises ? 0 : 1;
                if (Ui.Segmented("raise", new (FontAwesomeIcon?, string, string?)[]
                    {
                        (FontAwesomeIcon.ArrowUp, T("Raise", "Levantar"), T("Paints bumps: scars, veins, muscles, welts.", "Pinta bultos: cicatrices, venas, músculos, ronchas.")),
                        (FontAwesomeIcon.ArrowDown, T("Sink", "Hundir"), T("Paints dents: cuts, wrinkles, engraved lines.", "Pinta hendiduras: cortes, arrugas, líneas grabadas.")),
                    }, ref raise, true))
                {
                    Cfg.BrushRaises = raise == 0;
                    plugin.SaveConfig();
                }
                Ui.Hint(T("The eraser flattens it again. The layer's Strength sets how deep it all looks.",
                          "El borrador lo vuelve a aplanar. La Intensidad de la capa decide lo profundo que se ve todo."));
                break;
            }
            default:
            {
                if (l.PaintValue is { } ownValue)
                {
                    var own = ownValue.X;
                    ImGui.SetNextItemWidth(w);
                    if (ImGui.SliderFloat(T("Value", "Valor") + "##own", ref own, 0f, 1f, "%.2f"))
                        l.PaintValue = new Vector4(own, own, own, 1);
                    if (ImGui.IsItemDeactivatedAfterEdit())
                        plugin.SaveConfig();
                    break;
                }
                var v = Cfg.BrushShine;
                ImGui.SetNextItemWidth(w);
                if (ImGui.SliderFloat(T("Value", "Valor"), ref v, 0f, 1f, "%.2f"))
                    Cfg.BrushShine = v;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.SaveConfig();
                Tooltip(T("What the brush paints on the channel: 1 high (usually shinier), 0 low (usually matte).",
                          "Lo que pinta el pincel en el canal: 1 alto (normalmente más brillo), 0 bajo (normalmente mate)."));
                break;
            }
        }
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
            tool = Tool.Brush;
        else if (ImGui.IsKeyPressed(ImGuiKey.M, false))
        {
            Cfg.BrushMirror = !Cfg.BrushMirror;
            plugin.SaveConfig();
        }
        else if (ImGui.IsKeyPressed(ImGuiKey.LeftBracket))
        {
            Cfg.BrushSize = MathF.Max(MinBrushSize, Cfg.BrushSize / 1.2f);
            plugin.SaveConfig();
        }
        else if (ImGui.IsKeyPressed(ImGuiKey.RightBracket))
        {
            Cfg.BrushSize = MathF.Min(300f, Cfg.BrushSize * 1.2f);
            plugin.SaveConfig();
        }
    }

    // ------------------------------------------------------------------ strokes

    /// <summary>A ready-made brush for scars: its size, edge, taper and strength, the scar's colour and raised or sunk.</summary>
    private sealed record ScarBrush(string Label, string Tip, float Size, float Softness, float Taper, float Strength, Vector4 Colour, bool Raises);

    /// <summary>The scar brushes, the first one the default a new scar starts with.</summary>
    private static ScarBrush[] ScarBrushes =>
    [
        new(T("Fine scar", "Cicatriz fina"),
            T("Thin, pale lines that end in a point, like healed cuts or claw marks.", "Líneas finas y claras que acaban en punta, como cortes o arañazos curados."),
            1.5f, 0.4f, 0.45f, 1f, ScarColour with { W = 0.4f }, true),
        new(T("Wide scar", "Cicatriz ancha"),
            T("A wider, raised and pinker scar, like an old wound or a surgery scar.", "Una cicatriz más ancha, levantada y rosada, como una herida antigua o una operación."),
            4f, 0.55f, 0.3f, 1f, new Vector4(0.88f, 0.58f, 0.56f, 0.55f), true),
        new(T("Fresh cut", "Corte reciente"),
            T("A sunk, dark red line with pointed ends: a recent cut.", "Una línea hundida de rojo oscuro con las puntas finas: un corte reciente."),
            1.8f, 0.3f, 0.45f, 1f, new Vector4(0.55f, 0.12f, 0.11f, 0.75f), false),
    ];

    /// <summary>The scar brush the current settings and the scar's colour match, or -1.</summary>
    private int ScarBrushNow(Layer l)
    {
        var colour = ScarColourLayer(l)?.PaintValue;
        var all = ScarBrushes;
        for (var i = 0; i < all.Length; i++)
        {
            var b = all[i];
            if (Cfg.BrushTip == BrushTip.Round && MathF.Abs(Cfg.BrushSize - b.Size) < 0.01f && MathF.Abs(Cfg.BrushSoftness - b.Softness) < 0.01f &&
                MathF.Abs(Cfg.BrushTaper - b.Taper) < 0.005f && MathF.Abs(Cfg.BrushStrength - b.Strength) < 0.01f && Cfg.BrushRaises == b.Raises &&
                (colour is not { } c || Vector4.Distance(c, b.Colour) < 0.01f))
                return i;
        }
        return -1;
    }

    /// <summary>The colour layer of the scar <paramref name="l"/> belongs to (shown or hidden).</summary>
    private Layer? ScarColourLayer(Layer l) =>
        l.LinkId.Length == 0 ? null : Layers.FirstOrDefault(o => o.Painted && o.Kind == LayerKind.Color && o.LinkId == l.LinkId && o.GroupKey == l.GroupKey);

    /// <summary>Takes a scar brush: the brush's settings, and the colour the scar's colour layer paints from now on.</summary>
    private void ApplyScarBrush(ScarBrush b, Layer? colourLayer)
    {
        Cfg.BrushTip = BrushTip.Round;
        Cfg.BrushSize = b.Size;
        Cfg.BrushSoftness = b.Softness;
        Cfg.BrushTaper = b.Taper;
        Cfg.BrushStrength = b.Strength;
        Cfg.BrushRaises = b.Raises;
        if (colourLayer != null)
            colourLayer.PaintValue = b.Colour;
        plugin.SaveConfig();
    }

    private void DrawScarBrushes(Layer l)
    {
        ImGui.TextColored(Muted, T("Scar brush", "Pincel de cicatriz"));
        var all = ScarBrushes;
        var now = ScarBrushNow(l);
        if (Ui.Segmented("scarBrush", all.Select(b => ((FontAwesomeIcon?)null, b.Label, (string?)(b.Tip + "\n\n" +
                T("Sets the brush and the scar's colour; what is already painted stays. Change any setting below afterwards.",
                  "Ajusta el pincel y el color de la cicatriz; lo ya pintado se queda como está. Después puedes cambiar cualquier ajuste de abajo.")))).ToArray(),
                         ref now, true))
            ApplyScarBrush(all[now], ScarColourLayer(l));
    }

    /// <summary>
    /// The painted layers a stroke on <paramref name="l"/> paints: itself, and the visible painted layers of the same
    /// skin painted together with it (<see cref="Layer.LinkId"/>), so a scar's relief, colour and shine follow one line.
    /// </summary>
    private List<Layer> PaintedWith(Layer l)
    {
        var list = new List<Layer> { l };
        if (l.LinkId.Length > 0)
            list.AddRange(Layers.Where(o => o != l && o.Painted && o.Visible && o.Image != null && o.LinkId == l.LinkId && o.GroupKey == l.GroupKey));
        return list;
    }

    /// <summary>The colour a painted layer's brush lays down (its alpha scales the stroke).</summary>
    private Vector4 PaintColor(Layer l) => l.Kind switch
    {
        LayerKind.Color when l.PaintValue is { } own => own,
        LayerKind.Mask when l.PaintValue is { } own => own,
        LayerKind.Color => Cfg.BrushColor,
        LayerKind.Normal => Cfg.BrushRaises ? Vector4.One : new Vector4(0, 0, 0, 1),
        _ => new Vector4(Cfg.BrushShine, Cfg.BrushShine, Cfg.BrushShine, 1),
    };

    private void BeginStroke(Layer l, Projection projection)
    {
        Ed.Begin();
        strokeLayer = l;
        strokeProjection = projection;
        lastBrushMouse = new Vector2(float.NaN);
        lastStrokeSt = lastMirrorSt = null;
        lastStrokeDab = lastMirrorDab = null;
        lastSurfacePoint = null;
        if (l.Painted)
        {
            // A new copy for the stroke: the picture before it stays with the undo step. Layers painted together
            // (a scar: relief, colour, shine) all get the same stroke, each with its own paint.
            paintStrokes.Clear();
            var brush = BrushNow();
            foreach (var p in PaintedWith(l))
            {
                var canvas = PaintCanvas.Copy(p.Image!);
                p.Image = canvas;
                // A scar's relief is always rounded (a hard edge would raise a flat step that reads as an outline).
                var own = p.Kind == LayerKind.Normal && p.LinkId.Length > 0 ? brush with { Hardness = MathF.Min(brush.Hardness, ScarHardness) } : brush;
                paintStrokes.Add((p, new PaintStroke(canvas, own, PaintColor(p), tool == Tool.Erase, p.Kind == LayerKind.Normal)));
            }
            return;
        }
        // A new mask object for the stroke: the one before it stays with the undo step.
        // A layer repeated over the body is erased on its skin's texture, not on its (repeating) picture.
        var size = l.Tiled && Ws.Group(l.GroupKey)?.TextureFor(l.Kind)?.Image is { } tex ? (tex.Width, tex.Height) : (l.Image!.Width, l.Image.Height);
        var mask = l.Mask?.Clone() ?? LayerMask.For(size.Item1, size.Item2);
        l.Mask = mask;
        stroke = new MaskStroke(mask, tool == Tool.Erase, BrushNow());
    }

    private void StrokeTo(Vector2 st, Vector2 radius, int path = 0) =>
        StrokeWith(ps => ps.To(st, radius, path), ms => ms.To(st, radius, path));

    /// <summary>A dab of the stroke on the body: on the stroke layer's skin, through its texture → picture map.</summary>
    private void SurfaceStrokeTo(SurfaceDab dab, int path = 0)
    {
        if (strokeLayer == null || FootprintOf(strokeLayer.GroupKey) is not { } skin)
            return;
        var map = UvToPicture(strokeProjection);
        StrokeWith(ps => ps.OnSurface(skin, map, dab, path), ms => ms.OnSurface(skin, map, dab, path));
    }

    private void StrokeWith(Func<PaintStroke, bool> paint, Func<MaskStroke, bool> mask)
    {
        if (paintStrokes.Count > 0)
        {
            var any = false;
            foreach (var (l, ps) in paintStrokes)
            {
                if (!paint(ps))
                    continue;
                any = true;
                // A relief is worked out from the picture once per copy: a new copy (same pixels) for each change.
                if (l.Kind == LayerKind.Normal && l.Image is { } img)
                    l.Image = new RgbaImage { Width = img.Width, Height = img.Height, Pixels = img.Pixels };
            }
            if (any)
                Ws.Painter.MarkChanged();
            return;
        }
        if (stroke != null && mask(stroke))
            Ws.Painter.MarkChanged();
    }

    private void EndStroke()
    {
        if (stroke == null && paintStrokes.Count == 0)
            return;
        // Tapered ends: each painted layer of the stroke is painted again with its ends narrowed.
        var tapered = false;
        foreach (var (l, ps) in paintStrokes)
        {
            if (!ps.Finish())
                continue;
            tapered = true;
            if (l.Kind == LayerKind.Normal && l.Image is { } img)
                l.Image = new RgbaImage { Width = img.Width, Height = img.Height, Pixels = img.Pixels };
        }
        if (tapered)
            Ws.Painter.MarkChanged();
        stroke = null;
        paintStrokes.Clear();
        strokeLayer = null;
        Ed.End();
    }

    /// <summary>Alt+click with the brush on a painted colour layer: takes the colour under the brush.</summary>
    private bool PickColor(Layer l, Vector2 st)
    {
        if (!l.Painted || l.Kind != LayerKind.Color || l.Image is not { } img || !ImGui.GetIO().KeyAlt)
            return false;
        int x = Math.Clamp((int)(st.X * img.Width), 0, img.Width - 1), y = Math.Clamp((int)(st.Y * img.Height), 0, img.Height - 1);
        var o = (y * img.Width + x) * 4;
        if (img.Pixels[o + 3] > 0)
        {
            Cfg.BrushColor = new Vector4(img.Pixels[o] / 255f, img.Pixels[o + 1] / 255f, img.Pixels[o + 2] / 255f, Cfg.BrushColor.W);
            plugin.SaveConfig();
        }
        return true;
    }

    /// <summary>
    /// The brush under the mouse: its outline (a picture tip shows its picture), and around a brush too small to
    /// see, a crosshair whose gap is the brush, so the spot it paints is always clear.
    /// </summary>
    private void DrawBrushCursor(ImDrawListPtr dl, Vector2 mouse)
    {
        var col = tool == Tool.Erase ? 0xFF7F7FFFu : 0xFF7FFF9Fu;
        if (tool == Tool.Brush && Ed.Selected is { Painted: true, Kind: LayerKind.Color })
            col = ImGui.ColorConvertFloat4ToU32(Cfg.BrushColor with { W = 1 });
        var r = BrushPixels;
        if (CurrentStamp is { Loaded: true } stamp && Ws.Brushes.Thumb(stamp) is { } wrap && r >= S(6))
        {
            // The thumbnail fits the tip in a square whose side is the brush's diameter, turned by the tip's angle.
            var (sin, cos) = MathF.SinCos(stamp.Angle * MathF.PI / 180f);
            Vector2 Corner(float x, float y) => mouse + new Vector2(x * cos - y * sin, x * sin + y * cos) * r;
            dl.AddImageQuad(wrap.Handle, Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1),
                            new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), (col & 0x00FFFFFF) | 0x70000000);
        }
        dl.AddCircle(mouse, MathF.Max(r, S(1)), 0xA0000000, 48, S(3));
        dl.AddCircle(mouse, MathF.Max(r, S(1)), col, 48, S(1.5f));
        if (Cfg.BrushTip is BrushTip.Round or BrushTip.Chalk && Cfg.BrushSoftness > 0.05f)
            dl.AddCircle(mouse, r * (1f - Cfg.BrushSoftness), col & 0x80FFFFFF, 48, S(1));
        if (r < S(6))
        {
            var gap = r + S(3);
            var arm = S(9);
            foreach (var d in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
            {
                dl.AddLine(mouse + d * gap, mouse + d * (gap + arm), 0xC0000000, S(3));
                dl.AddLine(mouse + d * gap, mouse + d * (gap + arm), col, S(1.2f));
            }
            dl.AddCircleFilled(mouse, MathF.Max(r, S(0.8f)), col, 12);
        }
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
            projection.Map(ToUv(mouse), default, default, out var st0, out _);
            if (tool == Tool.Brush && PickColor(sel, st0))
                return true;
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
                var uv = ToUv(mouse);
                projection.Map(uv, default, default, out var st, out _);
                StrokeAt(new BrushHit(st, MirrorFromUv(sel, projection, uv, out _), radius));
                lastBrushMouse = mouse;
            }
        }
        if (hovered || drag == Drag.Paint)
        {
            DrawBrushCursor(dl, mouse);
            if (MirrorFromUv(sel, projection, ToUv(mouse), out var other) != null)
                DrawMirrorCursor(dl, ToScreen(other));
        }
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

    /// <summary>The limbs under wrapped layers, kept while the layer and the body stay the same.</summary>
    private readonly Dictionary<Guid, (Vector3 Origin, Vector3 Direction, BodyScan Scan, LimbFit? Limb)> limbs = new();

    /// <summary>How a layer lands on the body: a wrapped one round the limb under it, as it is painted.</summary>
    private Projection BodyProjection(Layer l)
    {
        if (l.Mode != PlacementMode.Projected || !l.Wrap || Ws.Scan is not { } scan)
            return new Projection(l);
        if (!limbs.TryGetValue(l.Id, out var known) || known.Origin != l.Origin || known.Direction != l.Direction || !ReferenceEquals(known.Scan, scan))
            limbs[l.Id] = known = (l.Origin, l.Direction, scan, LimbFit.Fit(l.Origin, l.Direction, scan.Groups.SelectMany(g => g.Surfaces)));
        return new Projection(l, known.Limb);
    }

    /// <summary>
    /// Where the brush is on the layer's picture (and its mirror image, see <see cref="MirrorFromBody"/>), and its
    /// radius there; nothing when neither is on the layer.
    /// </summary>
    private BrushHit BrushOnBody(Layer l, Projection projection, Vector2 mouse, Vector2 origin, Vector2 avail)
    {
        if (frame == null || !FramePixel(mouse, origin, avail, out var x, out var y))
            return default;
        var o = y * frame.Width + x;
        var framePixels = BrushPixels * frame.Height / MathF.Max(avail.Y, 1f);
        var p = frame.Position[o];
        var mirror = MirrorFromBody(l, projection, p, frame.Normal[o], out var mirrorWorld);
        if (l.Mode == PlacementMode.Projected)
        {
            Vector2? st = projection.Map(default, p, frame.Normal[o], out var s, out _) ? s : null;
            var depth = MathF.Max(0.01f, Vector3.Dot(p - frame.Camera.Position, frame.Camera.Forward));
            var world = framePixels * depth / frame.Camera.Focal(frame.Height);
            return new BrushHit(st, mirror, new Vector2(world / MathF.Max(l.WorldSize.X, 1e-6f), world / MathF.Max(l.WorldSize.Y, 1e-6f)), mirrorWorld);
        }
        if (Ws.Scan is { } paintScan && Ws.Group(l.GroupKey) is { Diffuse.Overlay: true })
            return FacePaintOnBody(l, projection, paintScan, x, y, framePixels, mirror, mirrorWorld);
        // On the body: the dab is as wide on the skin as the brush on the screen, turned like the screen.
        var depthOn = MathF.Max(0.01f, Vector3.Dot(p - frame.Camera.Position, frame.Camera.Forward));
        var worldRadius = framePixels * depthOn / frame.Camera.Focal(frame.Height);
        var dab = SurfacePaints(l) ? SurfaceDab.At(p, frame.Normal[o], frame.Camera.Right, -frame.Camera.Up, worldRadius) : null;
        var mirrorDab = dab is { } onSkin && mirrorWorld is { } mw ? onSkin.Reflected(mw) : (SurfaceDab?)null;
        // A flat layer: only on its own skin, through the texture position under the mouse. With the mouse on the skin
        // beside it (the neck, from the face), the part of the brush that is over its skin still paints.
        if (Ws.Scan is not { } scan)
            return default;
        if (scan.Groups.FindIndex(g => g.Key == l.GroupKey) != frame.Skin[o])
            return dab is { } beside && FootprintOf(l.GroupKey)!.Touches(beside)
                ? new BrushHit(null, mirror, Vector2.Zero, mirrorWorld, dab, mirrorDab) : default;
        var uv = frame.Uv[o];
        projection.Map(uv, default, default, out var stFlat, out _);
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
        var radius = new Vector2(r / MathF.Max(l.Size.X, 1e-6f), r / MathF.Max(l.Size.Y, 1e-6f));
        return new BrushHit(stFlat, mirror, radius, mirrorWorld, dab, mirrorDab);
    }

    // ------------------------------------------------------------------ painting on the body over the seams

    /// <summary>The triangles of each skin of the body read last, by where they are (built the first time a stroke needs them).</summary>
    private readonly Dictionary<string, SurfaceFootprint?> footprints = new();
    private BodyScan? footprintScan;

    private SurfaceFootprint? FootprintOf(string groupKey)
    {
        if (!ReferenceEquals(footprintScan, Ws.Scan))
        {
            footprints.Clear();
            footprintScan = Ws.Scan;
        }
        if (footprints.TryGetValue(groupKey, out var skin))
            return skin;
        skin = Ws.Group(groupKey) is { } g ? SurfaceFootprint.Build(g.Surfaces) : null;
        if (skin is { Triangles: 0 })
            skin = null;
        footprints[groupKey] = skin;
        return skin;
    }

    /// <summary>
    /// The brush and the eraser on a flat layer in the 3D view paint on the body: each dab reaches every piece of the
    /// texture it covers there, so a stroke over a seam of the texture (the middle of the chest, torso to waist) is
    /// not cut. Not for a bent layer, a layer repeated over the body, the face paint, or a face whose two sides share the texture.
    /// </summary>
    private bool SurfacePaints(Layer l) =>
        l.Mode == PlacementMode.Uv && !l.Tiled && !l.Bender.Active && l.PatternId.Length == 0 && !SidesShared(l) &&
        Ws.Group(l.GroupKey) is { } g && g.Diffuse is not { Overlay: true } && FootprintOf(l.GroupKey) != null;

    /// <summary>A flat layer's texture → picture map (an affine map: three points give it).</summary>
    private static Matrix3x2 UvToPicture(Projection projection)
    {
        projection.Map(Vector2.Zero, default, default, out var o, out _);
        projection.Map(Vector2.UnitX, default, default, out var u, out _);
        projection.Map(Vector2.UnitY, default, default, out var v, out _);
        return new Matrix3x2(u.X - o.X, u.Y - o.Y, v.X - o.X, v.Y - o.Y, o.X, o.Y);
    }

    /// <summary>The last body point of a stroke in 3D: a jump from it (to another part in front) starts the line afresh.</summary>
    private Vector3? lastSurfacePoint;

    /// <summary>
    /// The stroke in the 3D view from <paramref name="from"/> to <paramref name="to"/> (screen), on the body under
    /// each step: so a fast stroke follows the skin instead of a straight line through the body, and is lifted where
    /// it leaves the skin or jumps to another part.
    /// </summary>
    private void SurfaceStrokeAlong(Layer l, Vector2 from, Vector2 to, Vector2 origin, Vector2 avail)
    {
        var stepPixels = MathF.Max(1f, BrushPixels * 0.35f);
        var n = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(from, to) / stepPixels), 1, 200);
        for (var i = 1; i <= n; i++)
        {
            var hit = BrushOnBody(l, strokeProjection, Vector2.Lerp(from, to, i / (float)n), origin, avail);
            if (hit.Dab is not { } dab)
            {
                LiftStroke(0);
                LiftStroke(1);
                lastSurfacePoint = null;
                lastMirrorDab = null;
                continue;
            }
            // A step much longer than the brush is wide (in body units) went over an edge to something else.
            var perPixel = dab.Radius / MathF.Max(BrushPixels, 1e-3f);
            if (lastSurfacePoint is { } lp && Vector3.Distance(lp, dab.Point) > MathF.Max(dab.Radius * 3f, perPixel * stepPixels * 4f))
            {
                LiftStroke(0);
                LiftStroke(1);
                lastMirrorDab = null;
            }
            StrokeAt(hit);
            lastSurfacePoint = dab.Point;
        }
    }

    /// <summary>
    /// The brush on the face paint (<see cref="FacePaintSkin"/>) from the 3D view: the face under the mouse, found on the
    /// face paint's own coordinates by its body point (the face's texture position is the same on both sides).
    /// </summary>
    private BrushHit FacePaintOnBody(Layer l, Projection projection, SkinStudio.Body.BodyScan scan, int x, int y, float framePixels, Vector2? mirror, Vector3? mirrorWorld)
    {
        var o = y * frame!.Width + x;
        if (scan.Groups.FindIndex(g => g.Key == scan.MainFaceKey) != frame.Skin[o] || MirrorOf(l.GroupKey) is not { } map ||
            !map.Nearest(frame.Position[o], 0.01f, out _, out _, out var uv))
            return default;
        projection.Map(uv, default, default, out var st, out _);
        var perPixel = 0f;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            int nx = x + dx, ny = y + dy;
            if (nx < 0 || ny < 0 || nx >= frame.Width || ny >= frame.Height)
                continue;
            var n = ny * frame.Width + nx;
            if (!frame.Hit[n] || frame.Skin[n] != frame.Skin[o] || !map.Nearest(frame.Position[n], 0.01f, out _, out _, out var nuv))
                continue;
            var d = Vector2.Distance(nuv, uv);
            if (d < 0.02f)
                perPixel = MathF.Max(perPixel, d);
        }
        if (perPixel <= 0)
            perPixel = 1f / 1024;
        var r = framePixels * perPixel;
        return new BrushHit(st, mirror, new Vector2(r / MathF.Max(l.Size.X, 1e-6f), r / MathF.Max(l.Size.Y, 1e-6f)), mirrorWorld);
    }
}
