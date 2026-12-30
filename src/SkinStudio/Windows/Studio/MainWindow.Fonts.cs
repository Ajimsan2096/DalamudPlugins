using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>What a text is chosen from: fonts, looks and symbols.</summary>
internal sealed partial class MainWindow
{
    private enum FontShelf { All, Favourites, Recent, Online, Mine, Installed }

    private const int MaxRecentFonts = 24, FontSampleHeight = 64, FontsAhead = 8;

    private int fontShelf, fontSays;
    private string fontFilter = string.Empty, fontCategory = string.Empty, fontScript = string.Empty;
    private string? fontNotice;
    private bool fontNoticeBad, fontImporting;
    private long? downloadedFonts;
    private (object Key, List<FontFamilyInfo> Shown)? fontsShown;
    private (string What, long Until)? textArmed;
    private int fontsSeen = -1;
    private (string Id, long Since) fontPointed = (string.Empty, 0);

    private Layer? SelectedText => Ed.Selected is { Text: not null } l ? l : null;

    // ---------------------------------------------------------------- fonts

    /// <summary>A text written in a font, over what is behind. Meanwhile, the name of the font as it was drawn beforehand.</summary>
    private void FontSample(ImDrawListPtr dl, FontChoice font, string says, Vector2 at, Vector2 room, uint colour)
    {
        var wrap = FontPicture(font, says, out var done);
        var em = (float)FontSampleHeight;
        if (wrap == null && FontName(font) is { } name)
            (wrap, em, colour) = (name, FontSamples.PerEm, says == font.Family ? colour : ImGui.GetColorU32(Muted));
        if (wrap != null)
        {
            // Of the size of the letters, and smaller only when it doesn't fit.
            var fit = MathF.Min(room.Y / MathF.Max(wrap.Height, em * 1.1f), room.X / wrap.Width);
            var size = new Vector2(wrap.Width, wrap.Height) * fit;
            var from = at + new Vector2(0, (room.Y - size.Y) / 2);
            dl.AddImage(wrap.Handle, from, from + size, Vector2.Zero, Vector2.One, colour);
            return;
        }
        dl.AddText(at + new Vector2(0, (room.Y - ImGui.GetTextLineHeight()) / 2), done ? colour : ImGui.GetColorU32(Muted), Fit(font.Family, room.X));
    }

    /// <summary>What a font looks like saying something, or null while there is no picture. Asking for it beforehand makes it be there in time.</summary>
    private IDalamudTextureWrap? FontPicture(FontChoice font, string says, out bool done)
    {
        if (fontsSeen != Ws.Fonts.Revision)
        {
            fontsSeen = Ws.Fonts.Revision;
            textThumbs.Retry();
        }
        var fonts = Ws.Fonts;
        done = false;
        // Its name was drawn beforehand, so the font itself isn't needed for the list.
        if (font.Source == FontSource.Online && says == font.Family && !font.Italic && (fonts.Samples.Coming || fonts.Samples.Has(font.Id)) &&
            (Ws.Fonts.Find(font) is not { } family || ChoiceOf(family).Weight == font.Weight))
            return FontName(font);
        var style = new TextStyle { Text = says, Font = font, Align = TextAlign.Left };
        return textThumbs.Get($"font|{font.Source}|{font.Id}|{font.Weight}|{font.Italic}|{says}", async ct =>
        {
            var ready = await fonts.Open(style, ct).ConfigureAwait(false);
            return TextDrawing.Draw(ready.Style, ready.Fonts, 1024, true, ct, FontSampleHeight)?.Image;
        }, out done);
    }

    private IDalamudTextureWrap? FontName(FontChoice font)
    {
        var samples = Ws.Fonts.Samples;
        return font.Source == FontSource.Online && samples.Has(font.Id) ? fontNames.Get(font.Id, _ => Task.FromResult(samples.Get(font.Id)), out _) : null;
    }

    private static FontChoice ChoiceOf(FontFamilyInfo f, FontChoice? like = null) => new()
    {
        Source = f.Source,
        Id = f.Id,
        Family = f.Family,
        Weight = f.Weights.Count == 0 ? 400 : f.Weights.OrderBy(w => Math.Abs(w - (like?.Weight ?? 400))).First(),
        Italic = like?.Italic == true && f.HasItalic,
    };

    private static bool SameFont(FontChoice a, FontChoice b) => a.Source == b.Source && a.Id == b.Id;

    private void UseFont(Layer l, FontFamilyInfo f)
    {
        var choice = ChoiceOf(f, l.Text!.Font);
        Write(l, t => t with { Font = choice });
        Cfg.RecentFonts.RemoveAll(r => SameFont(r, choice));
        Cfg.RecentFonts.Insert(0, choice);
        if (Cfg.RecentFonts.Count > MaxRecentFonts)
            Cfg.RecentFonts.RemoveRange(MaxRecentFonts, Cfg.RecentFonts.Count - MaxRecentFonts);
        plugin.SaveConfig();
    }

    private void StepFont(Layer l, int by)
    {
        Ws.Fonts.Prepare();
        var shown = ShownFonts();
        if (shown.Count == 0)
            return;
        var at = shown.FindIndex(f => f.Source == l.Text!.Font.Source && f.Id == l.Text.Font.Id);
        // The recent ones would change places while going through them.
        FontFamilyInfo Far(int steps) => shown[((at + steps) % shown.Count + shown.Count) % shown.Count];
        UseFont(l, at < 0 ? shown[0] : Far(by));
        for (var i = 2; i <= 4 && at >= 0; i++)
            Ws.Fonts.Warm(l.Text! with { Font = ChoiceOf(Far(by * i), l.Text!.Font) });
    }

