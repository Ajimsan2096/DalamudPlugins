using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The text brush maker: write a word or a few lines, pick a font from the computer (or a font file) and a look
/// (tattoo, or one of the scars), and the text becomes a picture brush in the "Text" pack. One click stamps the
/// whole text; the brush size sets how big it is and the angle turns it.
/// </summary>
internal sealed partial class MainWindow
{
    private const string TextBrushPopup = "##textBrush";
    private List<FontEntry>? fonts;
    private Task<List<FontEntry>>? fontScan;
    private string fontFilter = string.Empty;
    private IDalamudTextureWrap? textPreview;
    private (int W, int H) textPreviewSize;
    private string textPreviewKey = string.Empty;
    private Task<(byte[] Alpha, int W, int H)?>? textRender;
    private string textRenderKey = string.Empty;
    private string? textNotice;
    private readonly Dictionary<string, TtfFont?> fontCache = new();

    private static readonly (TextLook Look, string En, string Es, string TipEn, string TipEs)[] TextLooks =
    {
        (TextLook.Tattoo, "Tattoo", "Tatuaje", "Solid letters, as inked.", "Letras sólidas, como tinta."),
        (TextLook.RaisedScar, "Raised scar", "Cicatriz en relieve", "The letters with a soft swollen rim around them.", "Las letras con un borde hinchado y suave alrededor."),
        (TextLook.HealedScar, "Healed scar", "Cicatriz curada", "Soft and uneven, like an old scar that has faded.", "Suave e irregular, como una cicatriz antigua que se ha apagado."),
        (TextLook.FreshScar, "Fresh scar", "Cicatriz reciente", "Thicker, with a strong rim: a recent scar.", "Más gruesa y con un borde marcado: una cicatriz reciente."),
        (TextLook.OutlineScar, "Outline scar", "Cicatriz de contorno", "Only the edges of the letters, as a thin raised line. Best with bold fonts.",
         "Solo los bordes de las letras, como una línea fina en relieve. Mejor con fuentes gruesas."),
    };

