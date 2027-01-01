using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private enum Tool { Move, Erase, Brush, Smudge, Blur }
    private Tool tool = Tool.Move;

    private readonly List<MaskStroke> maskStrokes = new();
    private readonly List<(Layer Layer, ICanvasStroke Stroke)> paintStrokes = new();
    private Layer? strokeLayer;
    private Projection strokeProjection;
    private Vector2 lastBrushMouse = new(float.NaN);

    private BrushSettings strokeBrush;
    private DateTime strokeMovedAt, strokeHeldAt;

    private const float MinBrushSize = 0.1f;

    private const float ScarHardness = 0.3f;

    /// <summary>What painting needs of the body, worked out in the background as soon as it is read.</summary>
    private sealed record SkinMaps(BodyScan? Scan, IReadOnlyList<BakeSurface> Surfaces, Dictionary<string, Lazy<MirrorMap?>> Mirrors,
                                   Dictionary<string, Lazy<SurfaceFootprint?>> Footprints);

    private SkinMaps? skinMaps;

    private Vector3? lastSurfacePoint;

    private bool Painting => tool != Tool.Move && Ed.Selected is { Image: not null };

    /// <summary>The tools that work with the paint that is already on the layer.</summary>
    private bool Blending => tool is Tool.Smudge or Tool.Blur;

    private static string OnlyOnPaint =>
        T("Smudge and Blur work with paint: a layer painted by hand or the make-up taken from a mod. This layer is a picture, so there is nothing to mix.",
          "Difuminar y Desenfocar trabajan con pintura: una capa pintada a mano o el maquillaje sacado de un mod. Esta capa es una imagen, así que no hay nada que mezclar.");

    private float BrushPixels => S(Cfg.BrushSize);

    private float StrengthNow => tool switch { Tool.Smudge => Cfg.SmudgeStrength, Tool.Blur => Cfg.BlurStrength, _ => Cfg.BrushStrength };

    private BrushSettings BrushNow() =>
        new(Cfg.BrushTip, 1f - Cfg.BrushSoftness, StrengthNow, Math.Clamp(Cfg.BrushFlow, 0.02f, 1f), Environment.TickCount, CurrentStamp,
            Blending ? 0f : Math.Clamp(Cfg.BrushTaper, 0f, 0.5f));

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

    private void DrawBrush(Layer l)
    {
        var start = ImGui.GetCursorScreenPos();
        DrawBrushContents(l);
        Spot("inspector.brush", start);
    }

    private void DrawBrushContents(Layer l)
    {
        var hidden = !l.Painted && !l.Restores && l.Mask is { IsFull: false };
        if (tool == Tool.Move)
        {
            Ui.Hint(T("Pick the brush or the eraser over the view to paint on this layer.", "Coge el pincel o el borrador, encima de la vista, para pintar en esta capa."));
            if (Ui.Button(FontAwesomeIcon.PaintBrush, T("Pick the brush", "Coger el pincel"), l.Painted || l.Restores))
                SetTool(Tool.Brush);
            Ui.Flow(Ui.ButtonWidth(FontAwesomeIcon.Eraser, T("Pick the eraser", "Coger el borrador")));
            if (Ui.Button(FontAwesomeIcon.Eraser, T("Pick the eraser", "Coger el borrador"), !l.Painted && !l.Restores))
                SetTool(Tool.Erase);
            DrawShowAllAgain(l, hidden);
            return;
        }

        var targets = l.Restores ? RestoredTogether(l) : PaintedWith(l);
        if (targets.All(x => !x.Visible))
            Ui.Callout(FontAwesomeIcon.EyeSlash, Ui.Warning, null, () =>
            {
                ImGui.TextWrapped(T("This layer is hidden: what you paint on it doesn't show.", "Esta capa está oculta: lo que pintes en ella no se ve."));
                if (ImGui.SmallButton(T("Show", "Mostrar")))
                    Edit(() => targets.ForEach(x => x.Visible = true));
            });
        if (Blending && !l.Painted)
        {
            Ui.Hint(OnlyOnPaint);
            return;
        }
        if (Blending)
            Ui.Hint(tool == Tool.Smudge
                ? T("Drags and mixes the colours already on this layer, like a finger on wet paint.", "Arrastra y mezcla los colores que ya hay en esta capa, como un dedo sobre pintura fresca.")
                : T("Softens the edges and colours under the brush without moving them.", "Suaviza los bordes y colores que hay bajo el pincel sin moverlos."));
        if (l.Restores)
            DrawCleanSkinBrush(l);
        else if (tool == Tool.Brush && !l.Painted && !hidden)
            Ui.Hint(T("Nothing is hidden on this picture, so the brush has nothing to bring back. To paint, add a layer to paint by hand with “Add”.",
                      "No hay nada oculto en esta imagen, así que el pincel no tiene nada que recuperar. Para pintar, añade una capa para pintar a mano con “Añadir”."));
        else if (!l.Painted)
            Ui.Hint(tool == Tool.Erase
                ? T("The eraser hides parts of the picture; the brush brings them back.", "El borrador oculta partes de la imagen; el pincel las recupera.")
                : T("The brush brings back what the eraser hid.", "El pincel recupera lo que ocultó el borrador."));
        DrawShowAllAgain(l, hidden);

        if (l.Painted && l.LinkId.Length > 0 && (PaintedTogether(l).Count > 1 || l.Kind == LayerKind.Color && Ws.Group(l.GroupKey) is { Diffuse.Overlay: true }))
            DrawScarBrushes(l);
        if (tool == Tool.Brush && l.Painted)
            DrawPaintValue(l);

        Ui.Section(T("Tip", "Punta"), FontAwesomeIcon.PaintBrush);
        var tip = (int)Cfg.BrushTip;
        var tips = Enum.GetValues<BrushTip>();
        if (Ui.Segmented("tip", tips.Select(t => ((FontAwesomeIcon?)null, TipName(t), (string?)TipHelp(t))).ToArray(), ref tip, true, fill: true))
        {
            Cfg.BrushTip = (BrushTip)tip;
            plugin.SaveConfig();
        }
        if (Cfg.BrushTip == BrushTip.Image)
            DrawStampPicker();
        DrawStrokePreview(ImGui.GetContentRegionAvail().X);

        Ui.Section(T("Stroke", "Trazo"), FontAwesomeIcon.SlidersH);
        ImGui.BeginGroup();
        Field(T("Brush size", "Tamaño del pincel"));
        BrushSizeSlider(-1);
        ImGui.EndGroup();
        Tooltip(T("+ and − also change it.", "+ y − también lo cambian."));
        if (tool == Tool.Smudge)
            BrushSlider(T("Strength", "Fuerza"), T("How far the colours are dragged. Low: a gentle, controlled blend. High: long smears.",
                                                   "Hasta dónde se arrastran los colores. Baja: una mezcla suave y controlada. Alta: arrastres largos."),
                        Cfg.SmudgeStrength, 0.05f, 1f, "%.2f", v => Cfg.SmudgeStrength = v);
        else if (tool == Tool.Blur)
            BrushSlider(T("Strength", "Fuerza"), T("How much one stroke softens; a larger brush also softens more. Going over the same spot in one stroke doesn't add up; a new stroke does.",
                                                   "Cuánto suaviza cada trazo; un pincel más grande también suaviza más. Pasar por el mismo sitio en un trazo no suma; un trazo nuevo sí."),
                        Cfg.BlurStrength, 0.05f, 1f, "%.2f", v => Cfg.BlurStrength = v);
        else
            BrushSlider(T("Strength", "Fuerza"), l.Painted
                ? T("How much one stroke paints or erases (its opacity). Going over the same spot in one stroke doesn't add up; a new stroke does.",
                    "Cuánto pinta o borra cada trazo (su opacidad). Pasar por el mismo sitio en un trazo no suma; un trazo nuevo sí.")
                : T("How much one stroke erases or brings back. Lower it to fade parts of the tattoo little by little.",
                    "Cuánto borra o recupera cada trazo. Bájala para ir desvaneciendo partes del tatuaje poco a poco."),
                Cfg.BrushStrength, 0.05f, 1f, "%.2f", v => Cfg.BrushStrength = v);
        if (Cfg.BrushTip is BrushTip.Round or BrushTip.Chalk)
            BrushSlider(T("Softness", "Suavidad"), T("0: a hard edge. 1: fades from the centre out.", "0: borde duro. 1: se difumina desde el centro."),
                        Cfg.BrushSoftness, 0f, 1f, "%.2f", v => Cfg.BrushSoftness = v);
        if (Cfg.BrushTip == BrushTip.Airbrush)
            BrushSlider(T("Flow", "Flujo"), T("How much each pass adds: low builds up slowly as you go over the same spot.",
                                              "Cuánto añade cada pasada: bajo se acumula poco a poco al pasar por el mismo sitio."),
                        Cfg.BrushFlow, 0.02f, 1f, "%.2f", v => Cfg.BrushFlow = v, ImGuiSliderFlags.Logarithmic);
        if (l.Painted && !Blending && !(Cfg.BrushTip == BrushTip.Image && CurrentStamp is { Loaded: true }))
            BrushSlider(T("Taper", "Afinar puntas"), T("How much of each stroke narrows to a point at both ends, like a cut or a scar. It is applied when you lift the brush. 0: the same width all along.",
                                                       "Cuánto de cada trazo se estrecha hasta acabar en punta por los dos extremos, como un corte o una cicatriz. Se aplica al levantar el pincel. 0: el mismo ancho en todo el trazo."),
                        Cfg.BrushTaper * 100f, 0f, 50f, "%.0f %%", v => Cfg.BrushTaper = v / 100f);
        if (tool != Tool.Smudge)
            DrawHoldOption();
        if (CurrentStamp is { } stampNow)
            DrawStampSettings(stampNow);
        DrawSharedSides(l);
    }

    private void DrawHoldOption()
    {
        var hold = Cfg.BrushHold;
        if (ImGui.Checkbox(T("Keep painting while held", "Seguir pintando al mantener pulsado"), ref hold))
        {
            Cfg.BrushHold = hold;
            plugin.SaveConfig();
        }
        Tooltip(T("With the button down and the mouse still, the brush keeps adding paint there, up to its strength: soft edges fill in, the airbrush builds up and the spray keeps spraying.",
                  "Con el botón pulsado y el ratón quieto, el pincel sigue echando pintura ahí, hasta su fuerza: los bordes suaves se rellenan, el aerógrafo se acumula y el spray sigue echando motas."));
    }

    private void DrawShowAllAgain(Layer l, bool hidden)
    {
        if (!hidden)
            return;
        if (Ui.Button(FontAwesomeIcon.Undo, T("Show all again", "Mostrar todo")))
            Edit(() => l.Mask = null);
        Tooltip(T("Brings back everything the eraser hid on this layer.", "Recupera todo lo que el borrador ocultó en esta capa."));
    }

    private void DrawSharedSides(Layer l)
    {
        if (SidesShared(l))
        {
            Ui.Callout(FontAwesomeIcon.InfoCircle, Ui.Accent, T("Both sides share this texture", "Los dos lados comparten esta textura"),
                       T("The game draws this skin's texture on both halves (its texture holds only one half), so whatever you paint shows on both sides, with or without mirror strokes.",
                         "El juego dibuja la textura de esta piel en las dos mitades (su textura solo tiene una mitad), así que lo que pintes se ve en los dos lados, con o sin trazos en espejo."));
            if (!Cfg.SplitFaceSides && l.GroupKey == Ws.Scan?.MainFaceKey && !Ws.Scanning &&
                Ui.Button(FontAwesomeIcon.Columns, T("Paint each side on its own", "Pintar cada lado por separado"), true))
                SetFaceSides(true);
        }
        if (SidesShared(l) && Ws.Scan?.FacePaintSkin != null && l.Kind == LayerKind.Color)
            Ui.Hint(T("For colour on one side only, choose the skin “Face paint · one side” and paint there.",
                      "Para color en un solo lado, elige la piel “Pintura facial · un lado” y pinta ahí."));
        else if (Cfg.BrushMirror && l.Mode == PlacementMode.Uv && !l.Fixed)
            Ui.Hint(T("Mirror strokes: the faint circle shows where the other side is painted. It only paints this layer, so the other side has to be on it too.",
                    "Trazos en espejo: el círculo tenue muestra dónde se pinta el otro lado. Solo pinta esta capa, así que el otro lado también tiene que estar en ella."));
    }

    private void DrawPaintValue(Layer l)
    {
        switch (l.Kind)
        {
            case LayerKind.Color:
            {
                var c = l.PaintValue ?? Cfg.BrushColor;
                if (l.PaintValue != null)
                    LayerColour(T("Colour", "Color"), c, true, v => SetPaintValue(l, v));
                else
                    SettingColour(T("Colour", "Color"), c, true, v => SetPaintValue(l, v));
                Tooltip(T("The colour the brush paints. Alt+click on the layer picks a colour from it.",
                          "El color que pinta el pincel. Alt+clic sobre la capa toma un color de ella."));
                break;
            }
            case LayerKind.Normal:
            {
                var raise = Cfg.BrushRaises ? 0 : 1;
                if (Choice(T("Relief", "Relieve"), "raise", new (FontAwesomeIcon?, string, string?)[]
                    {
                        (FontAwesomeIcon.ArrowUp, T("Raise", "Levantar"), T("Paints bumps: scars, veins, muscles, welts.", "Pinta bultos: cicatrices, venas, músculos, ronchas.")),
                        (FontAwesomeIcon.ArrowDown, T("Sink", "Hundir"), T("Paints dents: cuts, wrinkles, engraved lines.", "Pinta hendiduras: cortes, arrugas, líneas grabadas.")),
                    }, ref raise))
                {
                    Cfg.BrushRaises = raise == 0;
                    plugin.SaveConfig();
                }
                break;
            }
            default:
            {
                var v = l.PaintValue?.X ?? Cfg.BrushShine;
                if (Ui.Slider(Field(T("Value", "Valor")), ref v, 0f, 1f, "%.2f"))
                    SetPaintValue(l, new Vector4(v, v, v, 1));
                TrackPaintValue(l);
                Tooltip(T("What the brush paints on the channel: 1 high (usually shinier), 0 low (usually matte).",
                          "Lo que pinta el pincel en el canal: 1 alto (normalmente más brillo), 0 bajo (normalmente mate)."));
                break;
            }
        }
    }

    private void SetPaintValue(Layer l, Vector4 value)
    {
        if (l.PaintValue != null)
            l.PaintValue = value;
        else if (l.Kind == LayerKind.Color)
            Cfg.BrushColor = value;
        else
            Cfg.BrushShine = value.X;
    }

    private void TrackPaintValue(Layer l)
    {
        if (l.PaintValue != null)
            TrackEdit();
        else if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
    }

    private void BrushShortcuts()
    {
        if (ImGui.IsKeyPressed(ImGuiKey.V))
            SetTool(Tool.Move);
        else if (ImGui.IsKeyPressed(ImGuiKey.E) && Ed.Selected is { NeedsPicture: true })
            SetTool(Tool.Erase);
        else if (ImGui.IsKeyPressed(ImGuiKey.B) && Ed.Selected is { NeedsPicture: true })
            SetTool(Tool.Brush);
        else if (ImGui.IsKeyPressed(ImGuiKey.S) && Ed.Selected is { NeedsPicture: true })
            SetTool(Tool.Smudge);
        else if (ImGui.IsKeyPressed(ImGuiKey.R) && Ed.Selected is { NeedsPicture: true })
            SetTool(Tool.Blur);
        else if (ImGui.IsKeyPressed(ImGuiKey.I, false))
            PickForSelected();
        else if (ImGui.IsKeyPressed(ImGuiKey.T, false))
            WriteText();
        else if (ImGui.IsKeyPressed(ImGuiKey.M, false))
            SwitchMirrorStrokes(Ed.Selected);
        else if (Painting && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            SetTool(Tool.Move);
    }

    /// <summary>By the character typed and not by the key: the brackets are on other keys, or behind AltGr, on many keyboards.</summary>
    private bool BrushSizeShortcuts()
    {
        var typed = ImGui.GetIO().InputQueueCharacters;
        var steps = 0;
        for (var i = 0; i < typed.Size; i++)
            steps += (char)typed[i] switch { ']' or '+' => 1, '[' or '-' => -1, _ => 0 };
        if (steps == 0)
            return false;
        Cfg.BrushSize = Math.Clamp(Cfg.BrushSize * MathF.Pow(1.2f, steps), MinBrushSize, 300f);
        plugin.SaveConfig();
        return true;
    }

    private sealed record ScarBrush(string Label, string Tip, float Size, float Softness, float Taper, float Strength, Vector4 Colour, bool Raises);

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

    private Layer? ScarColourLayer(Layer l) =>
        l.LinkId.Length == 0 ? null : Layers.FirstOrDefault(o => o.Painted && o.Kind == LayerKind.Color && o.LinkId == l.LinkId && o.GroupKey == l.GroupKey);

    private void ApplyScarBrush(ScarBrush b, Layer? colourLayer)
    {
        Cfg.BrushTip = BrushTip.Round;
        Cfg.BrushSize = b.Size;
        Cfg.BrushSoftness = b.Softness;
        Cfg.BrushTaper = b.Taper;
        Cfg.BrushStrength = b.Strength;
        Cfg.BrushRaises = b.Raises;
        if (colourLayer != null && colourLayer.PaintValue != b.Colour)
            Edit(() => colourLayer.PaintValue = b.Colour);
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
                         ref now, true, fill: true))
            ApplyScarBrush(all[now], ScarColourLayer(l));
        if (Ws.Group(l.GroupKey) is { } group && group.TextureFor(LayerKind.Color) != null &&
            Ui.Button(FontAwesomeIcon.Font, T("Write it as text", "Escribirla como texto"),
                      tooltip: T("Adds a text with this scar's colour and relief (raised or sunk, as the brush is set): letters, a name or a date as a scar.",
                                 "Añade un texto con el color y el relieve de esta cicatriz (levantado o hundido, según el pincel): letras, un nombre o una fecha como cicatriz.")))
            AddScarText(group, ScarColourLayer(l)?.PaintValue ?? (now >= 0 ? all[now].Colour : all[0].Colour), Cfg.BrushRaises);
    }

    private List<Layer> PaintedWith(Layer l)
    {
        var visible = PaintedTogether(l).Where(o => o.Visible).ToList();
        return visible.Count > 0 ? visible : new List<Layer> { l };
    }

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
        EndStroke();
        if (Blending && !l.Painted)
            return;
        Ed.Begin();
        strokeLayer = l;
        strokeProjection = projection;
        lastBrushMouse = new Vector2(float.NaN);
        lastStrokeSt = lastMirrorSt = null;
        lastStrokeDab = lastMirrorDab = null;
        lastSurfacePoint = null;
        var brush = strokeBrush = BrushNow();
        strokeMovedAt = DateTime.UtcNow;
        if (l.Painted)
        {
            foreach (var p in PaintedWith(l))
            {
                var before = p.Image!;
                var canvas = Ws.Strokes.Take(before);
                p.Image = canvas;
                var own = p.Kind == LayerKind.Normal && p.LinkId.Length > 0 ? brush with { Hardness = MathF.Min(brush.Hardness, ScarHardness) } : brush;
                paintStrokes.Add((p, Blending
                    ? new BlendStroke(canvas, brush, tool == Tool.Blur ? BlendTool.Blur : BlendTool.Smudge, before.Pixels)
                    : new PaintStroke(canvas, own, PaintColor(p), tool == Tool.Erase, p.Kind == LayerKind.Normal, before.Pixels)));
            }
            return;
        }
        if (l.Restores)
        {
            foreach (var r in RestoredTogether(l))
                MaskFor(r, r.Image!.Width, r.Image.Height, brush);
            return;
        }
        var size = l.Tiled && Ws.Group(l.GroupKey)?.TextureFor(l.Kind)?.Image is { } tex ? (tex.Width, tex.Height) : (l.Image!.Width, l.Image.Height);
        MaskFor(l, size.Item1, size.Item2, brush);
    }

    private void MaskFor(Layer l, int width, int height, BrushSettings brush)
    {
        var mask = l.Mask?.Clone() ?? LayerMask.For(width, height);
        maskStrokes.Add(new MaskStroke(mask, tool == Tool.Erase, brush, l.Mask?.Alpha));
        l.Mask = mask;
    }

    private void StrokeTo(Vector2 st, Vector2 radius, int path = 0) =>
        StrokeWith(ps => ps.To(st, radius, path), ms => ms.To(st, radius, path));

    private void SurfaceStrokeTo(SurfaceDab dab, int path = 0)
    {
        if (strokeLayer == null || FootprintOf(strokeLayer.GroupKey) is not { } skin)
            return;
        var map = UvToPicture(strokeProjection);
        StrokeWith(ps => ps.OnSurface(skin, map, dab, path), ms => ms.OnSurface(skin, map, dab, path));
    }

    private void StrokeWith(Func<ICanvasStroke, bool> paint, Func<MaskStroke, bool> mask)
    {
        var painted = paintStrokes.Select(p => p.Stroke).ToArray();
        var masked = maskStrokes.ToArray();
        Ws.Strokes.Run(() =>
        {
            var any = false;
            foreach (var ms in masked)
                any |= mask(ms);
            foreach (var ps in painted)
                any |= paint(ps);
            if (any)
                Ws.Painter.MarkDirty();
        });
    }

    /// <summary>With the button down and the mouse still, the brush keeps painting where it is.</summary>
    private void HoldStroke(bool here = true, bool mirrored = true)
    {
        var now = DateTime.UtcNow;
        if (!Cfg.BrushHold || now - strokeMovedAt < strokeBrush.HeldAfter || now - strokeHeldAt < strokeBrush.HeldEvery || !Ws.Strokes.Done.IsCompleted)
            return;
        strokeHeldAt = now;
        StrokeWith(ps => ps.Hold(here, mirrored), ms => ms.Hold(here, mirrored));
    }

    private void PrepareStroke()
    {
        if (paintStrokes.Count > 0)
            return;
        Ws.Strokes.Prepare(Painting && Ed.Selected is { Painted: true } l
                               ? PaintedWith(l).Select(p => p.Image!).ToList()
                               : Array.Empty<RgbaImage>());
    }

    private void EndStroke()
    {
        if (maskStrokes.Count == 0 && paintStrokes.Count == 0)
            return;
        var done = paintStrokes.Select(p => p.Stroke).ToArray();
        if (done.Length > 0)
            Ws.Strokes.Run(() =>
            {
                var tapered = false;
                foreach (var ps in done)
                    tapered |= ps.Finish();
                if (tapered)
                    Ws.Painter.MarkDirty();
            });
        maskStrokes.Clear();
        paintStrokes.Clear();
        strokeLayer = null;
        Ed.End();
    }

    private bool PickColor(Layer l, Vector2 st)
    {
        if (!l.Painted || l.Kind != LayerKind.Color || l.Image is not { } img || !ImGui.GetIO().KeyAlt)
            return false;
        int x = Math.Clamp((int)(st.X * img.Width), 0, img.Width - 1), y = Math.Clamp((int)(st.Y * img.Height), 0, img.Height - 1);
        var o = (y * img.Width + x) * 4;
        if (img.Pixels[o + 3] > 0)
        {
            var picked = new Vector4(img.Pixels[o] / 255f, img.Pixels[o + 1] / 255f, img.Pixels[o + 2] / 255f, PaintColor(l).W);
            if (l.PaintValue != null)
                Edit(() => l.PaintValue = picked);
            else
            {
                Cfg.BrushColor = picked;
                plugin.SaveConfig();
            }
        }
        return true;
    }

    private uint CursorColor(float alpha = 1f) => ImGui.ColorConvertFloat4ToU32(new Vector4(Cfg.BrushCursorColor, alpha));

    /// <summary>The ring and the cross have the colour of the settings, to be seen on any skin; the tip and the dot, the colour that is painted.</summary>
    private void DrawBrushCursor(ImDrawListPtr dl, Vector2 mouse)
    {
        var col = tool == Tool.Erase ? 0xFF7F7FFFu : 0xFF7FFF9Fu;
        if (tool == Tool.Brush && Ed.Selected is { Painted: true, Kind: LayerKind.Color } painted)
            col = ImGui.ColorConvertFloat4ToU32(PaintColor(painted) with { W = 1 });
        var cross = CursorColor();
        var ring = tool == Tool.Erase ? col : cross;
        if (Blending)
            col = cross;
        var r = BrushPixels;
        if (CurrentStamp is { Loaded: true } stamp && Ws.Brushes.Thumb(stamp) is { } wrap && r >= S(6))
        {
            var (sin, cos) = MathF.SinCos(stamp.Angle * MathF.PI / 180f);
            Vector2 Corner(float x, float y) => mouse + new Vector2(x * cos - y * sin, x * sin + y * cos) * r;
            dl.AddImageQuad(wrap.Handle, Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1),
                            new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), (col & 0x00FFFFFF) | 0x70000000);
        }
        dl.AddCircle(mouse, MathF.Max(r, S(1)), 0xA0000000, 48, S(3));
        dl.AddCircle(mouse, MathF.Max(r, S(1)), ring, 48, S(1.5f));
        if (Cfg.BrushTip is BrushTip.Round or BrushTip.Chalk && Cfg.BrushSoftness > 0.05f)
            dl.AddCircle(mouse, r * (1f - Cfg.BrushSoftness), ring & 0x80FFFFFF, 48, S(1));
        if (r < S(6))
        {
            var gap = r + S(3);
            var arm = S(9);
            foreach (var d in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
            {
                dl.AddLine(mouse + d * gap, mouse + d * (gap + arm), 0xC0000000, S(3));
                dl.AddLine(mouse + d * gap, mouse + d * (gap + arm), cross, S(1.5f));
            }
            dl.AddCircleFilled(mouse, MathF.Max(r, S(0.8f)), col, 12);
        }
        ImGui.SetMouseCursor(ImGuiMouseCursor.None);
    }

    private void PaintOnCanvas(Layer sel, bool hovered, Vector2 mouse, ImDrawListPtr dl)
    {
        var projection = new Projection(sel);
        var r = BrushPixels / MathF.Max(texScreenSize.X, 1f);
        var radius = new Vector2(r / MathF.Max(sel.Size.X, 1e-6f), r / MathF.Max(sel.Size.Y, 1e-6f));
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            projection.Map(ToUv(mouse), default, default, out var st0, out _);
            if (tool == Tool.Brush && PickColor(sel, st0))
                return;
            var kinds = PaintedWith(sel).Select(l => l.Kind).ToList();
            if (!kinds.Contains(viewKind))
                viewKind = kinds[0];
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
                strokeMovedAt = DateTime.UtcNow;
            }
            else
                HoldStroke();
        }
        if (hovered || drag == Drag.Paint)
        {
            DrawBrushCursor(dl, mouse);
            if (MirrorFromUv(sel, projection, ToUv(mouse), out var other) != null)
                DrawMirrorCursor(dl, ToScreen(other));
        }
    }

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

    private Projection BodyProjection(Layer l)
    {
        if (l.Mode != PlacementMode.Projected || !l.Wrap || Ws.Scan == null)
            return new Projection(l);
        return new Projection(l, LimbFit.Known(l.Origin, l.Direction, PrepareSkins().Surfaces));
    }

    private BrushHit BrushOnBody(Layer l, Projection projection, Vector2 mouse, Vector2 origin, Vector2 avail)
    {
        if (frame == null || !FramePixel(mouse, origin, avail, out var x, out var y))
            return default;
        var o = y * frame.Width + x;
        var framePixels = BrushPixels * frame.Height / MathF.Max(avail.Y, 1f);
        var p = frame.PositionAt(o);
        var normal = frame.NormalAt(o);
        var mirror = MirrorFromBody(l, projection, p, normal, out var mirrorWorld);
        if (l.Mode == PlacementMode.Projected)
        {
            Vector2? st = projection.Map(default, p, normal, out var s, out _) ? s : null;
            var depth = MathF.Max(0.01f, Vector3.Dot(p - frame.Camera.Position, frame.Camera.Forward));
            var world = framePixels * depth / frame.Camera.Focal(frame.Height);
            return new BrushHit(st, mirror, new Vector2(world / MathF.Max(l.WorldSize.X, 1e-6f), world / MathF.Max(l.WorldSize.Y, 1e-6f)), mirrorWorld);
        }
        if (Ws.Scan is { } paintScan && Ws.Group(l.GroupKey) is { Diffuse.Overlay: true })
            return FacePaintOnBody(l, projection, paintScan, x, y, framePixels, mirror, mirrorWorld);
        var depthOn = MathF.Max(0.01f, Vector3.Dot(p - frame.Camera.Position, frame.Camera.Forward));
        var worldRadius = framePixels * depthOn / frame.Camera.Focal(frame.Height);
        var dab = SurfacePaints(l) ? SurfaceDab.At(p, normal, frame.Camera.Right, -frame.Camera.Up, worldRadius) : null;
        var mirrorDab = dab is { } onSkin && mirrorWorld is { } mw ? onSkin.Reflected(mw) : (SurfaceDab?)null;
        if (Ws.Scan is not { } scan)
            return default;
        if (scan.Groups.FindIndex(g => g.Key == l.GroupKey) != frame.SkinAt(o))
            return dab is { } beside && FootprintOf(l.GroupKey)!.Touches(beside)
                ? new BrushHit(null, mirror, Vector2.Zero, mirrorWorld, dab, mirrorDab) : default;
        var uv = frame.UvAt(o);
        projection.Map(uv, default, default, out var stFlat, out _);
        var radius = UvRadius(l, x, y, framePixels, uv, n => frame.UvAt(n), 1f / 2048);
        return new BrushHit(stFlat, mirror, radius, mirrorWorld, dab, mirrorDab);
    }

    private SurfaceFootprint? FootprintOf(string groupKey) => PrepareSkins().Footprints.GetValueOrDefault(groupKey)?.Value;

    private SkinMaps PrepareSkins()
    {
        if (skinMaps is { } known && ReferenceEquals(known.Scan, Ws.Scan))
            return known;
        var scan = Ws.Scan;
        var maps = new SkinMaps(scan, scan?.Groups.SelectMany(g => g.Surfaces).ToList() ?? new List<BakeSurface>(), new(), new());
        foreach (var g in scan?.Skins ?? Enumerable.Empty<SkinGroup>())
        {
            maps.Mirrors[g.Key] = new(() => MirrorMap.Build(g.Surfaces));
            maps.Footprints[g.Key] = new(() => SurfaceFootprint.Build(g.Surfaces) is { Triangles: > 0 } skin ? skin : null);
        }
        Task.Run(() =>
        {
            foreach (var m in maps.Mirrors.Values)
                _ = m.Value?.SidesShareTexture;
            foreach (var f in maps.Footprints.Values)
                _ = f.Value;
        });
        return skinMaps = maps;
    }

    private bool SurfacePaints(Layer l) =>
        l.Mode == PlacementMode.Uv && !l.Tiled && !l.Bender.Active && l.PatternId.Length == 0 && !SidesShared(l) &&
        Ws.Group(l.GroupKey) is { } g && g.Diffuse is not { Overlay: true } && FootprintOf(l.GroupKey) != null;

    private static Matrix3x2 UvToPicture(Projection projection)
    {
        projection.Map(Vector2.Zero, default, default, out var o, out _);
        projection.Map(Vector2.UnitX, default, default, out var u, out _);
        projection.Map(Vector2.UnitY, default, default, out var v, out _);
        return new Matrix3x2(u.X - o.X, u.Y - o.Y, v.X - o.X, v.Y - o.Y, o.X, o.Y);
    }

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

    private BrushHit FacePaintOnBody(Layer l, Projection projection, BodyScan scan, int x, int y, float framePixels, Vector2? mirror, Vector3? mirrorWorld)
    {
        var o = y * frame!.Width + x;
        if (scan.Groups.FindIndex(g => g.Key == scan.MainFaceKey) != frame.SkinAt(o) || MirrorOf(l.GroupKey) is not { } map ||
            !map.Nearest(frame.PositionAt(o), 0.01f, out _, out _, out var uv))
            return default;
        projection.Map(uv, default, default, out var st, out _);
        var radius = UvRadius(l, x, y, framePixels, uv, n => map.Nearest(frame.PositionAt(n), 0.01f, out _, out _, out var near) ? near : null, 1f / 1024);
        return new BrushHit(st, mirror, radius, mirrorWorld);
    }

    private Vector2 UvRadius(Layer l, int x, int y, float framePixels, Vector2 uv, Func<int, Vector2?> uvAt, float fallback)
    {
        var o = y * frame!.Width + x;
        var perPixel = 0f;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            int nx = x + dx, ny = y + dy;
            if (nx < 0 || ny < 0 || nx >= frame.Width || ny >= frame.Height)
                continue;
            var n = ny * frame.Width + nx;
            if (!frame.Hit[n] || frame.SkinAt(n) != frame.SkinAt(o) || uvAt(n) is not { } beside)
                continue;
            var d = Vector2.Distance(beside, uv);
            if (d < 0.02f)
                perPixel = MathF.Max(perPixel, d);
        }
        var r = framePixels * (perPixel > 0 ? perPixel : fallback);
        return new Vector2(r / MathF.Max(l.Size.X, 1e-6f), r / MathF.Max(l.Size.Y, 1e-6f));
    }
}