    private List<FontFamilyInfo> ShownFonts()
    {
        var fonts = Ws.Fonts;
        var shelf = (FontShelf)fontShelf;
        var key = (fonts.Revision, shelf, fontFilter, fontCategory, fontScript, shelf == FontShelf.Favourites ? Cfg.FavouriteFonts.Count : 0,
                   shelf == FontShelf.Recent && panels.Contains(Panel.Fonts) ? Cfg.RecentFonts.Count : 0);
        if (fontsShown is { } last && last.Key.Equals(key))
            return last.Shown;
        IEnumerable<FontFamilyInfo> from = shelf switch
        {
            FontShelf.Online => fonts.Online,
            FontShelf.Mine => fonts.Mine,
            FontShelf.Installed => fonts.Installed,
            FontShelf.Favourites => Cfg.FavouriteFonts.Select(Known),
            FontShelf.Recent => Cfg.RecentFonts.Select(Known),
            _ => fonts.Mine.Concat(fonts.Online).Concat(fonts.Installed).OrderBy(f => f.Family, StringComparer.CurrentCultureIgnoreCase),
        };
        var words = fontFilter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = from.Where(f => words.All(w => f.Family.Contains(w, StringComparison.CurrentCultureIgnoreCase)) && (fontCategory.Length == 0 || f.Category == fontCategory) &&
                                    (fontScript.Length == 0 || f.Scripts.Contains(fontScript))).ToList();
        fontsShown = (key, shown);
        return shown;
    }

    private FontFamilyInfo Known(FontChoice c) =>
        Ws.Fonts.Find(c) ?? new FontFamilyInfo { Source = c.Source, Id = c.Id, Family = c.Family, Weights = new[] { c.Weight }, HasItalic = c.Italic };

    private static string CategoryName(string category) => category switch
    {
        "handwriting" => T("Handwriting", "Manuscrita"),
        "display" => T("Decorative", "Decorativa"),
        "serif" => T("Serif", "Con remates"),
        "sans-serif" => T("Sans serif", "Sin remates"),
        "monospace" => T("Fixed width", "Ancho fijo"),
        "icons" => T("Icons", "Iconos"),
        _ => T("Other", "Otra"),
    };

    private static string ScriptName(string script) => script switch
    {
        "latin" => T("Latin", "Latino"),
        "latin-ext" => T("Latin, more languages", "Latino, más idiomas"),
        "vietnamese" => T("Vietnamese", "Vietnamita"),
        "greek" => T("Greek", "Griego"),
        "cyrillic" => T("Cyrillic", "Cirílico"),
        "japanese" => T("Japanese", "Japonés"),
        "korean" => T("Korean", "Coreano"),
        "chinese-simplified" => T("Chinese (simplified)", "Chino (simplificado)"),
        "chinese-traditional" => T("Chinese (traditional)", "Chino (tradicional)"),
        "chinese-hongkong" => T("Chinese (Hong Kong)", "Chino (Hong Kong)"),
        "arabic" => T("Arabic", "Árabe"),
        "hebrew" => T("Hebrew", "Hebreo"),
        "thai" => T("Thai", "Tailandés"),
        "devanagari" => T("Hindi (Devanagari)", "Hindi (devanagari)"),
        "runic" => T("Runes", "Runas"),
        "symbols" => T("Symbols", "Símbolos"),
        "math" => T("Maths", "Matemáticas"),
        "egyptian-hieroglyphs" => T("Egyptian hieroglyphs", "Jeroglíficos egipcios"),
        "emoji" => "Emoji",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(script.Replace('-', ' ')),
    };

    /// <summary>What a font says of itself when it is looked for by a script: its name would be written in another font.</summary>
    private static string? SampleOf(string script) => script switch
    {
        "greek" or "greek-ext" => "Ψυχή και σώμα",
        "cyrillic" or "cyrillic-ext" => "Вечная любовь",
        "vietnamese" => "Tình yêu vĩnh cửu",
        "japanese" => "永遠の愛 さくら",
        "korean" => "영원한 사랑",
        "chinese-simplified" => "龙凤爱运永远",
        "chinese-traditional" or "chinese-hongkong" => "龍鳳愛運永遠",
        "arabic" => "الحب الأبدي",
        "hebrew" => "אהבה נצחית",
        "thai" => "รักนิรันดร์",
        "devanagari" => "अनन्त प्रेम",
        "bengali" => "অনন্ত প্রেম",
        "tamil" => "நித்திய காதல்",
        "telugu" => "శాశ్వత ప్రేమ",
        "gujarati" => "શાશ્વત પ્રેમ",
        "gurmukhi" => "ਸਦੀਵੀ ਪਿਆਰ",
        "kannada" => "ಶಾಶ್ವತ ಪ್ರೀತಿ",
        "malayalam" => "നിത്യ പ്രണയം",
        "sinhala" => "සදාකාලික ආදරය",
        "khmer" => "ស្នេហាអស់កល្ប",
        "lao" => "ຮັກຕະຫຼອດໄປ",
        "myanmar" => "ထာဝရအချစ်",
        "georgian" => "მარადიული სიყვარული",
        "armenian" => "Հավերժական սեր",
        "ethiopic" => "ዘላለማዊ ፍቅር",
        "tibetan" => "རྟག་པའི་བརྩེ་བ",
        "runic" => "ᚠᚢᚦᚨᚱᚲᚷᚹᚺ",
        "egyptian-hieroglyphs" => "𓂀𓃭𓆣𓋹𓅓𓁹",
        "emoji" => "🔥🌸💀🐉",
        "symbols" or "symbols2" => "★☽✠♠⚔☯",
        "math" => "∞∑√∂≠∆",
        "icons" => null,
        _ => null,
    };