    private static IEnumerable<string> FontPlaces(IEnumerable<string> extra)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (system.Length > 0)
            yield return system;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0)
            yield return Path.Combine(local, "Microsoft", "Windows", "Fonts");
        foreach (var e in extra)
            yield return e;
    }

    private void TextBrushButton()
    {
        if (Ui.Button(FontAwesomeIcon.Font, T("Text brush…", "Pincel de texto…")))
            ImGui.OpenPopup(TextBrushPopup);
        Tooltip(T("Write a name, a date or a word and make it a brush: as a tattoo or as a scar. One click puts the whole text down.",
                  "Escribe un nombre, una fecha o una palabra y conviértelo en pincel: como tatuaje o como cicatriz. Un clic pone todo el texto."));
        DrawTextBrushPopup();
    }

    private TtfFont? FontFor(string path, int index)
    {
        var key = path + "|" + index;
        if (fontCache.TryGetValue(key, out var f))
            return f;
        try
        {
            f = File.Exists(path) ? TtfFont.Load(File.ReadAllBytes(path), index) : null;
        }
        catch
        {
            f = null;
        }
        fontCache[key] = f;
        return f;
    }

    private void DrawTextBrushPopup()
    {
        ImGui.SetNextWindowSizeConstraints(Ui.S(560, 300), Ui.S(900, 900));
        using var popup = ImRaii.Popup(TextBrushPopup);
        if (!popup)
            return;
        if (fonts == null && fontScan == null)
            fontScan = Task.Run(() => FontCatalog.Scan(FontPlaces(Cfg.TextFontFiles)));
        if (fontScan is { IsCompleted: true })
        {
            fonts = fontScan.Status == TaskStatus.RanToCompletion ? fontScan.Result : new List<FontEntry>();
            fontScan = null;
            if (Cfg.TextBrushFont.Length == 0 && fonts.Count > 0)
            {
                var pick = fonts.FirstOrDefault(f => f.Name.StartsWith("Arial", StringComparison.OrdinalIgnoreCase)) ?? fonts[0];
                Cfg.TextBrushFont = pick.Path;
                Cfg.TextBrushFontIndex = pick.Index;
            }
        }

        var w = S(360);
        ImGui.TextUnformatted(T("Text", "Texto"));
        var text = Cfg.TextBrushText;
        if (ImGui.InputTextMultiline("##text", ref text, 400, new Vector2(w, S(64))))
            Cfg.TextBrushText = text;
        Tooltip(T("One or more lines (Enter starts a new line). Letters, numbers, accents and symbols the font has.",
                  "Una o varias líneas (Intro empieza una nueva). Letras, números, acentos y los símbolos que tenga la fuente."));

        // ---- font
        ImGui.TextUnformatted(T("Font", "Fuente"));
        var current = fonts?.FirstOrDefault(f => f.Path == Cfg.TextBrushFont && f.Index == Cfg.TextBrushFontIndex);
        var label = current?.Name ?? (Cfg.TextBrushFont.Length > 0 ? Path.GetFileNameWithoutExtension(Cfg.TextBrushFont) : T("(none)", "(ninguna)"));
        ImGui.SetNextItemWidth(w);
        using (var combo = ImRaii.Combo("##font", fonts == null ? T("Looking for fonts…", "Buscando fuentes…") : label, ImGuiComboFlags.HeightLarge))
        {
            var list = fonts;
            if (combo.Success && list != null)
            {
                ImGui.SetNextItemWidth(-1);
                if (ImGui.IsWindowAppearing())
                    ImGui.SetKeyboardFocusHere();
                ImGui.InputTextWithHint("##fontFilter", T("Find a font", "Buscar una fuente"), ref fontFilter, 64);
                foreach (var f in list.Where(f => fontFilter.Length == 0 || f.Name.Contains(fontFilter, StringComparison.OrdinalIgnoreCase)))
                    if (ImGui.Selectable(f.Name + "##" + f.Path + f.Index, f.Path == Cfg.TextBrushFont && f.Index == Cfg.TextBrushFontIndex))
                    {
                        Cfg.TextBrushFont = f.Path;
                        Cfg.TextBrushFontIndex = f.Index;
                        plugin.SaveConfig();
                    }
            }
        }
        Tooltip(T("The fonts installed on your computer (TrueType). Gothic, script or handwriting fonts make good tattoos and scars.",
                  "Las fuentes instaladas en tu ordenador (TrueType). Las góticas, caligráficas o manuscritas quedan bien como tatuaje o cicatriz."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.FileImport, T("Font file…", "Archivo de fuente…")))
            fileDialog.OpenFileDialog(T("Choose a font", "Elegir una fuente"), T("Fonts", "Fuentes") + "{.ttf,.ttc,.otf}", (ok, files) =>
            {
                if (!ok || files.Count == 0)
                    return;
                var added = FontCatalog.Read(files[0]);
                if (added.Count == 0)
                {
                    textNotice = T("That font can't be used: only TrueType outlines are read (most .ttf files; some .otf files use another kind).",
                                   "Esa fuente no se puede usar: solo se leen contornos TrueType (la mayoría de .ttf; algunos .otf usan otro tipo).");
                    return;
                }
                if (!Cfg.TextFontFiles.Contains(files[0]))
                    Cfg.TextFontFiles.Add(files[0]);
                Cfg.TextBrushFont = added[0].Path;
                Cfg.TextBrushFontIndex = added[0].Index;
                fonts = (fonts ?? new()).Concat(added).GroupBy(f => f.Name).Select(g => g.First()).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                textNotice = null;
                plugin.SaveConfig();
            }, 1, StartFolder, true);
        Tooltip(T("Use a font file you downloaded (.ttf), without installing it.", "Usa un archivo de fuente que hayas descargado (.ttf), sin instalarlo."));

        // ---- look
        ImGui.TextUnformatted(T("Look", "Aspecto"));
        var looks = TextLooks.Select(l => ((FontAwesomeIcon?)null, T(l.En, l.Es), (string?)T(l.TipEn, l.TipEs))).ToArray();
        var sel = Array.FindIndex(TextLooks, l => l.Look == Cfg.TextBrushLook);
        if (sel < 0)
            sel = 1;
        if (Ui.Segmented("textLook", looks, ref sel, true))
        {
            Cfg.TextBrushLook = TextLooks[sel].Look;
            plugin.SaveConfig();
        }

        void Slider(string name, string help, float value, float min, float max, string format, Action<float> set)
        {
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat(name, ref value, min, max, format))
                set(value);
            if (ImGui.IsItemDeactivatedAfterEdit())
                plugin.SaveConfig();
            Tooltip(help);
        }
        Slider(T("Thickness", "Grosor"), T("Thinner or thicker lines than the font draws.", "Líneas más finas o más gruesas que las de la fuente."),
               Cfg.TextBrushWeight, -1f, 1f, "%.2f", v => Cfg.TextBrushWeight = v);
        Slider(T("Letter spacing", "Espacio entre letras"), T("More or less room between the letters.", "Más o menos espacio entre las letras."),
               Cfg.TextBrushTracking, -0.2f, 1f, "%.2f", v => Cfg.TextBrushTracking = v);
        Slider(T("Curve", "Curva"), T("Bends the text along an arc: up like a rainbow, or down like a smile.", "Curva el texto en un arco: hacia arriba como un arcoíris o hacia abajo como una sonrisa."),
               Cfg.TextBrushArc, -1f, 1f, "%.2f", v => Cfg.TextBrushArc = v);
        var hand = Cfg.TextBrushHandCut;
        if (ImGui.Checkbox(T("Hand cut", "Hecho a mano"), ref hand))
        {
            Cfg.TextBrushHandCut = hand;
            plugin.SaveConfig();
        }
        Tooltip(T("Each letter a little turned, raised or smaller, as if done by hand.", "Cada letra un poco girada, subida o más pequeña, como hecha a mano."));

        // ---- preview
        var font = Cfg.TextBrushFont.Length > 0 ? FontFor(Cfg.TextBrushFont, Cfg.TextBrushFontIndex) : null;
        var options = new TextBrushOptions(Cfg.TextBrushText, Cfg.TextBrushLook, Cfg.TextBrushTracking, 1f, Cfg.TextBrushWeight, Cfg.TextBrushHandCut, Cfg.TextBrushArc, 7);
        var key = $"{Cfg.TextBrushFont}|{Cfg.TextBrushFontIndex}|{options}";
        if (font != null && Cfg.TextBrushText.Trim().Length > 0 && key != textRenderKey && textRender == null)
        {
            textRenderKey = key;
            textRender = Task.Run(() => TextBrush.Render(font, options));
        }
        if (textRender is { IsCompleted: true })
        {
            var done = textRender.Status == TaskStatus.RanToCompletion ? textRender.Result : null;
            textRender = null;
            textPreview?.Dispose();
            textPreview = null;
            if (done is { } pic)
            {
                var px = new byte[pic.W * pic.H * 4];
                for (var i = 0; i < pic.Alpha.Length; i++)
                {
                    px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = 255;
                    px[i * 4 + 3] = pic.Alpha[i];
                }
                textPreview = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(pic.W, pic.H), px, "SkinStudio text brush");
                textPreviewSize = (pic.W, pic.H);
                textPreviewKey = textRenderKey;
            }
        }
        var boxW = Math.Max(w, ImGui.GetContentRegionAvail().X);
        var boxH = S(140);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(boxW, boxH), ImGui.GetColorU32(new Vector4(0.55f, 0.42f, 0.38f, 1f)), S(4));
        if (textPreview != null && Cfg.TextBrushText.Trim().Length > 0)
        {
            var k = MathF.Min((boxW - S(12)) / textPreviewSize.W, (boxH - S(12)) / textPreviewSize.H);
            var size = new Vector2(textPreviewSize.W, textPreviewSize.H) * k;
            var at = pos + (new Vector2(boxW, boxH) - size) / 2;
            var tint = Cfg.TextBrushLook == TextLook.Tattoo ? new Vector4(0.12f, 0.1f, 0.12f, 1f) : new Vector4(0.96f, 0.86f, 0.84f, 1f);
            dl.AddImage(textPreview.Handle, at, at + size, Vector2.Zero, Vector2.One, ImGui.GetColorU32(tint));
        }
        else
            Ui.OverlayText(dl, pos + new Vector2(S(10), S(10)),
                           font == null ? T("Pick a font.", "Elige una fuente.") : T("Write something.", "Escribe algo."));
        ImGui.Dummy(new Vector2(boxW, boxH));
        Tooltip(T("How it will look, on skin (the brush paints in the colour you choose).", "Cómo quedará, sobre la piel (el pincel pinta en el color que elijas)."));

        using (ImRaii.Disabled(font == null || Cfg.TextBrushText.Trim().Length == 0))
            if (Ui.Button(FontAwesomeIcon.Magic, T("Make the brush", "Crear el pincel"), true))
            {
                var tip = font == null ? null : TextBrush.Make(font, options);
                if (tip == null)
                    textNotice = T("Nothing to draw: the font has none of these letters.", "Nada que dibujar: la fuente no tiene ninguna de estas letras.");
                else
                {
                    tip.Pack = T("Text", "Texto");
                    tip.Source = (current?.Name ?? Path.GetFileNameWithoutExtension(Cfg.TextBrushFont)) + " · " + T(TextLooks[sel].En, TextLooks[sel].Es);
                    Ws.Brushes.Add(tip);
                    Cfg.BrushTip = BrushTip.Image;
                    Cfg.BrushStampId = tip.Id;
                    brushPack = tip.Pack;
                    plugin.SaveConfig();
                    textNotice = null;
                    ImGui.CloseCurrentPopup();
                }
            }
        Tooltip(T("Adds it to your brushes (pack \"Text\") and picks it. Click once on the skin to put the text there; the brush size sets how big it is.",
                  "Lo añade a tus pinceles (paquete \"Texto\") y lo elige. Haz un clic en la piel para poner el texto; el tamaño del pincel decide lo grande que es."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.Times, T("Close", "Cerrar")))
            ImGui.CloseCurrentPopup();
        if (textNotice != null)
            Ui.Status(textNotice, StatusKind.Warning, true);
        if (fonts is { Count: 0 })
            Ui.Hint(T("No TrueType fonts were found on this computer: choose a font file.", "No se encontraron fuentes TrueType en este ordenador: elige un archivo de fuente."));
    }

    private void DisposeTextBrush()
    {
        textPreview?.Dispose();
        textPreview = null;
    }
}
