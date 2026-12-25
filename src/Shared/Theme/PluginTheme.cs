using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace DalamudPlugins.Shared.Theme;

/// <summary>
/// The colours of a plugin's windows, the same for every plugin of this repository. The palettes of the plugins were
/// chosen on Dalamud's dark look: <see cref="On"/> turns each colour into one that reads on the background there is
/// now, so they also work with a light Dalamud style. On top of that a person can choose a look for one plugin alone.
/// </summary>
public static class PluginTheme
{
    private static readonly Dictionary<(Vector4 Colour, Vector4 Background), Vector4> Known = new();
    private static ThemeSettings settings = new();

    public static void Use(ThemeSettings chosen) => settings = chosen;

    private static Vector4 Style(ImGuiCol c) => ImGui.GetStyle().Colors[(int)c];

    /// <summary>
    /// What the text is on: the window with a little of its fields (cards and panels are tinted with them). A window that
    /// is nearly transparent says nothing, so then it is the opposite of the text.
    /// </summary>
    private static Vector4 Background
    {
        get
        {
            var window = Style(ImGuiCol.WindowBg);
            if (window.W < 0.35f)
                return Contrast.IsLight(Style(ImGuiCol.Text)) ? new Vector4(0.1f, 0.1f, 0.1f, 1f) : new Vector4(0.93f, 0.93f, 0.93f, 1f);
            var frame = Style(ImGuiCol.FrameBg);
            return Contrast.Mix(window, frame, 0.4f * frame.W);
        }
    }

    public static bool Light => Contrast.IsLight(Background);

    /// <summary>A colour of the plugin's palette, for text and icons on the window's background as it is now.</summary>
    public static Vector4 On(Vector4 colour)
    {
        var key = (colour, Background);
        if (Known.TryGetValue(key, out var known))
            return known;
        if (Known.Count > 500)
            Known.Clear();
        return Known[key] = Contrast.Readable(colour, key.Background);
    }

    /// <summary>The plugin's main colour, or the one the person chose.</summary>
    public static Vector4 Accent(Vector4 own) => On(settings is { Mode: ThemeMode.Own, Chosen: true } ? settings.Accent with { W = 1f } : own);

    /// <summary>Secondary text: the text's colour, fainter (less so on a light look, where it fades sooner).</summary>
    public static Vector4 Muted
    {
        get
        {
            var t = Style(ImGuiCol.Text);
            return t with { W = t.W * (Light ? 0.80f : 0.68f) };
        }
    }

    /// <summary>A button in this colour, this strong, with the usual text on it.</summary>
    public static Vector4 Fill(Vector4 colour, float strength) =>
        Light || settings.Mode == ThemeMode.Own ? Contrast.Readable(Contrast.Mix(Background, colour, strength), Style(ImGuiCol.Text)) : colour with { W = strength };

    /// <summary>Behind a small label in <paramref name="colour"/>. On a light look it is solid, to read on a selected row too.</summary>
    public static Vector4 Behind(Vector4 colour, float strength) => Light ? Contrast.Mix(Background, colour, strength * 0.6f) : colour with { W = strength };

    /// <summary>Black or white, for a mark on a patch of this colour, this strong.</summary>
    public static uint MarkOn(Vector4 colour, float strength = 1f) => Contrast.IsLight(Contrast.Mix(Background, colour, strength)) ? 0xFF000000 : 0xFFFFFFFF;

    /// <summary>Puts the chosen look on everything drawn until it is disposed.</summary>
    public static Pushed Push() => settings.Mode switch
    {
        ThemeMode.Light => new Pushed(LightLook),
        ThemeMode.Dark => new Pushed(DarkLook),
        ThemeMode.Own when settings.Chosen => new Pushed(Look(settings.Background, settings.Panel, settings.Text, settings.Button, settings.Accent)),
        _ => default,
    };

    /// <summary>For what is drawn over a dark picture: a dark look, unless there is one already.</summary>
    public static Pushed OverDark() => Light ? new Pushed(DarkLook) : default;

    public readonly struct Pushed : IDisposable
    {
        private readonly int count;

        internal Pushed((ImGuiCol Col, Vector4 Colour)[] look)
        {
            foreach (var (col, colour) in look)
                ImGui.PushStyleColor(col, colour);
            count = look.Length;
        }

        public void Dispose()
        {
            if (count > 0)
                ImGui.PopStyleColor(count);
        }
    }

