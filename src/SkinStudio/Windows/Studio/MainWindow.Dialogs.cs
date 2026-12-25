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
    private bool saveShown;
    private (string Name, string Root, string Folder, bool Existing)? saveTarget;

    private void DrawSavePopup()
    {
        ImGui.SetNextWindowSizeConstraints(new Vector2(S(380), 0), new Vector2(S(520), float.MaxValue));
        if (!ImGui.BeginPopup("##save"))
        {
            if (saveShown)
                plugin.SaveConfig();
            saveShown = false;
            return;
        }
        saveShown = true;
        Ui.Section(T("Save as a Penumbra mod", "Guardar como mod de Penumbra"), FontAwesomeIcon.Save, true);
        var w = S(260);
        var name = Cfg.ModName;
        ImGui.SetNextItemWidth(w);
        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
            saveTarget = null;
        }
        if (ImGui.InputTextWithHint(T("Name", "Nombre"), T("My skin", "Mi piel"), ref name, 100))
            Cfg.ModName = name;
        var enter = ImGui.IsItemDeactivated() && EnterPressed();
        var author = Cfg.ModAuthor;
        ImGui.SetNextItemWidth(w);
        if (ImGui.InputTextWithHint(T("Author", "Autor"), T("optional", "opcional"), ref author, 100))
            Cfg.ModAuthor = author;
        enter |= ImGui.IsItemDeactivated() && EnterPressed();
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
                ImGui.TextColored(Ui.Muted, Cfg.PmpFolder);
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Change…", "Cambiar…")))
                    fileDialog.OpenFolderDialog(T("Folder for the .pmp", "Carpeta para el .pmp"), (ok, folder) =>
                    {
                        if (ok)
                            Cfg.PmpFolder = folder;
                        openSave = true;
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
            Ui.Status(TF("{0} hidden layer(s) will not be painted.", "{0} capa(s) oculta(s) no se pintarán.", hidden), StatusKind.Warning);
        var broken = Layers.Count(l => l.Visible && l.NeedsPicture && l.Image == null);
        if (broken > 0)
            Ui.Status(TF("{0} layer(s) without a picture will not be painted.", "{0} capa(s) sin imagen no se pintarán.", broken), StatusKind.Warning);
        DrawSaveTarget();
        ImGui.Spacing();
        var saving = plugin.Exporter.Saving;
        bool save;
        using (ImRaii.Disabled(saving))
            save = Ui.Button(FontAwesomeIcon.Save, T("Save", "Guardar"), true, T("Enter saves too.", "Enter también guarda."));
        if (!saving && (save || enter || EnterPressed() && !ImGui.GetIO().WantTextInput))
        {
            _ = plugin.Exporter.Save();
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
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

    private void DrawSettingsPopup()
    {
        if (!ImGui.BeginPopup("##settings"))
            return;
        Ui.Section(T("Interface", "Interfaz"), FontAwesomeIcon.Language, true);
        var langs = new[] { T("Same as Dalamud", "Igual que Dalamud") }.Concat(Text.Languages.Select(l => l.Name)).ToArray();
        var li = Cfg.Language.Length == 0 ? 0 : Array.FindIndex(Text.Languages, l => l.Code == Cfg.Language) + 1;
        ImGui.SetNextItemWidth(Math.Max(S(180), langs.Max(l => ImGui.CalcTextSize(l).X) + ImGui.GetFrameHeight() + ImGui.GetStyle().FramePadding.X * 2));
        if (ImGui.Combo(T("Language", "Idioma"), ref li, langs, langs.Length))
        {
            Cfg.Language = li <= 0 ? string.Empty : Text.Languages[li - 1].Code;
            plugin.SaveConfig();
        }
        PluginTheme.DrawSettings(Text.Code(Text.Language), plugin.SaveConfig);
        var still = Cfg.ReduceMotion;
        if (ImGui.Checkbox(T("Reduce motion", "Reducir el movimiento"), ref still))
        {
            Cfg.ReduceMotion = still;
            plugin.SaveConfig();
        }
        Ui.Tooltip(T("Busy signs stop spinning and the tour's highlight stops pulsing.",
                     "Los indicadores de trabajo dejan de girar y el resaltado del tour deja de parpadear."));

        Ui.Section(T("Texture view", "Vista de textura"), FontAwesomeIcon.Image);
        var wire = Cfg.ShowWireframe;
        if (ImGui.Checkbox(T("Show the UV layout on the texture", "Mostrar el mapa UV sobre la textura"), ref wire))
        {
            Cfg.ShowWireframe = wire;
            plugin.SaveConfig();
        }
        var snap = Cfg.Snap;
        if (ImGui.Checkbox(T("Snap layers into place on the texture", "Ajustar las capas a su sitio en la textura"), ref snap))
        {
            Cfg.Snap = snap;
            plugin.SaveConfig();
        }
        Ui.Tooltip(T("While dragging on the flat texture, layers snap to the texture's edges and centre and to other layers. Hold Alt to drag freely.",
                     "Al arrastrar sobre la textura plana, las capas se ajustan a los bordes y al centro de la textura y a otras capas. Mantén Alt para moverlas libremente."));

        Ui.Section(T("Quality", "Calidad"), FontAwesomeIcon.Expand);
        var sharp = Cfg.SharpTextures;
        if (ImGui.Checkbox(T("Sharp textures (paint small ones enlarged, up to 4096)", "Texturas nítidas (pintar las pequeñas ampliadas, hasta 4096)"), ref sharp))
        {
            Cfg.SharpTextures = sharp;
            plugin.SaveConfig();
            Ws.Painter.MarkDirty();
        }
        Ui.Tooltip(T("Many skin textures are small for a tattoo (a face's is often 1024×2048, its normal map 512×1024): what is painted on them looks soft in game. With this on, each texture is painted at double size until it reaches 4096, so layers come out sharp; the skin itself looks as before. Bigger files and slower painting; new paint layers are made at that size too.",
                     "Muchas texturas de piel son pequeñas para un tatuaje (la de una cara suele ser 1024×2048, su normal map 512×1024): lo que se pinta en ellas se ve borroso en el juego. Con esto activado, cada textura se pinta al doble de tamaño hasta llegar a 4096, así las capas salen nítidas; la piel en sí se ve como antes. Archivos más grandes y pintado más lento; las capas de pintura nuevas también se crean a ese tamaño."));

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

        Ui.Section(T("Help", "Ayuda"), FontAwesomeIcon.GraduationCap);
        if (Ui.Button(FontAwesomeIcon.Play, T("Start the guided tour", "Empezar la visita guiada")))
        {
            ImGui.CloseCurrentPopup();
            Tut.Start();
        }
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.Gift, T("What's new", "Novedades")))
        {
            ImGui.CloseCurrentPopup();
            plugin.ShowChangelog();
        }
        Ui.Tooltip(T("What changed in the latest versions (also /bodystudio changelog).", "Qué ha cambiado en las últimas versiones (también /bodystudio changelog)."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.Keyboard, T("Shortcuts", "Atajos")))
            ImGui.OpenPopup("##keys");
        if (ImGui.BeginPopup("##keys"))
        {
            DrawShortcutTable();
            ImGui.EndPopup();
        }
        ImGui.EndPopup();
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
            ("[ / ]", T("Brush size", "Tamaño del pincel")),
            ("M", T("Mirror strokes (the other side too)", "Trazos en espejo (también el otro lado)")),
            ("G", T("Show or hide the UV layout on the texture", "Mostrar u ocultar el mapa UV sobre la textura")),
            ("Tab", T("Texture ↔ 3D view", "Textura ↔ vista 3D")),
            (T("Alt (dragging)", "Alt (arrastrando)"), T("Move without snapping", "Mover sin ajustar")),
            (T("Shift (turning)", "Mayús (girando)"), T("Steps of 15°", "Pasos de 15°")),
            (T("Ctrl / Alt + wheel (3D)", "Ctrl / Alt + rueda (3D)"), T("Size / turn the layer", "Tamaño / giro de la capa")),
        };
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