    private void AllowFonts(bool on)
    {
        Cfg.DownloadFonts = on;
        plugin.SaveConfig();
        if (!on)
            return;
        _ = Ws.Fonts.Retry();
        textThumbs.Retry();
        foreach (var l in Layers.Where(l => l.Text != null && Ws.Texts.Of(l) is { NotAllowed: true } or { Offline: true }))
            Ws.Texts.Retry(l);
    }

    private void DownloadFontsOption()
    {
        var on = Cfg.DownloadFonts;
        if (ImGui.Checkbox(T("Download fonts for text layers", "Descargar fuentes para las capas de texto"), ref on))
            AllowFonts(on);
        Tooltip(T("Free fonts from Fontsource, one by one as they are shown or used. Only the name of the font is sent, never what you write. Off: only your own fonts and those of this computer.",
                  "Fuentes libres de Fontsource, una a una según se muestran o se usan. Solo se envía el nombre de la fuente, nunca lo que escribes. Desactivado: solo tus fuentes y las de este ordenador."));
    }

    private void MeasureDownloads()
    {
        downloadedFonts = null;
        var library = Ws.Fonts.Library;
        Task.Run(library.Size).ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() => downloadedFonts = t.Result), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    /// <summary>A button that asks to be pressed twice for what can't be undone.</summary>
    private bool PressTwice(string what, FontAwesomeIcon icon, string label, string confirm, string tip)
    {
        var armed = textArmed is { } a && a.What == what && a.Until > Environment.TickCount64;
        if (!Ui.Button(icon, armed ? confirm : label, tint: armed ? Ui.Danger : null, tooltip: tip))
            return false;
        textArmed = armed ? null : (what, Environment.TickCount64 + 4000);
        return armed;
    }

    private void DrawFontLibrary()
    {
        var fonts = Ws.Fonts;
        var layer = SelectedText;
        ImGui.SetNextItemWidth(S(200));
        ImGui.InputTextWithHint("##fontFilter", T("Find a font", "Buscar una fuente"), ref fontFilter, 64);
        ImGui.SameLine();
        FontFilter("##category", T("Any type", "Cualquier tipo"), new[] { "handwriting", "display", "serif", "sans-serif", "monospace", "other" }, CategoryName, ref fontCategory, S(150));
        ImGui.SameLine();
        FontFilter("##script", T("Any writing", "Cualquier escritura"), FontScripts(), ScriptName, ref fontScript, S(190));
        Tooltip(T("Only fonts made for that writing. Any font can write all of them: what it lacks is taken from another.",
                  "Solo fuentes hechas para esa escritura. Cualquier fuente puede escribirlas todas: lo que le falta se toma de otra."));

        Ui.Segmented("shelf", new (FontAwesomeIcon?, string, string?)[]
        {
            (null, T("All", "Todas"), null),
            (FontAwesomeIcon.Star, T("Favourites", "Favoritas"), T("The ones you mark with the star.", "Las que marcas con la estrella.")),
            (FontAwesomeIcon.History, T("Recent", "Recientes"), T("The last ones you used.", "Las últimas que usaste.")),
            (FontAwesomeIcon.CloudDownloadAlt, T("Online", "En línea"), T("Free fonts from Fontsource, downloaded when they are used.", "Fuentes libres de Fontsource, que se descargan al usarlas.")),
            (FontAwesomeIcon.User, T("Mine", "Mías"), T("The ones you imported.", "Las que has importado.")),
            (FontAwesomeIcon.Desktop, T("This computer", "Este ordenador"), T("The ones installed on this computer.", "Las instaladas en este ordenador.")),
        }, ref fontShelf);
        ImGui.Dummy(Ui.S(0, 1));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, T("Samples show", "Las muestras dicen"));
        ImGui.SameLine();
        Ui.Segmented("says", new (FontAwesomeIcon?, string, string?)[]
        {
            (null, T("Name", "Nombre"), T("The name of the font", "El nombre de la fuente")),
            (null, T("My text", "Mi texto"), T("What the selected text says", "Lo que dice el texto seleccionado")),
            (null, "Abc 123", null),
        }, ref fontSays, quiet: true);
        if (fonts.Listing)
        {
            ImGui.SameLine();
            Ui.Status(T("Reading the lists…", "Leyendo las listas…"), StatusKind.Busy);
        }