    private static readonly (ImGuiCol, Vector4)[] LightLook = Look(new(0.96f, 0.96f, 0.97f, 1f), new(0.86f, 0.87f, 0.90f, 1f), new(0.10f, 0.11f, 0.14f, 1f),
                                                                  new(0.80f, 0.82f, 0.87f, 1f), new(0.30f, 0.42f, 0.80f, 1f));

    private static readonly (ImGuiCol, Vector4)[] DarkLook = Look(new(0.08f, 0.08f, 0.09f, 0.96f), new(0.19f, 0.20f, 0.23f, 1f), new(0.94f, 0.94f, 0.95f, 1f),
                                                                 new(0.25f, 0.27f, 0.32f, 1f), new(0.55f, 0.66f, 1f, 1f));

    /// <summary>Everything ImGui colours, from five colours.</summary>
    private static (ImGuiCol, Vector4)[] Look(Vector4 back, Vector4 panel, Vector4 text, Vector4 button, Vector4 accent)
    {
        Vector4 Panel(float by) => Contrast.Mix(panel, text, by, panel.W);
        Vector4 Lit(float by) => Contrast.Mix(back, accent, by);
        return new[]
        {
            (ImGuiCol.Text, text), (ImGuiCol.TextDisabled, Contrast.Mix(back, text, 0.62f)), (ImGuiCol.TextSelectedBg, accent with { W = 0.35f }),
            (ImGuiCol.WindowBg, back), (ImGuiCol.ChildBg, Vector4.Zero), (ImGuiCol.PopupBg, back with { W = MathF.Max(back.W, 0.97f) }), (ImGuiCol.MenuBarBg, Panel(0)),
            (ImGuiCol.Border, text with { W = 0.22f }), (ImGuiCol.BorderShadow, Vector4.Zero),
            (ImGuiCol.FrameBg, Panel(0)), (ImGuiCol.FrameBgHovered, Panel(0.08f)), (ImGuiCol.FrameBgActive, Panel(0.15f)),
            (ImGuiCol.TitleBg, Contrast.Mix(back, panel, 0.6f)), (ImGuiCol.TitleBgActive, Panel(0)), (ImGuiCol.TitleBgCollapsed, Contrast.Mix(back, panel, 0.6f)),
            (ImGuiCol.ScrollbarBg, Vector4.Zero), (ImGuiCol.ScrollbarGrab, text with { W = 0.28f }), (ImGuiCol.ScrollbarGrabHovered, text with { W = 0.42f }), (ImGuiCol.ScrollbarGrabActive, text with { W = 0.55f }),
            (ImGuiCol.CheckMark, Contrast.Readable(accent, panel)), (ImGuiCol.SliderGrab, Contrast.Readable(accent, panel, 3)), (ImGuiCol.SliderGrabActive, Contrast.Readable(accent, panel)),
            (ImGuiCol.Button, button), (ImGuiCol.ButtonHovered, Contrast.Mix(button, accent, 0.30f)), (ImGuiCol.ButtonActive, Contrast.Mix(button, accent, 0.45f)),
            (ImGuiCol.Header, Lit(0.25f)), (ImGuiCol.HeaderHovered, Lit(0.33f)), (ImGuiCol.HeaderActive, Lit(0.40f)),
            (ImGuiCol.Separator, text with { W = 0.22f }), (ImGuiCol.SeparatorHovered, accent with { W = 0.6f }), (ImGuiCol.SeparatorActive, accent),
            (ImGuiCol.ResizeGrip, accent with { W = 0.25f }), (ImGuiCol.ResizeGripHovered, accent with { W = 0.6f }), (ImGuiCol.ResizeGripActive, accent),
            (ImGuiCol.Tab, Contrast.Mix(back, panel, 0.7f)), (ImGuiCol.TabHovered, Lit(0.40f)), (ImGuiCol.TabActive, Lit(0.32f)),
            (ImGuiCol.TabUnfocused, Contrast.Mix(back, panel, 0.7f)), (ImGuiCol.TabUnfocusedActive, Lit(0.22f)),
            (ImGuiCol.TableHeaderBg, Panel(0)), (ImGuiCol.TableBorderStrong, text with { W = 0.25f }), (ImGuiCol.TableBorderLight, text with { W = 0.14f }),
            (ImGuiCol.TableRowBg, Vector4.Zero), (ImGuiCol.TableRowBgAlt, text with { W = 0.05f }),
            (ImGuiCol.PlotHistogram, accent), (ImGuiCol.PlotLines, accent), (ImGuiCol.DragDropTarget, accent),
        };
    }

