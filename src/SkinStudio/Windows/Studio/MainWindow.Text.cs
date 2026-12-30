using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>Text layers: adding one, and its tab in the inspector.</summary>
internal sealed partial class MainWindow
{
    private const float TextWidth = 0.35f, TextWorldWidth = 0.14f;

    private readonly TextThumbs textThumbs = new();
    /// <summary>Apart, so they don't wait behind those that download something.</summary>
    private readonly TextThumbs fontNames = new();
    private readonly LazyPicture textPreview = new();
    /// <summary>The text just added: it says something to be seen by, that goes with the first thing that is typed.</summary>
    private Guid? textFresh;
    private bool textFocus;

    private void DisposeText()
    {
        textThumbs.Dispose();
        fontNames.Dispose();
        textPreview.Dispose();
    }

    private static FontAwesomeIcon IconOf(Layer l) => l.Text != null ? FontAwesomeIcon.Font : l.Restores ? FontAwesomeIcon.Eraser : KindIcon(l.Kind);

    private static string NameOf(Layer l)
    {
        if (l.Name.Length > 0)
            return l.Name;
        if (l.Text == null)
            return Path.GetFileName(l.ImagePath);
        var said = string.Join(' ', l.Text.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return said.Length > 0 ? said : T("Empty text", "Texto vacío");
    }

    private void AddText(SkinGroup group) => AddText(group, null);

    /// <summary>
    /// A text written as a scar, with a scar's settings: the scar's colour, and relief that comes out of the skin (or into it,
    /// for a fresh cut). It stays one text layer: what it says, its font and its shape can be changed like any text.
    /// </summary>
    private void AddScarText(SkinGroup group, Vector4 colour, bool raises) => AddText(group, l =>
    {
        l.Name = T("Scar · text", "Cicatriz · texto");
        l.Tint = colour with { W = 1 };
        l.TintMode = TintMode.Replace;
        l.Opacity = Math.Clamp(colour.W + 0.2f, 0.5f, 0.95f);
        if (group.TextureFor(LayerKind.Normal) != null || group.Normal != null)
        {
            l.InkRelief = ScarTextRelief;
            l.ReliefFrom = ReliefSource.Detail;
            l.ReliefSinks = !raises;
        }
    });

    /// <summary>How high a scar text stands out of the skin (as the sigils written as a scar).</summary>
    private const float ScarTextRelief = 1.2f;

    private void AddText(SkinGroup group, Action<Layer>? scar)
    {
        var style = new TextStyle { Text = T("Your text", "Tu texto"), Font = Cfg.RecentFonts.FirstOrDefault() ?? new FontChoice() };
        var layer = new Layer
        {
            Text = style,
            Kind = LayerKind.Color,
            Blend = BlendMode.Normal,
            GroupKey = group.Key,
            Center = ViewCenter(),
            Size = Vector2.Zero,
            Tall = false,
        };
        if (view == View.Body)
            PlaceOnBody(layer);
        if (scar != null)
            scar(layer); // black letters recoloured by the tint: their darkness is the relief
        else
            StartWithSaved(LookUse.Text, new[] { layer });
        Ed.Add(layer);
        SetTool(Tool.Move);
        ShowTab(InspectorTab.Text);
        textFresh = layer.Id;
        textFocus = true;
    }

    /// <summary>The T key: writes in the text that is selected, or in a new one.</summary>
    private void WriteText()
    {
        if (Ed.Selected is { Text: not null } && selectedLink == null)
        {
            SetTool(Tool.Move);
            ShowTab(InspectorTab.Text);
            textFocus = true;
        }
        else if (CurrentGroup is { } group && group.TextureFor(LayerKind.Color) != null)
            AddText(group);
    }

    /// <summary>The size a text comes in with: its longest side, once it is known how long it is.</summary>
    private bool FitNewText(Layer l)
    {
        if (l.TextSize.X <= 0 || l.TextSize.Y <= 0)
            return false;
        var shape = l.TextSize / MathF.Max(l.TextSize.X, l.TextSize.Y);
        if (l.Mode == PlacementMode.Uv && l.Size == Vector2.Zero)
            l.Size = shape * TextWidth * new Vector2(1, TextureAspect(l));
        else if (l.Mode == PlacementMode.Projected && l.WorldSize == Vector2.Zero)
        {
            l.WorldSize = shape * TextWorldWidth;
            l.Depth = Placement.DefaultDepth(l.WorldSize);
        }
        else
            return false;
        return true;
    }

    private void TextMenuItems(Layer l)
    {
        if (Ui.MenuRow(FontAwesomeIcon.Pen, T("Edit the text", "Editar el texto"), T("Opens the text, its font and its effects.", "Abre el texto, su fuente y sus efectos."), Ui.Accent, "T"))
            afterLayerList = () =>
            {
                Ed.SelectedId = l.Id;
                selectedLink = null;
                WriteText();
            };
        if (Ui.MenuRow(FontAwesomeIcon.Image, T("Turn into a picture", "Convertir en imagen"), FixTextTip,
                       Ui.Accent, problem: l.Image == null || Ws.Texts.Waits(l) ? T("It is still being drawn.", "Todavía se está dibujando.") : null))
            afterLayerList = () => FixText(l);
    }

    private static string FixTextTip => T("The layer keeps its picture as it is now, and can no longer be written in. Ctrl+Z undoes it.",
                                          "La capa conserva su imagen como está ahora y ya no se puede escribir en ella. Ctrl+Z lo deshace.");

    private void FixText(Layer l) => Edit(() =>
    {
        if (l.Name.Length == 0)
            l.Name = NameOf(l);
        l.FixText();
    });

    private void DrawTextProblems(Layer l)
    {
        var state = Ws.Texts.Of(l);
        if (state.NoFont)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, TF("The font {0} is not here", "La fuente {0} no está aquí", l.Text!.Font.Family), () =>
            {
                ImGui.TextWrapped(state.NotAllowed
                    ? T("Downloading fonts is off. The text stays as it was last drawn.", "La descarga de fuentes está desactivada. El texto se queda como se dibujó la última vez.")
                    : l.Text!.Font.Source == FontSource.Online
                        ? T("It could not be downloaded. Check your connection. The text stays as it was last drawn.", "No se pudo descargar. Comprueba tu conexión. El texto se queda como se dibujó la última vez.")
                        : T("This text was made with a font that is not on this computer. The text stays as it was last drawn: import that font, or choose another.",
                            "Este texto se hizo con una fuente que no está en este ordenador. El texto se queda como se dibujó la última vez: importa esa fuente o elige otra."));
                if (state.NotAllowed && ImGui.SmallButton(T("Allow downloads", "Permitir descargas")))
                    AllowFonts(true);
                if (state.NotAllowed)
                    ImGui.SameLine();
                if (ImGui.SmallButton(T("Try again", "Reintentar") + "##font"))
                    Ws.Texts.Retry(l);
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Choose a font…", "Elegir una fuente…")))
                    Open(Panel.Fonts);
            });
        else if (state.Problem != null)
            Ui.Callout(FontAwesomeIcon.TimesCircle, Ui.Danger, T("The text could not be drawn", "No se pudo dibujar el texto"), () =>
            {
                ImGui.TextWrapped(state.Problem);
                if (ImGui.SmallButton(T("Try again", "Reintentar") + "##text"))
                    Ws.Texts.Retry(l);
            });
        else if (state.Missing.Count > 0)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, T("Some characters are missing", "Faltan algunos caracteres"), () =>
            {
                var codes = string.Join("  ", state.Missing.Take(8).Select(c => "U+" + char.ConvertToUtf32(c, 0).ToString("X4")));
                ImGui.TextWrapped((state.Offline
                    ? T("The fonts that have them could not be downloaded: ", "Las fuentes que los tienen no se pudieron descargar: ")
                    : T("No font has them: ", "Ninguna fuente los tiene: ")) + codes);
                if (state.Offline && ImGui.SmallButton(T("Try again", "Reintentar") + "##missing"))
                    Ws.Texts.Retry(l);
            });
    }

    // What changes a text. A text never changes itself: another takes its place.
    private void Write(Layer l, Func<TextStyle, TextStyle> change) => Edit(() => l.Text = change(l.Text!));

    private void WriteLook(Layer l, Func<TextLook, TextLook> change) => Write(l, t => t with { Look = change(t.Look) });

    private void TextSlider(Layer l, string label, float value, float min, float max, string format, Func<TextStyle, float, TextStyle> set, string tip = "") 
    {
        SliderEdit(label, value, min, max, format, v => l.Text = set(l.Text!, v));
        Tooltip(tip);
    }

    private void LookSlider(Layer l, string label, float value, float min, float max, string format, Func<TextLook, float, TextLook> set, string tip = "") =>
        TextSlider(l, label, value, min, max, format, (t, v) => t with { Look = set(t.Look, v) }, tip);

    private void LookColour(Layer l, string label, Vector3 value, Func<TextLook, Vector3, TextLook> set, string tip = "")
    {
        if (ImGui.ColorEdit3(Field(label), ref value, ImGuiColorEditFlags.DisplayHex))
            l.Text = l.Text! with { Look = set(l.Text.Look, value) };
        TrackEdit();
        Tooltip(tip);
    }

    private void TextCheck(Layer l, string label, bool value, Func<TextStyle, bool, TextStyle> set, string tip = "")
    {
        if (ImGui.Checkbox(label, ref value))
            Write(l, t => set(t, value));
        Tooltip(tip);
    }

    private void TextCombo(Layer l, string label, int value, string[] names, Func<TextStyle, int, TextStyle> set, string tip = "")
    {
        if (ImGui.Combo(Field(label), ref value, names, names.Length))
            Write(l, t => set(t, value));
        Tooltip(tip);
    }

    private void DrawText(Layer l)
    {
        var start = ImGui.GetCursorScreenPos();
        var t = l.Text!;
        DrawTextPreview(l);
        DrawTextBox(l);
        DrawFontRow(l);
        DrawTextSize(l);
        DrawLetterRow(l);
        Spot("inspector.text", start);

        var colour = l.Kind == LayerKind.Color;
        Ui.Section(T("Colour", "Color"), FontAwesomeIcon.Palette);
        if (colour)
            DrawTextFill(l);
        else
            Ui.Hint(l.Kind == LayerKind.Normal
                ? T("As relief, light parts are high: the letters stand out of the skin. How much is in Look.", "Como relieve, lo claro es alto: las letras sobresalen de la piel. Cuánto, en Aspecto.")
                : T("As shine, light parts shine. The value to paint is in Look.", "Como brillo, lo claro brilla. El valor que se pinta está en Aspecto."));
        DrawTextEffects(l, colour);

        Ui.Section(T("Details", "Detalles"), FontAwesomeIcon.SlidersH);
        if (Fold("textChar", FontAwesomeIcon.TextWidth, T("Letters", "Letras"), HasLetterChanges(t), T("Spacing, width, weight, slant and the special shapes of the font.",
                                                                                                     "Espaciado, anchura, grosor, inclinación y las formas especiales de la fuente.")))
            DrawLetters(l);
        if (Fold("textPar", FontAwesomeIcon.Paragraph, T("Lines and direction", "Líneas y dirección"), t.Leading > 0 || t.WrapAt > 0 || t.Flow != TextFlow.Horizontal || t.Way != TextWay.Auto,
                 T("Space between lines, automatic line breaks, writing in columns or from right to left.", "Espacio entre líneas, saltos de línea automáticos, escribir en columnas o de derecha a izquierda.")))
            DrawLines(l);
        if (Fold("textWarp", FontAwesomeIcon.BezierCurve, T("Shape", "Forma"), t.Warp != TextWarp.None, T("Bends the text: arcs, waves, a circle…", "Deforma el texto: arcos, ondas, un círculo…")))
            DrawWarp(l);
        if (Fold("textQuality", FontAwesomeIcon.Gem, T("Quality", "Calidad"), t.Detail != TextDetail.High || t.Edge != TextEdge.Smooth, T("How large the text is drawn and how its edges are.", "A qué tamaño se dibuja el texto y cómo son sus bordes.")))
            DrawQuality(l);
    }

    private static bool HasLetterChanges(TextStyle t) =>
        t.Tracking != 0 || t.WordSpace != 0 || t.WidthScale != 1 || t.Embolden != 0 || t.Slant != 0 || !t.Kerning || !t.Ligatures || t.FancyLigatures || t.Swashes || t.Alternates || t.OldNumerals ||
        t.StyleSet != 0 || t.Han != HanStyle.Auto;

    /// <summary>The text as it is drawn. The font of the window lacks most of the world's scripts: the box where it is typed can't show it.</summary>
    private void DrawTextPreview(Layer l)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, S(84));
        var min = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var fill = l.Text!.Look.Fill;
        var main = fill.Kind == FillKind.None ? l.Text.Look.Stroke.Colour : fill.Colour;
        var light = l.Kind != LayerKind.Color || Vector3.Dot(main, new Vector3(0.3f, 0.6f, 0.1f)) > 0.55f;
        dl.AddRectFilled(min, min + size, ImGui.GetColorU32(light ? new Vector4(0.26f, 0.20f, 0.18f, 1) : new Vector4(0.93f, 0.86f, 0.80f, 1)), S(5));
        if (l.Image is { } img && textPreview.Show(img, "text preview", () => Shrink(img, 768)) is { } wrap && l.Text.Text.Length > 0)
        {
            var fit = MathF.Min((size.X - S(12)) / wrap.Width, (size.Y - S(8)) / wrap.Height);
            var drawn = new Vector2(wrap.Width, wrap.Height) * fit;
            var at = min + (size - drawn) / 2;
            dl.AddImage(wrap.Handle, at, at + drawn);
        }
        ImGui.Dummy(size);
        Tooltip(T("The text as it is drawn.", "El texto como se dibuja."));
        if (Ws.Texts.Of(l).Busy)
        {
            var after = ImGui.GetCursorPos();
            ImGui.SetCursorScreenPos(min + new Vector2(size.X - ImGui.GetTextLineHeight() - S(6), S(6)));
            Ui.Spinner(light ? new Vector4(1, 1, 1, 0.8f) : new Vector4(0, 0, 0, 0.7f));
            ImGui.SetCursorPos(after);
        }
    }

    private void DrawTextBox(Layer l)
    {
        var fresh = textFresh == l.Id;
        var field = fresh ? string.Empty : TextBox.ToField(l.Text!.Text);
        var io = ImGui.GetIO();
        var pasting = io.KeyCtrl && !io.KeyAlt && ImGui.IsKeyPressed(ImGuiKey.V) || io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Insert);
        string? clip = null;
        // The field would lose the emojis of what is pasted: it gets them as it can keep them.
        if (pasting && textBoxActive && ImGui.GetClipboardText() is { Length: > 0 } pasted && pasted.Any(char.IsSurrogate))
        {
            clip = pasted;
            ImGui.SetClipboardText(TextBox.ToField(pasted));
        }
        if (textFocus)
        {
            ImGui.SetKeyboardFocusHere();
            textFocus = false;
        }
        var min = ImGui.GetCursorScreenPos();
        var changed = ImGui.InputTextMultiline("##text", ref field, TextStyle.MaxLength * 4, new Vector2(-1, ImGui.GetTextLineHeight() * 4 + S(8)));
        if (changed)
        {
            textFresh = null;
            var said = TextBox.FromField(field);
            if (said.Length > TextStyle.MaxLength)
                said = said[..TextStyle.MaxLength];
            l.Text = l.Text! with { Text = said };
        }
        TrackEdit();
        textBoxActive = ImGui.IsItemActive();
        if (clip != null)
            ImGui.SetClipboardText(clip);
        else if (textBoxActive && io.KeyCtrl && (ImGui.IsKeyPressed(ImGuiKey.C) || ImGui.IsKeyPressed(ImGuiKey.X)) && ImGui.GetClipboardText() is { Length: > 0 } copied && TextBox.FromField(copied) is var whole && whole != copied)
            ImGui.SetClipboardText(whole);
        if (field.Length == 0)
            ImGui.GetWindowDrawList().AddText(min + ImGui.GetStyle().FramePadding, ImGui.GetColorU32(Muted), T("Write here, in any language", "Escribe aquí, en cualquier idioma"));

        var style = ImGui.GetStyle().ItemSpacing.X;
        if (Ui.IconButton("symbols", FontAwesomeIcon.Icons, T("Symbols, emojis, runes, accents and letters that are hard to type", "Símbolos, emojis, runas, acentos y letras difíciles de escribir")))
            Open(Panel.Symbols);
        ImGui.SameLine();
        if (Ui.IconButton("paste", FontAwesomeIcon.Paste, T("Adds what you copied at the end of the text", "Añade al final del texto lo que hayas copiado")))
            AddToText(l, ImGui.GetClipboardText() ?? string.Empty);
        ImGui.SameLine();
        var align = (int)l.Text!.Align;
        if (Ui.Segmented("align", new (FontAwesomeIcon?, string, string?)[]
            {
                (FontAwesomeIcon.AlignLeft, string.Empty, T("To the left (at the top in columns)", "A la izquierda (arriba en columnas)")),
                (FontAwesomeIcon.AlignCenter, string.Empty, T("Centred", "Centrado")),
                (FontAwesomeIcon.AlignRight, string.Empty, T("To the right (at the bottom in columns)", "A la derecha (abajo en columnas)")),
                (FontAwesomeIcon.AlignJustify, string.Empty, T("Justified: every line as long as the longest one", "Justificado: todas las líneas tan largas como la mayor")),
            }, ref align))
            Write(l, t => t with { Align = (TextAlign)align });
    }

    private bool textBoxActive;

    private void AddToText(Layer l, string more)
    {
        if (more.Length == 0)
            return;
        var fresh = textFresh == l.Id;
        textFresh = null;
        Write(l, t => (t with { Text = (fresh ? string.Empty : t.Text) + more }).Repaired());
    }

    private void DrawFontRow(Layer l)
    {
        var t = l.Text!;
        Ws.Fonts.Prepare();
        var arrows = Ui.IconButtonWidth(FontAwesomeIcon.ChevronLeft) + Ui.IconButtonWidth(FontAwesomeIcon.ChevronRight) + S(4);
        var height = ImGui.GetFrameHeight() * 1.5f;
        var width = ImGui.GetContentRegionAvail().X - arrows - S(4);
        var pos = ImGui.GetCursorScreenPos();
        if (ImGui.Button("##font", new Vector2(width, height)))
            Open(Panel.Fonts);
        Tooltip(TF("{0}: open the font library", "{0}: abrir la biblioteca de fuentes", t.Font.Family));
        FontSample(ImGui.GetWindowDrawList(), t.Font, t.Font.Family, pos + S2(8, 3), new Vector2(width - S(30), height - S(6)), ImGui.GetColorU32(ImGuiCol.Text));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.GetWindowDrawList().AddText(new Vector2(pos.X + width - S(18), pos.Y + (height - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(Muted), FontAwesomeIcon.CaretDown.ToIconString());
        ImGui.SameLine(0, S(4));
        var middle = ImGui.GetCursorPosY() + (height - ImGui.GetFrameHeight()) / 2;
        ImGui.SetCursorPosY(middle);
        if (Ui.IconButton("prevFont", FontAwesomeIcon.ChevronLeft, T("The font before, of those the library shows", "La fuente anterior, de las que muestra la biblioteca")))
            StepFont(l, -1);
        ImGui.SameLine(0, S(4));
        // The line starts at the top of the button of the font.
        ImGui.SetCursorPosY(middle);
        if (Ui.IconButton("nextFont", FontAwesomeIcon.ChevronRight, T("The next font, of those the library shows", "La fuente siguiente, de las que muestra la biblioteca")))
            StepFont(l, 1);

        var family = Ws.Fonts.Find(t.Font);
        var weights = family is { Weights.Count: > 0 } ? family.Weights : new[] { t.Font.Weight };
        var names = weights.Select(WeightName).ToArray();
        var at = Math.Max(0, weights.ToList().IndexOf(t.Font.Weight));
        using (ImRaii.Disabled(weights.Count < 2))
            if (ImGui.Combo(Field(T("Weight", "Grosor")), ref at, names, names.Length))
                Write(l, x => x with { Font = x.Font with { Weight = weights[at] } });
        Tooltip(weights.Count < 2 ? T("This font has only one. “Fatter” in Letters makes any font thicker or thinner.", "Esta fuente solo tiene uno. «Engordar», en Letras, hace cualquier fuente más gruesa o más fina.") : string.Empty);
    }

    private static Vector2 S2(float x, float y) => Ui.S(x, y);

    private static string WeightName(int weight) => weight switch
    {
        <= 100 => T("Thin", "Muy fina"),
        <= 200 => T("Extra light", "Extrafina"),
        <= 300 => T("Light", "Fina"),
        <= 400 => T("Regular", "Normal"),
        <= 500 => T("Medium", "Media"),
        <= 600 => T("Semi-bold", "Seminegrita"),
        <= 700 => T("Bold", "Negrita"),
        <= 800 => T("Extra bold", "Extranegrita"),
        _ => T("Black", "Ultranegra"),
    } + $" · {weight}";

    /// <summary>The size of the letters themselves, whatever the size of the whole text.</summary>
    private void DrawTextSize(Layer l)
    {
        var onBody = l.Mode == PlacementMode.Projected;
        var size = onBody ? l.WorldSize : l.Size;
        if (l.TextSize.Y <= 0 || size.Y <= 0)
            return;
        var now = size.Y / l.TextSize.Y * 100f;
        SliderEdit(T("Letter size", "Tamaño de letra"), now, onBody ? 0.2f : 0.3f, onBody ? 40f : 60f, onBody ? "%.1f cm" : "%.1f%%", v =>
        {
            var k = MathF.Max(v, 0.05f) / now;
            if (onBody)
                l.WorldSize *= k;
            else
                l.Size *= k;
        }, ImGuiSliderFlags.Logarithmic);
        Tooltip(T("It stays the same while you write: the text grows, not its letters. The handles in the view change it too.",
                  "No cambia mientras escribes: crece el texto, no sus letras. También se cambia con los tiradores de la vista."));
    }

    private void DrawLetterRow(Layer l)
    {
        var t = l.Text!;
        ImGui.BeginGroup();
        if (Ui.IconButton("italic", FontAwesomeIcon.Italic, Ws.Fonts.Find(t.Font) is { HasItalic: true }
                              ? T("Italic", "Cursiva") : T("Italic: this font has none of its own, so its letters are slanted", "Cursiva: esta fuente no tiene una propia, así que se inclinan sus letras"), t.Font.Italic || t.Slant > 0))
            Write(l, x => x.Font.Italic || x.Slant > 0 ? x with { Font = x.Font with { Italic = false }, Slant = 0 }
                       : Ws.Fonts.Find(x.Font) is { HasItalic: true } ? x with { Font = x.Font with { Italic = true } } : x with { Slant = 12 });
        ImGui.SameLine(0, S(3));
        if (Ui.IconButton("underline", FontAwesomeIcon.Underline, T("Underlined", "Subrayado"), t.Underline))
            Write(l, x => x with { Underline = !x.Underline });
        ImGui.SameLine(0, S(3));
        if (Ui.IconButton("strike", FontAwesomeIcon.Strikethrough, T("Struck through", "Tachado"), t.Strike))
            Write(l, x => x with { Strike = !x.Strike });
        ImGui.EndGroup();
        ImGui.SameLine(0, S(8));
        var at = (int)t.Case;
        if (Ui.Segmented("case", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, "Aa", T("As it was typed", "Como se escribió")),
                (null, "AA", T("All in capitals", "Todo en mayúsculas")),
                (null, "aa", T("All in small letters", "Todo en minúsculas")),
                (null, "Aa Aa", T("A capital at the start of each word", "Mayúscula al principio de cada palabra")),
                (null, "Tt", T("Small capitals", "Versalitas")),
            }, ref at, fill: true))
            Write(l, x => x with { Case = (TextCase)at });
    }

    private void DrawTextFill(Layer l)
    {
        if (Ui.Button(FontAwesomeIcon.Magic, T("Text styles…", "Estilos de texto…"), tooltip: T("Ready-made looks: inks, metals, neon, scars… And the ones you save.",
                                                                                                "Aspectos ya hechos: tintas, metales, neón, cicatrices… Y los que guardes.")))
            Open(Panel.TextLooks);
        var f = l.Text!.Look.Fill;
        var kind = (int)f.Kind;
        if (Ui.Segmented("fill", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("One colour", "Un color"), null),
                (null, T("Gradient", "Degradado"), T("From one colour to another, in any direction.", "De un color a otro, en cualquier dirección.")),
                (null, T("Round", "Redondo"), T("A gradient from the centre outwards.", "Un degradado del centro hacia fuera.")),
                (null, T("None", "Ninguno"), T("Only the outline and the effects.", "Solo el contorno y los efectos.")),
            }, ref kind, fill: true))
            WriteLook(l, k => k with
            {
                Fill = k.Fill with { Kind = (FillKind)kind },
                // With nothing else, the text would disappear.
                Stroke = kind == (int)FillKind.None && !k.Stroke.On ? k.Stroke with { On = true, Colour = k.Fill.Colour, Place = StrokePlace.Centre } : k.Stroke,
            });
        if (f.Kind == FillKind.None)
            return;
        var gradient = f.Kind != FillKind.Solid;
        LookColour(l, gradient ? T("From", "Desde") : T("Ink", "Tinta"), f.Colour, (k, v) => k with { Fill = k.Fill with { Colour = v } });
        if (gradient)
        {
            if (f.HasMiddle)
                LookColour(l, T("Through", "Pasando por"), f.Middle, (k, v) => k with { Fill = k.Fill with { Middle = v } });
            LookColour(l, T("To", "Hasta"), f.End, (k, v) => k with { Fill = k.Fill with { End = v } });
            TextCheck(l, T("Three colours", "Tres colores"), f.HasMiddle, (t, v) => t with { Look = t.Look with { Fill = t.Look.Fill with { HasMiddle = v } } });
            var turn = T("Turn round", "Invertir");
            Ui.Flow(ImGui.CalcTextSize(turn).X + ImGui.GetFrameHeight());
            if (ImGui.SmallButton(turn))
                WriteLook(l, k => k with { Fill = k.Fill with { Colour = k.Fill.End, End = k.Fill.Colour, MiddleAt = 1 - k.Fill.MiddleAt } });
            TextCheck(l, T("In each line", "En cada línea"), f.PerLine, (t, v) => t with { Look = t.Look with { Fill = t.Look.Fill with { PerLine = v } } },
                      T("The gradient starts again in each line, instead of going over the whole text.", "El degradado empieza de nuevo en cada línea, en vez de recorrer todo el texto."));
            if (f.HasMiddle)
                LookSlider(l, T("Middle at", "Centro en"), f.MiddleAt, 0.02f, 0.98f, "%.2f", (k, v) => k with { Fill = k.Fill with { MiddleAt = v } });
            if (f.Kind == FillKind.Linear)
                LookSlider(l, T("Angle", "Ángulo"), f.Angle, -180f, 180f, "%.0f°", (k, v) => k with { Fill = k.Fill with { Angle = v } });
            LookSlider(l, T("Length", "Longitud"), f.Scale, 0.1f, 3f, "%.2f", (k, v) => k with { Fill = k.Fill with { Scale = v } },
                       T("1: the gradient takes the whole text. Less: it is over sooner.", "1: el degradado ocupa todo el texto. Menos: termina antes."));
        }
        LookSlider(l, T("Fill opacity", "Opacidad del relleno"), f.Opacity, 0f, 1f, "%.2f", (k, v) => k with { Fill = k.Fill with { Opacity = v } },
                   T("Of the letters only: outlines and effects stay.", "Solo de las letras: los contornos y efectos se quedan."));
    }

    /// <summary>The title of an effect, with the box that turns it on. True while its settings are open.</summary>
    private bool Effect(Layer l, string key, FontAwesomeIcon icon, string title, bool on, Func<TextLook, bool, TextLook> turn, string tip)
    {
        var at = ImGui.GetCursorScreenPos();
        var box = ImGui.GetFrameHeight() + S(4);
        bool open;
        using (ImRaii.PushIndent(box))
            open = Fold(key, icon, title, false, tip);
        var row = ImGui.GetItemRectMin();
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorScreenPos(new Vector2(at.X, row.Y));
        var now = on;
        bool turned;
        // Without a border, the empty box can't be told from what is behind.
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f))
        using (ImRaii.PushColor(ImGuiCol.Border, Ui.Muted with { W = 0.7f }))
            turned = ImGui.Checkbox("##on" + key, ref now);
        if (turned)
        {
            WriteLook(l, k => turn(k, now));
            if (now)
                openFolds.Add(key);
        }
        Tooltip(tip);
        ImGui.SetCursorPos(after);
        return open;
    }

    private void DrawTextEffects(Layer l, bool colour)
    {
        Ui.Section(T("Effects", "Efectos"), FontAwesomeIcon.Magic);
        var k = l.Text!.Look;
        if (Effect(l, "fxStroke", FontAwesomeIcon.PenNib, T("Outline", "Contorno"), k.Stroke.On, (x, on) => x with { Stroke = x.Stroke with { On = on } }, T("A line round the letters.", "Una línea alrededor de las letras.")))
            DrawStroke(l, k.Stroke, (x, s) => x with { Stroke = s }, colour);
        if (Effect(l, "fxStroke2", FontAwesomeIcon.PenNib, T("Second outline", "Segundo contorno"), k.Stroke2.On, (x, on) => x with { Stroke2 = x.Stroke2 with { On = on } },
                   T("Another line, behind the first one: make it wider than that one to see it.", "Otra línea, detrás de la primera: hazla más ancha que aquella para verla.")))
            DrawStroke(l, k.Stroke2, (x, s) => x with { Stroke2 = s }, colour);
        if (colour)
        {
            if (Effect(l, "fxShadow", FontAwesomeIcon.Clone, T("Shadow", "Sombra"), k.Shadow.On, (x, on) => x with { Shadow = x.Shadow with { On = on } }, T("The shadow the letters cast on the skin.", "La sombra que las letras proyectan sobre la piel.")))
                DrawShadow(l, k.Shadow, (x, s) => x with { Shadow = s });
            if (Effect(l, "fxInner", FontAwesomeIcon.Adjust, T("Inner shadow", "Sombra interior"), k.InnerShadow.On, (x, on) => x with { InnerShadow = x.InnerShadow with { On = on } }, T("As if the letters were cut out of the skin.", "Como si las letras estuvieran recortadas en la piel.")))
                DrawShadow(l, k.InnerShadow, (x, s) => x with { InnerShadow = s });
            if (Effect(l, "fxGlow", FontAwesomeIcon.Lightbulb, T("Outer glow", "Resplandor exterior"), k.Glow.On, (x, on) => x with { Glow = x.Glow with { On = on } },
                       T("A halo round the letters. It is painted: for light that shows in the dark, turn on the glow in Look.", "Un halo alrededor de las letras. Está pintado: para luz que se vea a oscuras, activa el resplandor en Aspecto.")))
                DrawTextGlow(l, k.Glow, (x, s) => x with { Glow = s });
            if (Effect(l, "fxInnerGlow", FontAwesomeIcon.Sun, T("Inner glow", "Resplandor interior"), k.InnerGlow.On, (x, on) => x with { InnerGlow = x.InnerGlow with { On = on } }, T("Light from the edges of the letters inwards.", "Luz desde los bordes de las letras hacia dentro.")))
                DrawTextGlow(l, k.InnerGlow, (x, s) => x with { InnerGlow = s });
            if (Effect(l, "fxBevel", FontAwesomeIcon.Cube, T("Bevel", "Bisel"), k.Bevel.On, (x, on) => x with { Bevel = x.Bevel with { On = on } },
                       T("Painted light and shade, as in metal letters. For relief that takes the light of the game, turn it on in Look.", "Luces y sombras pintadas, como en letras de metal. Para un relieve que reciba la luz del juego, actívalo en Aspecto.")))
                DrawBevel(l);
        }
        if (Effect(l, "fxWear", FontAwesomeIcon.Stamp, T("Worn ink", "Tinta gastada"), k.Wear.On, (x, on) => x with { Wear = x.Wear with { On = on } }, T("Uneven edges and missing ink, as in an old tattoo or a stamp.", "Bordes irregulares y tinta que falta, como en un tatuaje viejo o un sello.")))
            DrawWear(l);
        ImGui.Dummy(Ui.S(0, 2));
        if (!colour)
            Ui.Hint(T("Shadows, glows and bevel are only for colour.", "Las sombras, los resplandores y el bisel son solo para el color."));
    }

    private void DrawStroke(Layer l, TextStroke s, Func<TextLook, TextStroke, TextLook> set, bool colour)
    {
        using var id = ImRaii.PushId(ReferenceEquals(s, l.Text!.Look.Stroke) ? "s1" : "s2");
        if (colour)
            LookColour(l, T("Colour", "Color"), s.Colour, (k, v) => set(k, s with { Colour = v }));
        LookSlider(l, T("Width", "Anchura"), s.Size, 0.2f, 25f, "%.1f", (k, v) => set(k, s with { Size = v }), T("In hundredths of the size of the letters, like all the sizes here.", "En centésimas del tamaño de las letras, como todas las medidas de aquí."));
        var place = (int)s.Place;
        if (Choice(T("Where", "Dónde"), "place", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Outside", "Fuera"), null), (null, T("Middle", "Centro"), T("Half outside and half inside the edge", "Mitad fuera y mitad dentro del borde")), (null, T("Inside", "Dentro"), null),
            }, ref place))
            WriteLook(l, k => set(k, s with { Place = (StrokePlace)place }));
        LookSlider(l, T("Opacity", "Opacidad"), s.Opacity, 0f, 1f, "%.2f", (k, v) => set(k, s with { Opacity = v }));
    }

    private void DrawShadow(Layer l, TextShadow s, Func<TextLook, TextShadow, TextLook> set)
    {
        using var id = ImRaii.PushId(ReferenceEquals(s, l.Text!.Look.Shadow) ? "out" : "in");
        LookColour(l, T("Colour", "Color"), s.Colour, (k, v) => set(k, s with { Colour = v }));
        LookSlider(l, T("Opacity", "Opacidad"), s.Opacity, 0f, 1f, "%.2f", (k, v) => set(k, s with { Opacity = v }));
        LookSlider(l, T("Light from", "Luz desde"), s.Angle, -180f, 180f, "%.0f°", (k, v) => set(k, s with { Angle = v }), T("120° is the upper left, 90° right above.", "120° es arriba a la izquierda, 90° justo encima."));
        LookSlider(l, T("Distance", "Distancia"), s.Distance, 0f, 40f, "%.1f", (k, v) => set(k, s with { Distance = v }));
        LookSlider(l, T("Blur", "Desenfoque"), s.Size, 0f, 40f, "%.1f", (k, v) => set(k, s with { Size = v }));
        LookSlider(l, T("Spread", "Extensión"), s.Spread, 0f, 1f, "%.2f", (k, v) => set(k, s with { Spread = v }), T("How much of the blur is solid.", "Qué parte del desenfoque es sólida."));
    }

    private void DrawTextGlow(Layer l, TextGlow s, Func<TextLook, TextGlow, TextLook> set)
    {
        using var id = ImRaii.PushId(ReferenceEquals(s, l.Text!.Look.Glow) ? "out" : "in");
        LookColour(l, T("Colour", "Color"), s.Colour, (k, v) => set(k, s with { Colour = v }));
        LookSlider(l, T("Opacity", "Opacidad"), s.Opacity, 0f, 1f, "%.2f", (k, v) => set(k, s with { Opacity = v }));
        LookSlider(l, T("Size", "Tamaño"), s.Size, 0f, 50f, "%.1f", (k, v) => set(k, s with { Size = v }));
        LookSlider(l, T("Spread", "Extensión"), s.Spread, 0f, 1f, "%.2f", (k, v) => set(k, s with { Spread = v }), T("How much of the blur is solid.", "Qué parte del desenfoque es sólida."));
    }

    private void DrawBevel(Layer l)
    {
        using var id = ImRaii.PushId("bevel");
        var b = l.Text!.Look.Bevel;
        var kind = (int)b.Kind;
        if (Choice(T("Type", "Tipo"), "kind", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Raised", "Elevado"), null), (null, T("Engraved", "Grabado"), null), (null, T("Outside", "Fuera"), T("Round the letters, not on them", "Alrededor de las letras, no en ellas")),
            }, ref kind))
            WriteLook(l, k => k with { Bevel = k.Bevel with { Kind = (BevelKind)kind } });
        LookSlider(l, T("Size", "Tamaño"), b.Size, 0.5f, 25f, "%.1f", (k, v) => k with { Bevel = k.Bevel with { Size = v } });
        LookSlider(l, T("Depth", "Profundidad"), b.Depth, 0.1f, 5f, "%.1f", (k, v) => k with { Bevel = k.Bevel with { Depth = v } });
        LookSlider(l, T("Soften", "Suavizar"), b.Soften, 0f, 10f, "%.1f", (k, v) => k with { Bevel = k.Bevel with { Soften = v } });
        LookSlider(l, T("Light from", "Luz desde"), b.Angle, -180f, 180f, "%.0f°", (k, v) => k with { Bevel = k.Bevel with { Angle = v } }, T("120° is the upper left, 90° right above.", "120° es arriba a la izquierda, 90° justo encima."));
        LookSlider(l, T("Light height", "Altura de la luz"), b.Altitude, 0f, 90f, "%.0f°", (k, v) => k with { Bevel = k.Bevel with { Altitude = v } });
        LookColour(l, T("Light colour", "Color de la luz"), b.Light, (k, v) => k with { Bevel = k.Bevel with { Light = v } });
        LookSlider(l, T("Light strength", "Fuerza de la luz"), b.LightOpacity, 0f, 1f, "%.2f", (k, v) => k with { Bevel = k.Bevel with { LightOpacity = v } });
        LookColour(l, T("Shade colour", "Color de la sombra"), b.Dark, (k, v) => k with { Bevel = k.Bevel with { Dark = v } });
        LookSlider(l, T("Shade strength", "Fuerza de la sombra"), b.DarkOpacity, 0f, 1f, "%.2f", (k, v) => k with { Bevel = k.Bevel with { DarkOpacity = v } });
    }

    private void DrawWear(Layer l)
    {
        using var id = ImRaii.PushId("wear");
        var w = l.Text!.Look.Wear;
        LookSlider(l, T("Uneven edges", "Bordes irregulares"), w.Rough, 0f, 1f, "%.2f", (k, v) => k with { Wear = k.Wear with { Rough = v } });
        LookSlider(l, T("Missing ink", "Tinta que falta"), w.Missing, 0f, 1f, "%.2f", (k, v) => k with { Wear = k.Wear with { Missing = v } });
        LookSlider(l, T("Grain size", "Tamaño del grano"), w.Grain, 0f, 1f, "%.2f", (k, v) => k with { Wear = k.Wear with { Grain = v } });
        if (Ui.Button(FontAwesomeIcon.Dice, T("Another pattern", "Otro patrón"), tooltip: T("The same wear, in other places.", "El mismo desgaste, en otros sitios.")))
            WriteLook(l, k => k with { Wear = k.Wear with { Seed = unchecked(k.Wear.Seed * 31 + 7) } });
    }

    private void DrawLetters(Layer l)
    {
        var t = l.Text!;
        TextSlider(l, T("Letter spacing", "Espacio entre letras"), t.Tracking, -20f, 100f, "%.0f", (x, v) => x with { Tracking = v }, T("Joined writing, such as Arabic, stretches its strokes instead of breaking.", "La escritura unida, como la árabe, alarga sus trazos en vez de romperse."));
        TextSlider(l, T("Word spacing", "Espacio entre palabras"), t.WordSpace, -20f, 100f, "%.0f", (x, v) => x with { WordSpace = v });
        TextSlider(l, T("Width", "Anchura"), t.WidthScale, 0.4f, 2.5f, "%.2f", (x, v) => x with { WidthScale = v }, T("Narrower or wider letters.", "Letras más estrechas o más anchas."));
        TextSlider(l, T("Fatter", "Engordar"), t.Embolden, -4f, 8f, "%.1f", (x, v) => x with { Embolden = v }, T("Makes the strokes of any font thicker, or thinner below 0.", "Hace más gruesos los trazos de cualquier fuente, o más finos por debajo de 0."));
        TextSlider(l, T("Slant", "Inclinación"), t.Slant, -45f, 45f, "%.0f°", (x, v) => x with { Slant = v });
        TextSlider(l, T("Style set", "Juego de estilo"), t.StyleSet, 0f, 20f, "%.0f", (x, v) => x with { StyleSet = (int)MathF.Round(v) },
                   T("Some fonts carry other shapes for their letters, in numbered sets. 0: none.", "Algunas fuentes llevan otras formas para sus letras, en juegos numerados. 0: ninguno."));
        TextCheck(l, T("Kerning", "Kerning"), t.Kerning, (x, v) => x with { Kerning = v }, T("Brings together pairs like AV, as the font says.", "Acerca pares como AV, según indica la fuente."));
        Flowing(T("Ligatures", "Ligaduras"));
        TextCheck(l, T("Ligatures", "Ligaduras"), t.Ligatures, (x, v) => x with { Ligatures = v }, T("Joins letters like fi into one shape.", "Une letras como fi en una sola forma."));
        Flowing(T("Fancy ligatures", "Ligaduras decorativas"));
        TextCheck(l, T("Fancy ligatures", "Ligaduras decorativas"), t.FancyLigatures, (x, v) => x with { FancyLigatures = v }, T("The ones the font keeps for special occasions, like ct and st.", "Las que la fuente guarda para ocasiones especiales, como ct y st."));
        Flowing(T("Swashes", "Florituras"));
        TextCheck(l, T("Swashes", "Florituras"), t.Swashes, (x, v) => x with { Swashes = v }, T("Letters with long flourishes, if the font has them.", "Letras con trazos largos y decorativos, si la fuente los tiene."));
        Flowing(T("Alternate letters", "Letras alternativas"));
        TextCheck(l, T("Alternate letters", "Letras alternativas"), t.Alternates, (x, v) => x with { Alternates = v }, T("Other shapes for some letters, if the font has them.", "Otras formas para algunas letras, si la fuente las tiene."));
        Flowing(T("Old-style numbers", "Números antiguos"));
        TextCheck(l, T("Old-style numbers", "Números antiguos"), t.OldNumerals, (x, v) => x with { OldNumerals = v }, T("Numbers that go up and down like small letters.", "Números que suben y bajan como las minúsculas."));
        TextCombo(l, T("Chinese characters", "Caracteres chinos"), (int)t.Han, new[] { T("Automatic", "Automático"), T("Japanese", "Japoneses"), T("Simplified Chinese", "Chino simplificado"), T("Traditional Chinese", "Chino tradicional"), T("Korean", "Coreanos") },
                  (x, v) => x with { Han = (HanStyle)v }, T("The same character is drawn differently in each language. Automatic tells by the rest of the text.", "El mismo carácter se dibuja distinto en cada idioma. Automático lo deduce por el resto del texto."));
        if (HasLetterChanges(t) && ImGui.SmallButton(T("Back to normal", "Volver a lo normal") + "##letters"))
            Write(l, x =>
            {
                var plain = new TextStyle();
                return x with
                {
                    Tracking = 0, WordSpace = 0, WidthScale = 1, Embolden = 0, Slant = 0, StyleSet = 0, Kerning = plain.Kerning, Ligatures = plain.Ligatures, FancyLigatures = false, Swashes = false, Alternates = false,
                    OldNumerals = false, Han = HanStyle.Auto,
                };
            });
    }

    private static void Flowing(string label) => Ui.Flow(ImGui.CalcTextSize(label).X + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X);

    private void DrawLines(Layer l)
    {
        var t = l.Text!;
        var flow = (int)t.Flow;
        if (Ui.Segmented("flow", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Horizontal", "Horizontal"), null),
                (null, T("Column", "Columna"), T("From the top down, with every letter upright.", "De arriba abajo, con todas las letras derechas.")),
                (null, T("Column, Latin on its side", "Columna, latino tumbado"), T("From the top down, as Japanese and Chinese are set: Latin letters and numbers lie on their side.", "De arriba abajo, como se componen el japonés y el chino: las letras latinas y los números van tumbados.")),
            }, ref flow, fill: true))
            Edit(() =>
            {
                l.Text = l.Text! with { Flow = (TextFlow)flow };
                // It bends along the writing.
                l.Tall = flow != (int)TextFlow.Horizontal;
            });
        var way = (int)t.Way;
        if (Choice(T("Direction", "Dirección"), "way", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, T("Automatic", "Automática"), T("From the first letter: Arabic and Hebrew go from right to left.", "Por la primera letra: el árabe y el hebreo van de derecha a izquierda.")),
                (FontAwesomeIcon.LongArrowAltRight, string.Empty, T("From left to right", "De izquierda a derecha")),
                (FontAwesomeIcon.LongArrowAltLeft, string.Empty, T("From right to left", "De derecha a izquierda")),
            }, ref way))
            Write(l, x => x with { Way = (TextWay)way });
        var own = t.Leading > 0;
        TextCheck(l, T("Line spacing by hand", "Interlineado a mano"), own, (x, v) => x with { Leading = v ? 1.2f : 0 }, T("Off: what the font says.", "Desactivado: lo que diga la fuente."));
        if (own)
            TextSlider(l, T("Line spacing", "Interlineado"), t.Leading, 0.3f, 3f, "%.2f", (x, v) => x with { Leading = MathF.Max(v, 0.05f) });
        TextCheck(l, T("Break long lines", "Partir líneas largas"), t.WrapAt > 0, (x, v) => x with { WrapAt = v ? 12 : 0 }, T("Off: lines end only where you press Enter.", "Desactivado: las líneas acaban solo donde pulsas Intro."));
        if (t.WrapAt > 0)
            TextSlider(l, T("Longest line", "Línea más larga"), t.WrapAt, 1f, 60f, "%.0f", (x, v) => x with { WrapAt = MathF.Max(v, 1) }, T("In sizes of the letters.", "En tamaños de letra."));
    }

    private void DrawWarp(Layer l)
    {
        var t = l.Text!;
        var names = new[]
        {
            T("None", "Ninguna"), T("Arc", "Arco"), T("Arc below", "Arco inferior"), T("Arc above", "Arco superior"), T("Arch", "Arqueado"), T("Bulge", "Abombado"), T("Shell below", "Concha inferior"), T("Shell above", "Concha superior"),
            T("Flag", "Bandera"), T("Wave", "Onda"), T("Fish", "Pez"), T("Rise", "Ascenso"), T("Fisheye", "Ojo de pez"), T("Inflate", "Inflado"), T("Squeeze", "Apretado"), T("Twist", "Remolino"), T("Circle", "Círculo"),
        };
        TextCombo(l, T("Shape", "Forma"), (int)t.Warp, names, (x, v) => x with { Warp = (TextWarp)v, RigidLetters = v == (int)TextWarp.Circle || x.RigidLetters && v != 0 });
        if (t.Warp == TextWarp.None)
            return;
        TextSlider(l, t.Warp == TextWarp.Circle ? T("How closed", "Cuánto se cierra") : T("Bend", "Curvatura"), t.WarpBend, -1f, 1f, "%.2f", (x, v) => x with { WarpBend = v }, T("Below 0 it bends the other way.", "Por debajo de 0 se curva hacia el otro lado."));
        TextSlider(l, T("Lean across", "Distorsión horizontal"), t.WarpAcross, -1f, 1f, "%.2f", (x, v) => x with { WarpAcross = v }, T("One end larger than the other, as seen from a side.", "Un extremo mayor que el otro, como visto de lado."));
        TextSlider(l, T("Lean down", "Distorsión vertical"), t.WarpDown, -1f, 1f, "%.2f", (x, v) => x with { WarpDown = v }, T("The top or the bottom larger, as seen from below or above.", "La parte de arriba o la de abajo mayor, como visto desde abajo o desde arriba."));
        TextCheck(l, T("Letters keep their shape", "Las letras conservan su forma"), t.RigidLetters, (x, v) => x with { RigidLetters = v }, T("Letters are moved and turned, but not deformed.", "Las letras se mueven y giran, pero no se deforman."));
    }

    private void DrawQuality(Layer l)
    {
        var t = l.Text!;
        var detail = (int)t.Detail;
        if (Choice(T("Drawn at", "Dibujado a"), "detail", new (FontAwesomeIcon?, string, string?)[]
            {
                (null, "1024", T("For small texts.", "Para textos pequeños.")), (null, "2048", T("Sharp at almost any size.", "Nítido a casi cualquier tamaño.")),
                (null, "4096", T("For texts that take up a whole back. It takes longer to draw.", "Para textos que ocupan toda la espalda. Tarda más en dibujarse.")),
            }, ref detail))
            Write(l, x => x with { Detail = (TextDetail)detail });
        TextCombo(l, T("Edges", "Bordes"), (int)t.Edge, new[] { T("Smooth", "Suaves"), T("Crisp", "Nítidos"), T("Strong", "Fuertes"), T("Hard, without smoothing", "Duros, sin suavizar") }, (x, v) => x with { Edge = (TextEdge)v });
        if (l.Image is { } img)
            Ui.Hint(TF("Picture of {0}×{1} pixels. How sharp it is on the skin also depends on the texture size in Settings.", "Imagen de {0}×{1} píxeles. Su nitidez en la piel también depende del tamaño de textura en Ajustes.", img.Width, img.Height));
        if (Cfg.LivePreview && Cfg.PreviewDivisor > 1)
        {
            Ui.Hint(T("On your character the live preview is smaller than the saved mod, so small letters look softer.", "En tu personaje, la vista previa es más pequeña que el mod guardado, y las letras pequeñas se ven más borrosas."));
            if (Ui.Button(FontAwesomeIcon.Eye, T("Preview at full size", "Vista previa a tamaño completo"), tooltip: T("As sharp as the saved mod, the slowest to update.", "Tan nítida como el mod guardado; la más lenta en actualizarse.")))
            {
                Cfg.PreviewDivisor = 1;
                plugin.SaveConfig();
                Ws.Painter.MarkDirty();
            }
        }
        using (ImRaii.Disabled(l.Image == null || Ws.Texts.Waits(l)))
            if (Ui.Button(FontAwesomeIcon.Image, T("Turn into a picture", "Convertir en imagen"), tooltip: FixTextTip))
                FixText(l);
    }
}
