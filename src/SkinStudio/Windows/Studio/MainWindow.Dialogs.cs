using DalamudPlugins.Shared.Theme;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private bool saveFocus;
    private int settingsTab;
    private (string Name, string Root, string Folder, bool Existing)? saveTarget;

    private void DrawSave()
    {
        Ui.Section(T("Name", "Nombre"), FontAwesomeIcon.Tag, true);
        var name = Cfg.ModName;
        var id = Field(T("Mod name", "Nombre del mod"));
        if (saveFocus)
            ImGui.SetKeyboardFocusHere();
        saveFocus = false;
        if (ImGui.InputTextWithHint(id, T("My skin", "Mi piel"), ref name, 100))
            Cfg.ModName = name;
        var enter = ImGui.IsItemDeactivated() && EnterPressed();
        var author = Cfg.ModAuthor;
        if (ImGui.InputTextWithHint(Field(T("Author", "Autor")), T("optional", "opcional"), ref author, 100))
            Cfg.ModAuthor = author;
        enter |= ImGui.IsItemDeactivated() && EnterPressed();
        DrawSaveTarget();

        Ui.Section(T("Size of the textures", "Tamaño de las texturas"), FontAwesomeIcon.Expand);
        DrawTextureSize();

        Ui.Section(T("When it is saved", "Al guardar"), FontAwesomeIcon.Check);
        var enable = Cfg.EnableAfterSave;
        if (ImGui.Checkbox(T("Enable it in my collection, above my other mods", "Activarlo en mi colección, por encima de mis otros mods"), ref enable))
            Cfg.EnableAfterSave = enable;
        var pmp = Cfg.PmpFolder.Length > 0;
        if (ImGui.Checkbox(T("Also make a .pmp file to share", "Crear también un archivo .pmp para compartir"), ref pmp))
            Cfg.PmpFolder = pmp ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : string.Empty;
        if (pmp)
        {
            using (ImRaii.PushIndent(S(24)))
            {
                var change = T("Change folder…", "Cambiar carpeta…");
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Ui.Muted, Fit(Cfg.PmpFolder, ImGui.GetContentRegionAvail().X - PlainButtonWidth(change) - S(12)));
                Tooltip(Cfg.PmpFolder);
                ImGui.SameLine();
                if (ImGui.Button(change))
                    fileDialog.OpenFolderDialog(T("Folder for the .pmp", "Carpeta para el .pmp"), (ok, folder) =>
                    {
                        if (ok)
                            Cfg.PmpFolder = folder;
                        panelsRaised.Add(Panel.Save);
                    }, Cfg.PmpFolder, true);
                var layersToo = Cfg.PmpWithLayers;
                if (ImGui.Checkbox(T("With my layers, so it can be opened and changed", "Con mis capas, para que se pueda abrir y cambiar"), ref layersToo))
                    Cfg.PmpWithLayers = layersToo;
                Ui.Tooltip(T("Off: the file only has the finished mod. On: it also has your visible layers with their original pictures, and anyone you give it to can open them in Body Studio (you too, on another computer). Guides and hidden layers never go in.",
                             "Desactivado: el archivo solo lleva el mod terminado. Activado: lleva también tus capas visibles con sus imágenes originales, y cualquiera a quien se lo des puede abrirlas en Body Studio (tú también, en otro ordenador). Las guías y las capas ocultas nunca se incluyen."));
            }
        }
        var hidden = Layers.Count(l => !l.Visible);
        if (hidden > 0)
            Ui.Status(TF("{0} hidden layer(s) will not be painted.", "{0} capa(s) oculta(s) no se pintarán.", hidden), StatusKind.Warning, true);
        var broken = Layers.Count(l => l.Visible && l.NeedsPicture && l.Image == null);
        if (broken > 0)
            Ui.Status(TF("{0} layer(s) without a picture will not be painted.", "{0} capa(s) sin imagen no se pintarán.", broken), StatusKind.Warning, true);

        var saving = plugin.Exporter.Saving;
        var blocker = plugin.Exporter.Blocker;
        if (blocker != null && !saving)
            Ui.Status(blocker, StatusKind.Warning, true);
        var saveText = T("Save", "Guardar");
        var cancel = T("Cancel", "Cancelar");
        PanelFooter(Ui.ButtonWidth(FontAwesomeIcon.Save, saveText) + ImGui.GetStyle().ItemSpacing.X + PlainButtonWidth(cancel));
        bool save;
        using (ImRaii.Disabled(saving || blocker != null))
            save = Ui.Button(FontAwesomeIcon.Save, saveText, true, T("Enter saves too.", "Enter también guarda."));
        var focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (!saving && blocker == null && (save || enter || focused && EnterPressed() && !ImGui.IsAnyItemActive()))
        {
            _ = plugin.Exporter.Save();
            Close(Panel.Save);
        }
        ImGui.SameLine();
        if (ImGui.Button(cancel))
            Close(Panel.Save);
    }

    private static bool EnterPressed() => ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false);

    private void DrawSaveTarget()
    {
        var name = ModFolder.DisplayName(Cfg.ModName);
        var root = ModRoot();
        if (root.Length == 0 || !Directory.Exists(root))
            return;
        if (saveTarget is not { } t || t.Name != name || t.Root != root)
        {
            var folder = ModFolder.For(root, name, out var existing);
            saveTarget = t = (name, root, folder, existing);
        }
        var clean = t.Folder;
        var wanted = ModFolder.CleanName(name);
        if (t.Existing)
            Ui.Status(TF("Updates the mod “{0}” saved with Body Studio.", "Actualiza el mod “{0}” guardado con Body Studio.", clean), StatusKind.Info, true);
        else if (!string.Equals(clean, wanted, StringComparison.OrdinalIgnoreCase))
            Ui.Status(TF("Another mod is already called “{0}” (not made with Body Studio): this one is saved as “{1}”.",
                         "Ya hay otro mod llamado “{0}” (no hecho con Body Studio): este se guarda como “{1}”.", wanted, clean), StatusKind.Warning, true);
        else
            Ui.Status(TF("A new mod “{0}” is made. Saving again with the same name updates it.",
                         "Se crea un mod nuevo “{0}”. Guardar otra vez con el mismo nombre lo actualiza.", clean), StatusKind.Info, true);
    }

    private string ModRoot()
    {
        try
        {
            return plugin.Penumbra.ModDirectory();
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: no mod folder from Penumbra");
            return string.Empty;
        }
    }

    private void DrawSettings()
    {
        Ui.Tabs("settings", new[]
        {
            (T("General", "General"), T("Language, colours and motion.", "Idioma, colores y movimiento."), false),
            (T("Views", "Vistas"), T("How the texture and the body are shown and how layers move on them.", "Cómo se ven la textura y el cuerpo, y cómo se mueven las capas en ellos."), false),
            (T("Textures", "Texturas"), T("The size of what is painted and the normal maps.", "El tamaño de lo que se pinta y los normal maps."), false),
        }, ref settingsTab);
        ImGui.Dummy(Ui.S(0, 2));
        switch (settingsTab)
        {
            case 0:
                DrawGeneralSettings();
                break;
            case 1:
                DrawViewSettings();
                break;
            default:
                DrawTextureSettings();
                break;
        }
        ImGui.Dummy(Ui.S(0, 4));
    }

    private void DrawGeneralSettings()
    {
        var langs = new[] { T("Same as Dalamud", "Igual que Dalamud") }.Concat(Text.Languages.Select(l => l.Name)).ToArray();
        var li = Cfg.Language.Length == 0 ? 0 : Array.FindIndex(Text.Languages, l => l.Code == Cfg.Language) + 1;
        if (ImGui.Combo(Field(T("Language", "Idioma")), ref li, langs, langs.Length))
        {
            Cfg.Language = li <= 0 ? string.Empty : Text.Languages[li - 1].Code;
            plugin.SaveConfig();
        }
        PluginTheme.DrawSettings(Text.Code(Text.Language), plugin.SaveConfig, label => Field(label));
        var still = Cfg.ReduceMotion;
        if (ImGui.Checkbox(T("Reduce motion", "Reducir el movimiento"), ref still))
        {
            Cfg.ReduceMotion = still;
            plugin.SaveConfig();
        }
        Ui.Tooltip(T("Busy signs stop spinning and the tour's highlight stops pulsing.",
                     "Los indicadores de trabajo dejan de girar y el resaltado del tour deja de parpadear."));
        DownloadFontsOption();
    }

    private void DrawViewSettings()
    {
        Ui.Section(T("Texture view", "Vista de textura"), FontAwesomeIcon.Image, true);
        DrawGridOptions();
        DrawSnapOption();
        Ui.Section(T("3D view", "Vista 3D"), FontAwesomeIcon.Cube);
        DrawLookOptions();
        Ui.Section(T("Brush", "Pincel"), FontAwesomeIcon.PaintBrush);
        DrawCursorColor();
        Ui.Section(T("Panels", "Paneles"), FontAwesomeIcon.Columns);
        if (Ui.Button(FontAwesomeIcon.Undo, T("Panels back to their size", "Paneles a su tamaño original"),
                      tooltip: T("Drag the lines between the panels to make them wider or narrower.", "Arrastra las líneas entre los paneles para ensancharlos o estrecharlos.")))
        {
            Cfg.LayersPanelWidth = Configuration.DefaultLayersWidth;
            Cfg.InspectorWidth = Configuration.DefaultInspectorWidth;
            plugin.SaveConfig();
        }
    }

    private void DrawCursorColor()
    {
        var reset = Cfg.BrushCursorColor != Configuration.DefaultBrushCursorColor;
        var colour = Cfg.BrushCursorColor;
        if (ImGui.ColorEdit3(Field(T("Cursor colour", "Color del cursor"), reset ? Ui.IconButtonWidth(FontAwesomeIcon.Undo) + S(4) : 0), ref colour, ImGuiColorEditFlags.DisplayHex))
            Cfg.BrushCursorColor = colour;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Ui.Tooltip(T("The circle and the cross that show where the brush is. Choose one that stands out on your character's skin.",
                     "El círculo y la cruz que muestran dónde está el pincel. Elige uno que destaque sobre la piel de tu personaje."));
        if (!reset)
            return;
        ImGui.SameLine(0, S(4));
        if (Ui.GhostButton("cursorReset", FontAwesomeIcon.Undo, T("Back to neon green", "Volver al verde neón")))
        {
            Cfg.BrushCursorColor = Configuration.DefaultBrushCursorColor;
            plugin.SaveConfig();
        }
    }

    private void DrawTextureSettings()
    {
        Ui.Section(T("Size of the textures", "Tamaño de las texturas"), FontAwesomeIcon.Expand, true);
        DrawTextureSize();
        Ui.Hint(T("New paint layers are made at this size too.", "Las capas de pintura nuevas también se crean a este tamaño."));

        Ui.Section(T("Normal maps", "Normal maps"), FontAwesomeIcon.Mountain);
        var down = Cfg.GameNormalGreenDown;
        if (ImGui.Checkbox(T("Game normal maps: green points down (DirectX)", "Normal maps del juego: el verde apunta abajo (DirectX)"), ref down))
        {
            Cfg.GameNormalGreenDown = down;
            plugin.SaveConfig();
            Ws.Painter.MarkDirty();
        }
        Ui.Tooltip(T("Leave this on unless relief from projected normal maps looks upside down in game.",
                     "Déjalo activado salvo que el relieve de los normal maps proyectados se vea al revés en el juego."));
    }

    private static void DrawShortcutTable()
    {
        var rows = new (string Keys, string What)[]
        {
            ("Ctrl+Z", T("Undo", "Deshacer")),
            ("Ctrl+Y / Ctrl+Shift+Z", T("Redo", "Rehacer")),
            ("Ctrl+S", T("Save as mod", "Guardar como mod")),
            ("Ctrl+D", T("Duplicate the selected layer or group", "Duplicar la capa o el grupo seleccionado")),
            ("Ctrl+C / Ctrl+V", T("Copy and paste layers", "Copiar y pegar capas")),
            (T("Del", "Supr"), T("Delete the selected layer or group", "Borrar la capa o el grupo seleccionado")),
            (T("Arrows (Shift: ×10)", "Flechas (Mayús: ×10)"), T("Nudge the selected flat layer", "Mover un poco la capa plana seleccionada")),
            (T("Arrows (3D, Shift: bigger steps)", "Flechas (3D, Mayús: pasos más grandes)"), T("Slide the selected sticker, without sticking it to the skin", "Desplazar la calcomanía seleccionada, sin pegarla a la piel")),
            (T("Ctrl + arrows (3D)", "Ctrl + flechas (3D)"), T("Tilt the sticker", "Inclinar la calcomanía")),
            (T("Alt + arrows (3D)", "Alt + flechas (3D)"), T("Turn (left/right) · size (up/down)", "Girar (izquierda/derecha) · tamaño (arriba/abajo)")),
            (T("Page Up / Page Down (3D)", "Re Pág / Av Pág (3D)"), T("Out of / into the skin", "Fuera de / dentro de la piel")),
            (T("Alt + drag (3D)", "Alt + arrastrar (3D)"), T("Move the sticker without sticking it to the skin", "Mover la calcomanía sin pegarla a la piel")),
            ("V / E / B", T("Move · Eraser · Brush", "Mover · Borrador · Pincel")),
            ("S / R", T("Smudge · Blur", "Difuminar · Desenfocar")),
            ("T", T("Write: a new text, or the selected one", "Escribir: un texto nuevo, o el seleccionado")),
            ("+ / −    ] / [", T("Brush size", "Tamaño del pincel")),
            ("M", T("Mirror strokes (the other side too)", "Trazos en espejo (también el otro lado)")),
            ("G", T("Show or hide the UV layout on the texture", "Mostrar u ocultar el mapa UV sobre la textura")),
            ("Tab", T("Texture ↔ 3D view", "Textura ↔ vista 3D")),
            (T("Alt (dragging)", "Alt (arrastrando)"), T("Move without snapping", "Mover sin ajustar")),
            (T("Shift (turning)", "Mayús (girando)"), T("Steps of 15°", "Pasos de 15°")),
            (T("Ctrl / Alt + wheel (3D)", "Ctrl / Alt + rueda (3D)"), T("Size / turn the layer", "Tamaño / giro de la capa")),
            ("Esc", T("Leave the brush, or close the menu or window", "Soltar el pincel, o cerrar el menú o la ventana")),
        };
        ImGui.TextColored(Muted, T("They work with the mouse over Body Studio. With the mouse outside, the keys are the game's.",
                                   "Funcionan con el ratón sobre Body Studio. Con el ratón fuera, las teclas son del juego."));
        ImGui.Spacing();
        using var table = ImRaii.Table("##keys", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
        if (!table)
            return;
        foreach (var (keys, what) in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Ui.Accent, keys);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(what);
        }
    }
}