    /// <summary>The choice of colours, for the settings of a plugin.</summary>
    public static void DrawSettings(string language, Action save, Func<string, string>? labelAtLeft = null)
    {
        using var id = Dalamud.Interface.Utility.Raii.ImRaii.PushId("pluginTheme");
        string L(string key) => Labels[key].TryGetValue(language, out var text) ? text : Labels[key]["en"];

        var names = new[] { L("dalamud"), L("light"), L("dark"), L("own") };
        var mode = (int)settings.Mode;
        if (labelAtLeft == null)
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.Combo(labelAtLeft?.Invoke(L("look")) ?? L("look"), ref mode, names, names.Length))
        {
            if ((ThemeMode)mode == ThemeMode.Own && !settings.Chosen)
                StartFromNow();
            settings.Mode = (ThemeMode)mode;
            save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(L("lookTip"));
        if (settings.Mode != ThemeMode.Own)
            return;

        void Edit(string key, Vector4 now, Action<Vector4> set, bool alpha)
        {
            var flags = ImGuiColorEditFlags.NoInputs | (alpha ? ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf : ImGuiColorEditFlags.NoAlpha);
            if (ImGui.ColorEdit4(L(key), ref now, flags))
                set(alpha ? now : now with { W = 1f });
            if (ImGui.IsItemDeactivatedAfterEdit())
                save();
        }
        Edit("background", settings.Background, v => settings.Background = v with { W = MathF.Max(v.W, 0.3f) }, true);
        ImGui.SameLine();
        Edit("panel", settings.Panel, v => settings.Panel = v, false);
        ImGui.SameLine();
        Edit("button", settings.Button, v => settings.Button = v, false);
        Edit("text", settings.Text, v => settings.Text = v, false);
        ImGui.SameLine();
        Edit("accent", settings.Accent, v => settings.Accent = v, false);
        ImGui.SameLine();
        if (ImGui.SmallButton(L("reset")))
        {
            settings.Mode = ThemeMode.Dalamud;
            settings.Chosen = false;
            save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(L("resetTip"));

        if (settings.Mode != ThemeMode.Own ||
            MathF.Min(Contrast.Ratio(settings.Text, settings.Background), MathF.Min(Contrast.Ratio(settings.Text, settings.Panel), Contrast.Ratio(settings.Text, settings.Button))) >= 3)
            return;
        // In black or white, whatever was chosen: the point of this line is that it can be read.
        ImGui.PushStyleColor(ImGuiCol.Text, Contrast.IsLight(settings.Background) ? new Vector4(0, 0, 0, 1) : Vector4.One);
        ImGui.TextUnformatted(L("hard"));
        ImGui.PopStyleColor();
        ImGui.SameLine();
        if (ImGui.SmallButton(L("fix")))
        {
            settings.Text = Contrast.IsLight(settings.Background) ? new Vector4(0.08f, 0.08f, 0.10f, 1f) : new Vector4(0.95f, 0.95f, 0.96f, 1f);
            settings.Panel = Contrast.Readable(settings.Panel, settings.Text);
            settings.Button = Contrast.Readable(settings.Button, settings.Text);
            save();
        }
    }

    private static void StartFromNow()
    {
        settings.Background = Style(ImGuiCol.WindowBg) with { W = MathF.Max(Style(ImGuiCol.WindowBg).W, 0.3f) };
        settings.Panel = Solid(ImGuiCol.FrameBg);
        settings.Button = Solid(ImGuiCol.Button);
        settings.Text = Style(ImGuiCol.Text) with { W = 1f };
        settings.Accent = Solid(ImGuiCol.CheckMark);
        settings.Chosen = true;

        static Vector4 Solid(ImGuiCol c) => Contrast.Mix(Background, Style(c) with { W = 1f }, Style(c).W);
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Labels = new()
    {
        ["look"] = new() { ["en"] = "Colours", ["es"] = "Colores", ["de"] = "Farben", ["fr"] = "Couleurs", ["ja"] = "配色" },
        ["lookTip"] = new()
        {
            ["en"] = "Only for this plugin's windows. With Dalamud's style, light or dark, the plugin's own colours adapt to its background.",
            ["es"] = "Solo para las ventanas de este plugin. Con el estilo de Dalamud, claro u oscuro, los colores propios del plugin se adaptan a su fondo.",
            ["de"] = "Nur für die Fenster dieses Plugins. Mit dem Dalamud-Stil, hell oder dunkel, passen sich die eigenen Farben des Plugins an den Hintergrund an.",
            ["fr"] = "Seulement pour les fenêtres de ce plugin. Avec le style de Dalamud, clair ou sombre, les couleurs propres au plugin s'adaptent à son fond.",
            ["ja"] = "このプラグインのウィンドウにのみ適用されます。Dalamudのスタイルでは、明るくても暗くても、プラグイン独自の色が背景に合わせて調整されます。",
        },
        ["dalamud"] = new() { ["en"] = "Same as Dalamud", ["es"] = "Igual que Dalamud", ["de"] = "Wie Dalamud", ["fr"] = "Comme Dalamud", ["ja"] = "Dalamudと同じ" },
        ["light"] = new() { ["en"] = "Light", ["es"] = "Claro", ["de"] = "Hell", ["fr"] = "Clair", ["ja"] = "ライト" },
        ["dark"] = new() { ["en"] = "Dark", ["es"] = "Oscuro", ["de"] = "Dunkel", ["fr"] = "Sombre", ["ja"] = "ダーク" },
        ["own"] = new() { ["en"] = "My own colours", ["es"] = "Mis colores", ["de"] = "Eigene Farben", ["fr"] = "Mes couleurs", ["ja"] = "自分の配色" },
        ["background"] = new() { ["en"] = "Background", ["es"] = "Fondo", ["de"] = "Hintergrund", ["fr"] = "Fond", ["ja"] = "背景" },
        ["panel"] = new() { ["en"] = "Fields", ["es"] = "Campos", ["de"] = "Felder", ["fr"] = "Champs", ["ja"] = "入力欄" },
        ["button"] = new() { ["en"] = "Buttons", ["es"] = "Botones", ["de"] = "Schaltflächen", ["fr"] = "Boutons", ["ja"] = "ボタン" },
        ["text"] = new() { ["en"] = "Text", ["es"] = "Texto", ["de"] = "Text", ["fr"] = "Texte", ["ja"] = "文字" },
        ["accent"] = new() { ["en"] = "Highlights", ["es"] = "Resaltado", ["de"] = "Hervorhebung", ["fr"] = "Mise en avant", ["ja"] = "強調色" },
        ["reset"] = new() { ["en"] = "Reset", ["es"] = "Restablecer", ["de"] = "Zurücksetzen", ["fr"] = "Réinitialiser", ["ja"] = "リセット" },
        ["resetTip"] = new()
        {
            ["en"] = "Back to Dalamud's colours. Choosing “My own colours” again starts from them.", ["es"] = "Vuelve a los colores de Dalamud. Al elegir otra vez “Mis colores” se empieza desde ellos.",
            ["de"] = "Zurück zu den Farben von Dalamud. „Eigene Farben“ beginnt dann wieder mit ihnen.", ["fr"] = "Revient aux couleurs de Dalamud. Choisir à nouveau « Mes couleurs » repart d'elles.",
            ["ja"] = "Dalamudの配色に戻します。もう一度「自分の配色」を選ぶと、そこから始まります。",
        },
        ["hard"] = new()
        {
            ["en"] = "The text is hard to read on these colours.", ["es"] = "El texto cuesta de leer sobre estos colores.", ["de"] = "Der Text ist auf diesen Farben schwer lesbar.",
            ["fr"] = "Le texte est difficile à lire sur ces couleurs.", ["ja"] = "この配色では文字が読みにくくなります。",
        },
        ["fix"] = new() { ["en"] = "Fix it", ["es"] = "Arreglarlo", ["de"] = "Beheben", ["fr"] = "Corriger", ["ja"] = "修正する" },
    };
}