        if (fontNotice != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, fontNoticeBad ? Ui.Warning : Ui.Muted))
                ImGui.TextWrapped(fontNotice);
            if (ImGui.IsItemClicked())
                fontNotice = null;
            Tooltip(T("Click to hide.", "Clic para ocultar."));
        }
        if (!Cfg.DownloadFonts)
            Ui.Callout(FontAwesomeIcon.InfoCircle, Ui.Warning, null, () =>
            {
                ImGui.TextWrapped(T("Downloading fonts is off: online fonts work only if they were used before.", "La descarga de fuentes está desactivada: las fuentes en línea solo funcionan si ya se usaron antes."));
                if (ImGui.SmallButton(T("Allow downloads", "Permitir descargas")))
                    AllowFonts(true);
            });
        else if (fonts.ListFailed && !fonts.Listing)
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, null, () =>
            {
                ImGui.TextWrapped(T("The list of online fonts could not be downloaded.", "No se pudo descargar la lista de fuentes en línea."));
                if (ImGui.SmallButton(T("Try again", "Reintentar")))
                    _ = fonts.Retry();
            });

        var footer = ImGui.GetFrameHeightWithSpacing() + S(4);
        using (var list = ImRaii.Child("##fonts", new Vector2(0, Math.Max(S(120), ImGui.GetContentRegionAvail().Y - footer)), true))
            if (list)
                DrawFontList(layer);
        DrawFontFooter(layer);
    }

    private (int Revision, string[] Scripts)? fontScripts;

    private string[] FontScripts()
    {
        if (fontScripts is { } known && known.Revision == Ws.Fonts.Revision)
            return known.Scripts;
        // The most common first: fonts for them are what is looked for most.
        var all = Ws.Fonts.Online.SelectMany(f => f.Scripts).Where(s => s is not ("extra" or "symbols2" or "tamil-supplement" or "kana-extended" or "cyrillic-ext" or "greek-ext" or "icons"))
                    .GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToArray();
        fontScripts = (Ws.Fonts.Revision, all);
        return all;
    }

    private static void FontFilter(string id, string any, string[] options, Func<string, string> name, ref string chosen, float width)
    {
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo(id, chosen.Length == 0 ? any : name(chosen), ImGuiComboFlags.HeightLarge);
        if (!combo)
            return;
        if (ImGui.Selectable(any, chosen.Length == 0))
            chosen = string.Empty;
        foreach (var o in options)
            if (ImGui.Selectable(name(o) + "##" + o, chosen == o))
                chosen = o;
    }

    private void DrawFontList(Layer? layer)
    {
        var shown = ShownFonts();
        if (shown.Count == 0)
        {
            Ui.Hint((FontShelf)fontShelf switch
            {
                _ when Ws.Fonts.Listing => T("Reading the lists…", "Leyendo las listas…"),
                FontShelf.Mine when Ws.Fonts.Mine.Count == 0 => T("Import fonts you have downloaded, from DaFont for example: they will be here.", "Importa fuentes que hayas descargado, de DaFont por ejemplo: estarán aquí."),
                FontShelf.Favourites when Cfg.FavouriteFonts.Count == 0 => T("Mark a font with its star to keep it here.", "Marca una fuente con su estrella para tenerla aquí."),
                FontShelf.Recent when Cfg.RecentFonts.Count == 0 => T("The fonts you use will be here.", "Aquí estarán las fuentes que uses."),
                _ => T("No font is like that.", "Ninguna fuente es así."),
            });
            return;
        }
        var row = S(46);
        var top = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var scroll = ImGui.GetScrollY();
        var first = Math.Clamp((int)(scroll / row), 0, shown.Count - 1);
        var last = Math.Min(shown.Count - 1, first + (int)(ImGui.GetWindowSize().Y / row) + 1);
        var mine = layer != null && textFresh != layer.Id ? string.Join(' ', layer.Text!.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : string.Empty;
        if (mine.Length > 40)
            mine = mine[..(char.IsHighSurrogate(mine[39]) ? 39 : 40)];
        var dl = ImGui.GetWindowDrawList();
        var starW = Ui.IconButtonWidth(FontAwesomeIcon.Star);
        var infoW = MathF.Min(S(190), width * 0.32f);
        string Says(FontFamilyInfo f) => fontSays switch { 1 when mine.Length > 0 => mine, 2 => "Abc 123", _ => SampleOf(fontScript) ?? f.Family };
        for (var i = first; i <= last; i++)
        {
            var f = shown[i];
            var choice = ChoiceOf(f);
            using var id = ImRaii.PushId(i);
            var pos = top + new Vector2(0, i * row);
            ImGui.SetCursorScreenPos(pos);
            var on = layer != null && SameFont(layer.Text!.Font, choice);
            if (ImGui.Selectable("##row", on, ImGuiSelectableFlags.AllowItemOverlap, new Vector2(width, row - S(2))) && layer != null)
                UseFont(layer, f);
            if (layer != null && ImGui.IsItemHovered())
            {
                // The mouse stops on the one that is going to be chosen.
                if (fontPointed.Id != f.Id)
                    fontPointed = (f.Id, Environment.TickCount64);
                else if (Environment.TickCount64 - fontPointed.Since > 120)
                    Ws.Fonts.Warm(layer.Text! with { Font = ChoiceOf(f, layer.Text!.Font) });
            }
            Tooltip(string.Join("\n", new[]
            {
                f.Family,
                f.Scripts.Count > 0 ? string.Join(", ", f.Scripts.Where(s => s != "extra").Take(8).Select(ScriptName)) + (f.Scripts.Count(s => s != "extra") > 8 ? "…" : string.Empty) : string.Empty,
                f.License.Length > 0 ? T("Licence: ", "Licencia: ") + f.License : string.Empty,
                layer == null ? T("Select a text layer to use it.", "Selecciona una capa de texto para usarla.") : string.Empty,
            }.Where(x => x.Length > 0)));
            FontSample(dl, choice, Says(f), pos + S2(6, 3), new Vector2(width - infoW - starW - S(20), row - S(8)), ImGui.GetColorU32(ImGuiCol.Text));
            var x = pos.X + width - infoW - starW - S(4);
            dl.AddText(new Vector2(x, pos.Y + S(5)), ImGui.GetColorU32(ImGuiCol.Text), Fit(f.Family, infoW));
            var about = f.Source switch { FontSource.Mine => T("Mine", "Mía"), FontSource.System => T("This computer", "Este ordenador"), _ => CategoryName(f.Category) } +
                        (f.Weights.Count > 1 ? " · " + TF("{0} weights", "{0} grosores", f.Weights.Count) : string.Empty) + (f.HasItalic ? " · " + T("italic", "cursiva") : string.Empty);
            dl.AddText(new Vector2(x, pos.Y + S(6) + ImGui.GetTextLineHeight()), ImGui.GetColorU32(Muted), Fit(about, infoW));
            ImGui.SetCursorScreenPos(new Vector2(pos.X + width - starW, pos.Y + (row - ImGui.GetFrameHeight()) / 2));
            var liked = Cfg.FavouriteFonts.Any(c => SameFont(c, choice));
            if (Ui.GhostButton("star", FontAwesomeIcon.Star, liked ? T("Take it out of the favourites", "Quitarla de las favoritas") : T("Keep it in the favourites", "Guardarla en las favoritas"), liked ? Ui.Shine : Muted with { W = 0.4f }))
            {
                if (liked)
                    Cfg.FavouriteFonts.RemoveAll(c => SameFont(c, choice));
                else
                    Cfg.FavouriteFonts.Add(choice);
                plugin.SaveConfig();
            }
        }
        // The next ones, after those that are seen.
        for (var i = last + 1; i < Math.Min(shown.Count, last + 1 + FontsAhead); i++)
            FontPicture(ChoiceOf(shown[i]), Says(shown[i]), out _);
        ImGui.SetCursorScreenPos(top);
        ImGui.Dummy(new Vector2(1, shown.Count * row));
    }

    private void DrawFontFooter(Layer? layer)
    {
        ImGui.Dummy(Ui.S(0, 1));
        using (ImRaii.Disabled(fontImporting))
            if (Ui.Button(FontAwesomeIcon.FileImport, fontImporting ? T("Importing…", "Importando…") : T("Import fonts…", "Importar fuentes…"),
                          tooltip: T("Fonts you have downloaded: .ttf, .otf, .ttc, .woff, .woff2, or the .zip as the page gives it. Several at once if you like.",
                                     "Fuentes que hayas descargado: .ttf, .otf, .ttc, .woff, .woff2, o el .zip tal como lo da la página. Varias a la vez si quieres.")))
                ImportFonts();
        if (layer != null && layer.Text!.Font.Source == FontSource.Mine && Ws.Fonts.Find(layer.Text.Font) is { } own)
        {
            ImGui.SameLine();
            if (PressTwice("font" + own.Id, FontAwesomeIcon.Trash, T("Delete this font", "Borrar esta fuente"), T("Press again to delete it", "Pulsa otra vez para borrarla"),
                           T("Deletes the plugin's copy of the font. Texts made with it stay as they are, but can't be changed until it is imported again.",
                             "Borra la copia de la fuente que tiene el plugin. Los textos hechos con ella se quedan como están, pero no se pueden cambiar hasta que se vuelva a importar.")))
            {
                try
                {
                    Ws.Fonts.Delete(own);
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: could not delete a font");
                    (fontNotice, fontNoticeBad) = (T("The font could not be deleted: ", "No se pudo borrar la fuente: ") + ex.Message, true);
                }
            }
        }
        if (downloadedFonts is > 0)
        {
            ImGui.SameLine();
            if (PressTwice("clear", FontAwesomeIcon.Broom, TF("Clear downloads ({0} MB)", "Vaciar descargas ({0} MB)", (downloadedFonts.Value / 1048576f).ToString("0.0")), T("Press again to clear them", "Pulsa otra vez para vaciarlas"),
                           T("Online fonts are kept after they are used, so they also work without a connection. They are downloaded again when they are needed.",
                             "Las fuentes en línea se guardan al usarlas, así también funcionan sin conexión. Se vuelven a descargar cuando hacen falta.")))
            {
                try
                {
                    Ws.Fonts.Library.Clear();
                }
                catch (Exception ex)
                {
                    DiagLog.Warning(ex, "Body Studio: could not clear the downloaded fonts");
                }
                MeasureDownloads();
            }
        }
        var count = TF("{0} fonts", "{0} fuentes", ShownFonts().Count);
        Ui.AlignRight(ImGui.CalcTextSize(count).X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, count);
    }

    private void ImportFonts() =>
        fileDialog.OpenFileDialog(T("Import fonts", "Importar fuentes"), T("Fonts", "Fuentes") + "{" + string.Join(',', FontStore.Extensions.Append(".zip")) + "}", (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            Cfg.LastImageFolder = Path.GetDirectoryName(files[0]) ?? string.Empty;
            fontImporting = true;
            Ws.Fonts.Import(files).ContinueWith(t => Plugin.Framework.RunOnFrameworkThread(() =>
            {
                fontImporting = false;
                if (t.IsFaulted)
                {
                    DiagLog.Warning(t.Exception!, "Body Studio: font import failed");
                    (fontNotice, fontNoticeBad) = (T("The fonts could not be imported: ", "No se pudieron importar las fuentes: ") + t.Exception!.InnerException?.Message, true);
                    return;
                }
                var made = t.Result;
                var lines = new List<string>();
                if (made.Families.Count > 0)
                    lines.Add(TF("Imported: {0}.", "Importadas: {0}.", string.Join(", ", made.Families.Take(8)) + (made.Families.Count > 8 ? "…" : string.Empty)));
                if (made.Failed.Count > 0)
                    lines.Add(TF("There is no font that can be used in: {0}.", "No hay ninguna fuente que se pueda usar en: {0}.", string.Join(", ", made.Failed.Take(8))));
                (fontNotice, fontNoticeBad) = (string.Join("\n", lines), made.Families.Count == 0);
                if (made.Families.Count == 0)
                    return;
                (fontShelf, fontFilter, fontCategory, fontScript) = ((int)FontShelf.Mine, string.Empty, string.Empty, string.Empty);
                if (SelectedText is { } l && Ws.Fonts.Mine.FirstOrDefault(f => f.Family.Equals(made.Families[0], StringComparison.OrdinalIgnoreCase)) is { } first)
                    UseFont(l, first);
            }));
        }, 64, StartFolder, true);

    // ---------------------------------------------------------------- looks

    private string lookName = string.Empty;

    private static string PresetName(TextPreset p) => p switch
    {
        TextPreset.Ink => T("Black ink", "Tinta negra"),
        TextPreset.FadedInk => T("Healed ink", "Tinta curada"),
        TextPreset.OldTattoo => T("Old tattoo", "Tatuaje viejo"),
        TextPreset.Red => T("Red ink", "Tinta roja"),
        TextPreset.White => T("White ink", "Tinta blanca"),
        TextPreset.FineLine => T("Fine line", "Línea fina"),
        TextPreset.Hollow => T("Outline only", "Solo contorno"),
        TextPreset.Double => T("Double outline", "Doble contorno"),
        TextPreset.Sticker => T("Sticker", "Pegatina"),
        TextPreset.Bold => T("Graffiti", "Grafiti"),
        TextPreset.Scar => T("Scar", "Cicatriz"),
        TextPreset.RaisedScar => T("Raised scar", "Cicatriz en relieve"),
        TextPreset.HealedScar => T("Healed scar", "Cicatriz curada"),
        TextPreset.FreshScar => T("Fresh scar", "Cicatriz reciente"),
        TextPreset.OutlineScar => T("Outline scar", "Cicatriz de contorno"),
        TextPreset.Brand => T("Burn mark", "Marca a fuego"),
        TextPreset.Carved => T("Carved", "Grabado en la piel"),
        TextPreset.Gold => T("Gold", "Oro"),
        TextPreset.RoseGold => T("Rose gold", "Oro rosa"),
        TextPreset.Silver => T("Silver", "Plata"),
        TextPreset.Holo => T("Holographic", "Holográfico"),
        TextPreset.Fire => T("Fire", "Fuego"),
        TextPreset.Ice => T("Ice", "Hielo"),
        TextPreset.Blood => T("Blood", "Sangre"),
        TextPreset.Neon => T("Pink neon", "Neón rosa"),
        TextPreset.NeonBlue => T("Blue neon", "Neón azul"),
        TextPreset.Toxic => T("Toxic", "Tóxico"),
        TextPreset.Sunset => T("Sunset", "Atardecer"),
        TextPreset.Sakura => T("Sakura", "Sakura"),
        TextPreset.Galaxy => T("Galaxy", "Galaxia"),
        TextPreset.Candy => T("Candy", "Caramelo"),
        TextPreset.Shadowed => T("With shadow", "Con sombra"),
        TextPreset.Retro => T("Retro", "Retro"),
        _ => T("Stamp", "Sello"),
    };

    private void DrawTextLooks()
    {
        if (SelectedText is not { } l)
        {
            Ui.Hint(T("Select a text layer to give it a style.", "Selecciona una capa de texto para darle un estilo."));
            return;
        }
        Ui.Hint(T("A style changes the colours and effects, never what the text says or its font.", "Un estilo cambia los colores y efectos, nunca lo que dice el texto ni su fuente."));
        var save = T("Save this look", "Guardar este aspecto");
        ImGui.SetNextItemWidth(S(220));
        ImGui.InputTextWithHint("##lookName", T("Name of the new style", "Nombre del estilo nuevo"), ref lookName, 40);
        ImGui.SameLine();
        using (ImRaii.Disabled(lookName.Trim().Length == 0))
            if (Ui.Button(FontAwesomeIcon.Save, save, tooltip: T("Keeps the colours and effects of the selected text, to use them in others. The same name replaces it.",
                                                                 "Guarda los colores y efectos del texto seleccionado, para usarlos en otros. El mismo nombre lo sustituye.")))
            {
                var name = lookName.Trim();
                Cfg.TextLooks.RemoveAll(s => s.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
                Cfg.TextLooks.Add(new SavedTextLook(name, l.Text!.Look));
                plugin.SaveConfig();
                lookName = string.Empty;
            }
        using var child = ImRaii.Child("##looks", new Vector2(-1, -1), false);
        if (!child)
            return;
        var said = textFresh == l.Id ? string.Empty : l.Text!.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        var elements = new StringInfo(said);
        var sample = said.Length == 0 ? "Abc" : elements.LengthInTextElements > 7 ? elements.SubstringByTextElements(0, 7) : said;
        if (Cfg.TextLooks.Count > 0)
        {
            Ui.Section(T("Yours", "Tuyos"), FontAwesomeIcon.User, true);
            SavedTextLook? gone = null;
            LookGrid(l, sample, Cfg.TextLooks.Select(s => (s.Name, s.Look.Repaired())).ToList(), i =>
            {
                if (ImGui.Selectable(T("Delete this style", "Borrar este estilo")))
                    gone = Cfg.TextLooks[i];
            });
            if (gone != null)
            {
                Cfg.TextLooks.Remove(gone);
                plugin.SaveConfig();
            }
        }
        Ui.Section(T("Ready-made", "Ya hechos"), FontAwesomeIcon.Magic, Cfg.TextLooks.Count == 0);
        LookGrid(l, sample, TextPresets.All.Select(p => (PresetName(p.Key), p.Value)).ToList(), null);
    }

    private void LookGrid(Layer l, string sample, List<(string Name, TextLook Look)> looks, Action<int>? menu)
    {
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var room = ImGui.GetContentRegionAvail().X;
        var perRow = Math.Max(1, (int)((room + gap) / (S(130) + gap)));
        var cell = new Vector2((room - gap * (perRow - 1)) / perRow, S(92));
        var font = l.Text!.Font;
        var fonts = Ws.Fonts;
        var dl = ImGui.GetWindowDrawList();
        for (var i = 0; i < looks.Count; i++)
        {
            var (name, look) = looks[i];
            using var id = ImRaii.PushId((menu == null ? "p" : "m") + i);
            if (i % perRow != 0)
                ImGui.SameLine();
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##look", cell))
                WriteLook(l, _ => look);
            var hovered = ImGui.IsItemHovered();
            if (menu != null)
            {
                Tooltip(T("Click: use it. Right click: delete it.", "Clic: usarlo. Clic derecho: borrarlo."));
                using var ctx = ImRaii.ContextPopupItem("##lookMenu");
                if (ctx)
                    menu(i);
            }
            if (!ImGui.IsItemVisible())
                continue;
            var picture = at + new Vector2(0, cell.Y - S(22));
            dl.AddRectFilled(at, new Vector2(at.X + cell.X, picture.Y), ImGui.GetColorU32(new Vector4(0.80f, 0.63f, 0.54f, 1)), S(5));
            var style = new TextStyle { Text = sample, Font = font, Look = look };
            if (textThumbs.Get($"look|{look.GetHashCode()}|{font.Source}|{font.Id}|{font.Weight}|{font.Italic}|{sample}", async ct =>
                {
                    var ready = await fonts.Open(style, ct).ConfigureAwait(false);
                    return TextDrawing.Draw(ready.Style, ready.Fonts, 320, false, ct)?.Image;
                }, out _) is { } wrap)
            {
                var inside = new Vector2(cell.X - S(12), cell.Y - S(30));
                var size = new Vector2(wrap.Width, wrap.Height) * MathF.Min(inside.X / wrap.Width, inside.Y / wrap.Height);
                var min = at + (new Vector2(cell.X, cell.Y - S(22)) - size) / 2;
                dl.AddImage(wrap.Handle, min, min + size);
            }
            var on = look == l.Text.Look;
            if (on || hovered)
                dl.AddRect(at, new Vector2(at.X + cell.X, picture.Y), ImGui.GetColorU32(on ? Ui.Accent : Ui.Accent with { W = 0.6f }), S(5), ImDrawFlags.None, S(2));
            var label = Fit(name, cell.X - S(4));
            dl.AddText(new Vector2(at.X + (cell.X - ImGui.CalcTextSize(label).X) / 2, picture.Y + S(3)), ImGui.GetColorU32(on ? Ui.Accent : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]), label);
        }
    }

    // ---------------------------------------------------------------- symbols

    private int symbolSet;
    private string symbolCode = string.Empty;

    private static string SymbolName(SymbolSet s) => s switch
    {
        SymbolSet.Ornaments => T("Ornaments and quotes", "Adornos y comillas"),
        SymbolSet.Hearts => T("Hearts", "Corazones"),
        SymbolSet.Stars => T("Stars", "Estrellas"),
        SymbolSet.Arrows => T("Arrows", "Flechas"),
        SymbolSet.Crosses => T("Crosses and emblems", "Cruces y emblemas"),
        SymbolSet.Zodiac => T("Zodiac and planets", "Zodiaco y planetas"),
        SymbolSet.Alchemy => T("Alchemy", "Alquimia"),
        SymbolSet.Runes => T("Runes and ogham", "Runas y ogham"),
        SymbolSet.Moon => T("Sky and weather", "Cielo y tiempo"),
        SymbolSet.Music => T("Music", "Música"),
        SymbolSet.Games => T("Chess, cards and dice", "Ajedrez, cartas y dados"),
        SymbolSet.Faces => T("Faces and hands", "Caras y manos"),
        SymbolSet.Animals => T("Animals", "Animales"),
        SymbolSet.Nature => T("Flowers and plants", "Flores y plantas"),
        SymbolSet.Food => T("Food", "Comida"),
        SymbolSet.Things => T("Things", "Objetos"),
        SymbolSet.Hieroglyphs => T("Hieroglyphs", "Jeroglíficos"),
        SymbolSet.Cuneiform => T("Cuneiform", "Cuneiforme"),
        SymbolSet.Shapes => T("Shapes", "Figuras"),
        SymbolSet.Lines => T("Lines and dots", "Líneas y puntos"),
        SymbolSet.Maths => T("Maths", "Matemáticas"),
        SymbolSet.Fancy => T("Fancy letters and numbers", "Letras y números especiales"),
        SymbolSet.Accents => T("Letters with accents", "Letras con acentos"),
        SymbolSet.Greek => T("Greek", "Griego"),
        SymbolSet.Cyrillic => T("Cyrillic", "Cirílico"),
        SymbolSet.Kana => T("Japanese kana", "Kana japonés"),
        _ => T("Chosen kanji", "Kanji escogidos"),
    };

    private void DrawSymbols()
    {
        var layer = SelectedText;
        Ui.Hint(layer == null ? T("Select a text layer to write in it.", "Selecciona una capa de texto para escribir en ella.")
                              : T("Click: add it at the end of the text. Right click: copy it, to paste it anywhere in the text.", "Clic: añadirlo al final del texto. Clic derecho: copiarlo, para pegarlo en cualquier parte del texto."));
        ImGui.SetNextItemWidth(S(130));
        ImGui.InputTextWithHint("##code", T("Code: U+2764", "Código: U+2764"), ref symbolCode, 12);
        Tooltip(T("Any character by its Unicode number, with or without U+ in front.", "Cualquier carácter por su número Unicode, con U+ delante o sin él."));
        var digits = symbolCode.Trim().TrimStart('U', 'u', '+');
        var byCode = int.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) && code is > 0x20 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(code) : null;
        ImGui.SameLine();
        using (ImRaii.Disabled(byCode == null || layer == null))
            if (Ui.Button(FontAwesomeIcon.Plus, T("Add", "Añadir")) && byCode != null && layer != null)
                AddToText(layer, byCode);

        var height = ImGui.GetContentRegionAvail().Y;
        using (var left = ImRaii.Child("##sets", new Vector2(S(190), height), true))
            if (left)
                foreach (var set in Enum.GetValues<SymbolSet>())
                    if (ImGui.Selectable(SymbolName(set) + "##" + set, symbolSet == (int)set))
                        symbolSet = (int)set;
        ImGui.SameLine();
        using var right = ImRaii.Child("##symbols" + symbolSet, new Vector2(0, height), true);
        if (!right)
            return;
        var all = TextSymbols.Of((SymbolSet)symbolSet);
        var side = S(44);
        var gap = S(3);
        var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (side + gap)));
        var font = layer?.Text!.Font ?? new FontChoice { Id = "noto-sans", Family = "Noto Sans" };
        var fonts = Ws.Fonts;
        var dl = ImGui.GetWindowDrawList();
        var ink = ImGui.GetColorU32(ImGuiCol.Text);
        for (var i = 0; i < all.Count; i++)
        {
            if (i % perRow != 0)
                ImGui.SameLine(0, gap);
            var c = all[i];
            var at = ImGui.GetCursorScreenPos();
            using var id = ImRaii.PushId(i);
            if (ImGui.InvisibleButton("##c", new Vector2(side)) && layer != null)
                AddToText(layer, c);
            if (!ImGui.IsItemVisible())
                continue;
            var hovered = ImGui.IsItemHovered();
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                ImGui.SetClipboardText(c);
                Plugin.Notify(T("Copied: paste it in the text with Ctrl+V.", "Copiado: pégalo en el texto con Ctrl+V."), false);
            }
            Tooltip(string.Join(" ", c.EnumerateRunes().Select(r => $"U+{r.Value:X4}")));
            dl.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(hovered ? Ui.Accent with { W = 0.30f } : Ui.Muted with { W = 0.08f }), S(4));
            var style = new TextStyle { Text = c, Font = font };
            var wrap = textThumbs.Get($"symbol|{font.Source}|{font.Id}|{font.Weight}|{font.Italic}|{c}", async ct =>
            {
                var ready = await fonts.Open(style, ct).ConfigureAwait(false);
                return ready.Missing.Count > 0 ? null : TextDrawing.Draw(ready.Style, ready.Fonts, 96, true, ct)?.Image;
            }, out var done);
            if (wrap != null)
            {
                var size = new Vector2(wrap.Width, wrap.Height) * ((side - S(12)) / MathF.Max(wrap.Width, wrap.Height));
                var min = at + (new Vector2(side) - size) / 2;
                dl.AddImage(wrap.Handle, min, min + size, Vector2.Zero, Vector2.One, ink);
            }
            else if (done)
            {
                var text = "–";
                dl.AddText(at + (new Vector2(side) - ImGui.CalcTextSize(text)) / 2, ImGui.GetColorU32(Muted), text);
            }
        }
    }
}
