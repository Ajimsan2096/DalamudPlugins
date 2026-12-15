using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SkinStudio.Core;
using SkinStudio.Services;
using SkinStudio.Tutorial;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The studio: a toolbar (read the body, project, live preview, tour, settings, save) with a status line under it;
/// the skins of your body on the left with the layers placed on them and the selected layer's settings; the canvas on
/// the right, either the selected skin's texture (with its UV layout) or the body in 3D.
/// </summary>
internal sealed partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private readonly FileDialogManager fileDialog = new();
    private readonly UndoStack history = new();
    private Guid? selectedLayer;
    private string? selectedGroup;
    private bool scannedOnce;

    public MainWindow(Plugin plugin) : base("Skin Studio###SkinStudioMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(900, 560), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
        Size = new Vector2(1250, 780);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
        DisposeCanvas();
        DisposeBody3D();
    }

    private Workspace Ws => plugin.Workspace;
    private Configuration Cfg => plugin.Configuration;

    private static float S(float px) => Ui.S(px);

    private TutorialService Tut => plugin.Tutorial;

    /// <summary>For the guided tour: whether the 3D view is open.</summary>
    internal bool BodyViewShown => view == View.Body;

    /// <summary>For the guided tour: shows the view a step needs.</summary>
    internal void ShowForTour(TourView v)
    {
        if (v == TourView.Texture)
            view = View.Texture;
        else if (v == TourView.Body)
            view = View.Body;
    }

    /// <summary>Tells the tour where a part of the window is: from <paramref name="start"/> down to the last item, the full width.</summary>
    private void Spot(string key, Vector2 start)
    {
        var end = new Vector2(ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X, ImGui.GetItemRectMax().Y);
        Tut.AnchorRect(key, start, end);
    }

    public override void OnOpen()
    {
        if (!scannedOnce)
        {
            scannedOnce = true;
            Ws.Rescan();
        }
    }

    public override void Draw()
    {
        Tut.AnchorWindow(TutorialService.WindowKey);
        fileDialog.Draw();
        Shortcuts();
        DrawHeader();
        SaveWheelEdits();

        var leftWidth = S(340);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.30f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(8, 8)))
        using (var left = ImRaii.Child("##left", new Vector2(leftWidth, 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (left)
                DrawLeft();
        }
        ImGui.SameLine();
        using (var right = ImRaii.Child("##canvas", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (right)
            {
                var tabs = ImGui.GetCursorScreenPos();
                DrawViewTabs();
                Spot("view.tabs", tabs);
                using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
                using (var inner = ImRaii.Child("##view", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                {
                    if (inner)
                    {
                        if (view == View.Body)
                            DrawBody3D();
                        else
                            DrawCanvas();
                    }
                }
                if (Ws.Scan != null)
                    Tut.Anchor(view == View.Body ? "view.body" : "view.canvas");
            }
        }
    }

    // ------------------------------------------------------------------ header

    private void DrawHeader()
    {
        var penumbra = plugin.Penumbra.Available;
        var firstRead = Ws.Scan == null;
        using (ImRaii.Disabled(Ws.Scanning || !penumbra))
            if (Ui.Button(FontAwesomeIcon.Sync, Ws.Scan == null ? T("Read my body", "Leer mi cuerpo") : T("Read again", "Volver a leer"), firstRead))
                Ws.Rescan();
        Tut.Anchor("header.read");
        Ui.Tooltip(T("Reads the body your character shows now: take off your gear (or wear your body mod's smallclothes) to get the whole body. Read again after changing body mod or skin textures.",
                     "Lee el cuerpo que tu personaje muestra ahora: quítate el equipo (o ponte la ropa interior de tu mod de cuerpo) para tener el cuerpo entero. Vuelve a leerlo al cambiar de mod de cuerpo o de texturas de piel."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.FolderOpen, T("Project", "Proyecto")))
            ImGui.OpenPopup("##project");
        Tut.Anchor("header.project");
        Ui.Tooltip(T("Start a new project, or open one saved in a mod to keep working on it.",
                     "Empieza un proyecto nuevo, o abre uno guardado en un mod para seguir con él."));
        DrawProjectPopups();

        ImGui.SameLine();
        ImGui.TextColored(Ui.Muted, "|");
        ImGui.SameLine();
        var liveStart = ImGui.GetCursorScreenPos();
        var live = Cfg.LivePreview;
        if (ImGui.Checkbox(T("Live preview", "Vista previa"), ref live))
        {
            Cfg.LivePreview = live;
            plugin.SaveConfig();
            if (live)
                Ws.MarkDirty();
            else
                Ws.StopPreview();
        }
        Ui.Tooltip(T("Shows the result on your character with a temporary Penumbra mod. Nothing is installed; it goes away when you turn this off or close the game. Sync plugins may share it while it is on.",
                     "Muestra el resultado en tu personaje con un mod temporal de Penumbra. No se instala nada; se quita al desactivar esto o cerrar el juego. Los plugins de sincronización pueden compartirlo mientras está activo."));
        ImGui.SameLine();
        if (Ws.PreviewActive)
        {
            Ui.Chip(T("on", "activa"), Ui.Success, FontAwesomeIcon.Eye, T("The preview is on your character now.", "La vista previa está ahora en tu personaje."));
            ImGui.SameLine();
        }
        using (ImRaii.Disabled(!Cfg.LivePreview))
        {
            ImGui.SetNextItemWidth(S(110));
            var sizes = new[] { T("Full size", "Tamaño completo"), T("Half size", "Mitad"), T("Quarter size", "Un cuarto") };
            var idx = Cfg.PreviewDivisor switch { 1 => 0, 4 => 2, _ => 1 };
            if (ImGui.Combo("##previewSize", ref idx, sizes, sizes.Length))
            {
                Cfg.PreviewDivisor = idx switch { 0 => 1, 2 => 4, _ => 2 };
                plugin.SaveConfig();
                Ws.MarkDirty();
            }
        }
        Tut.AnchorRect("header.live", liveStart, ImGui.GetItemRectMax());
        Ui.Tooltip(T("Size of the preview textures: smaller ones update faster. The saved mod is always full size.",
                     "Tamaño de las texturas de la vista previa: las pequeñas se actualizan antes. El mod guardado siempre va a tamaño completo."));

        // Right side: tour, settings, save (the primary action).
        var saveText = T("Save as mod", "Guardar como mod");
        var iconW = Ui.IconButtonWidth(FontAwesomeIcon.GraduationCap);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        Ui.AlignRight(iconW * 2 + spacing * 2 + Ui.ButtonWidth(FontAwesomeIcon.Save, saveText));
        if (Ui.IconButton("tour", FontAwesomeIcon.GraduationCap, T("Guided tour: every part of Skin Studio, step by step.", "Visita guiada: cada parte de Skin Studio, paso a paso.")))
            Tut.Start();
        ImGui.SameLine();
        if (Ui.IconButton("settings", FontAwesomeIcon.Cog, T("Settings", "Ajustes")))
            ImGui.OpenPopup("##settings");
        Tut.Anchor("header.settings");
        ImGui.SameLine();
        var canSave = !plugin.Exporter.Saving && Ws.Scan != null && Cfg.Layers.Any(l => l.Visible);
        using (ImRaii.Disabled(!canSave))
            if (Ui.Button(FontAwesomeIcon.Save, saveText, true))
                ImGui.OpenPopup("##save");
        Tut.Anchor("header.save");
        Ui.Tooltip(canSave
            ? T("Save the result as a Penumbra mod (Ctrl+S).", "Guarda el resultado como mod de Penumbra (Ctrl+S).")
            : plugin.Exporter.Saving ? T("Saving…", "Guardando…")
            : Ws.Scan == null ? T("Read your body first.", "Primero lee tu cuerpo.")
            : T("Add a visible layer first.", "Primero añade una capa visible."));
        DrawSavePopup();
        DrawSettingsPopup();

        DrawStatusLine(penumbra);
        ImGui.Dummy(Ui.S(0, 2));
    }

    /// <summary>One line under the toolbar: what Skin Studio is doing or what went wrong, with an icon.</summary>
    private void DrawStatusLine(bool penumbra)
    {
        if (!penumbra)
        {
            Ui.Status(T("Penumbra is not loaded: Skin Studio needs it to read your body and to preview and save.",
                        "Penumbra no está cargado: Skin Studio lo necesita para leer tu cuerpo, la vista previa y guardar."), StatusKind.Error);
            return;
        }
        if (Ws.Scanning)
            Ui.Status(T("Reading your body…", "Leyendo tu cuerpo…"), StatusKind.Busy);
        else if (Ws.ScanError != null)
            Ui.Status(Ws.ScanError, StatusKind.Error);
        else if (Ws.Scan is { } scan)
        {
            var statusStart = ImGui.GetCursorScreenPos();
            Ui.Chip(scan.CollectionName, Ui.Accent, FontAwesomeIcon.LayerGroup, T("The Penumbra collection your character uses: the preview and the saved mod go there.",
                                                                                   "La colección de Penumbra que usa tu personaje: la vista previa y el mod guardado van ahí."));
            ImGui.SameLine();
            Ui.Chip(TF("{0} skin(s)", "{0} piel(es)", scan.Groups.Count), Ui.Accent, FontAwesomeIcon.User);
            if (scan.Notes.Count > 0)
            {
                ImGui.SameLine();
                Ui.Chip(TF("{0} file(s) could not be read", "{0} archivo(s) no se pudieron leer", scan.Notes.Count), Ui.Warning, FontAwesomeIcon.ExclamationTriangle,
                        string.Join("\n", scan.Notes.Take(15)));
            }
            ImGui.SameLine();
            if (Ui.GhostButton("copyDetails", FontAwesomeIcon.Clipboard,
                               T("Copy details of the reading: what was read from each model and material and why each part was kept or left out. Paste them when you report a problem.",
                                 "Copiar los detalles de la lectura: qué se leyó de cada modelo y material y por qué se usó o se dejó fuera cada parte. Pégalos al informar de un problema.")))
            {
                ImGui.SetClipboardText(string.Join("\n", scan.Details));
                Plugin.Notify(T("Details of the reading copied: paste them where you report the problem.",
                                "Detalles de la lectura copiados: pégalos donde informes del problema."), false);
            }
            Tut.AnchorRect("header.status", statusStart, ImGui.GetItemRectMax());
        }
        else
            Ui.Status(T("Press “Read my body” to start.", "Pulsa “Leer mi cuerpo” para empezar."), StatusKind.Info);

        // What is happening now, on the right of the same line.
        var exporter = plugin.Exporter;
        if (exporter.Saving && exporter.Status != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Ui.Muted, "·");
            ImGui.SameLine();
            ImGui.ProgressBar(exporter.Progress, new Vector2(S(90), ImGui.GetTextLineHeight()), string.Empty);
            ImGui.SameLine();
            Ui.Status(exporter.Status, StatusKind.Busy);
        }
        else if (exporter.Status != null)
        {
            ImGui.SameLine();
            Ui.Status(exporter.Status, exporter.StatusIsError ? StatusKind.Error : StatusKind.Success);
        }
        else if ((Ws.BakeError ?? Ws.PreviewError) is { } problem)
        {
            ImGui.SameLine();
            Ui.Status(problem, StatusKind.Warning);
        }
        else if (Ws.Baking)
        {
            ImGui.SameLine();
            Ui.Status(T("painting…", "pintando…"), StatusKind.Busy);
        }
    }

    private void DrawSavePopup()
    {
        ImGui.SetNextWindowSizeConstraints(new Vector2(S(380), 0), new Vector2(S(520), float.MaxValue));
        if (!ImGui.BeginPopup("##save"))
            return;
        Ui.Section(T("Save as a Penumbra mod", "Guardar como mod de Penumbra"), FontAwesomeIcon.Save, true);
        var w = S(260);
        var name = Cfg.ModName;
        ImGui.SetNextItemWidth(w);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        if (ImGui.InputTextWithHint(T("Name", "Nombre"), T("My skin", "Mi piel"), ref name, 100))
            Cfg.ModName = name;
        var author = Cfg.ModAuthor;
        ImGui.SetNextItemWidth(w);
        if (ImGui.InputTextWithHint(T("Author", "Autor"), T("optional", "opcional"), ref author, 100))
            Cfg.ModAuthor = author;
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
                        {
                            Cfg.PmpFolder = folder;
                            plugin.SaveConfig();
                        }
                    }, Cfg.PmpFolder, true);
            }
        }
        var hidden = Cfg.Layers.Count(l => !l.Visible);
        if (hidden > 0)
            Ui.Status(TF("{0} hidden layer(s) will not be painted.", "{0} capa(s) oculta(s) no se pintarán.", hidden), StatusKind.Warning);
        var broken = Cfg.Layers.Count(l => l.Visible && l.Image == null);
        if (broken > 0)
            Ui.Status(TF("{0} layer(s) without a picture will not be painted.", "{0} capa(s) sin imagen no se pintarán.", broken), StatusKind.Warning);
        var same = Cfg.LastSavedFolder.Length > 0 && string.Equals(Cfg.LastSavedFolder, (Cfg.ModName.Trim().Length > 0 ? Cfg.ModName.Trim() : "Skin Studio"), StringComparison.OrdinalIgnoreCase);
        Ui.Status(same ? T("This name updates the mod you saved before.", "Este nombre actualiza el mod que guardaste antes.")
                       : T("Saving again with the same name updates that mod.", "Guardar otra vez con el mismo nombre actualiza ese mod."), StatusKind.Info);
        ImGui.Spacing();
        if (Ui.Button(FontAwesomeIcon.Save, T("Save", "Guardar"), true) || ImGui.IsKeyPressed(ImGuiKey.Enter) && !ImGui.GetIO().WantTextInput)
        {
            plugin.SaveConfig();
            _ = plugin.Exporter.Save();
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
        {
            plugin.SaveConfig();
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrawSettingsPopup()
    {
        if (!ImGui.BeginPopup("##settings"))
            return;
        Ui.Section(T("Interface", "Interfaz"), FontAwesomeIcon.Language, true);
        var langs = new[] { T("Same as Dalamud", "Igual que Dalamud"), "English", "Español" };
        var li = Cfg.Language switch { "en" => 1, "es" => 2, _ => 0 };
        ImGui.SetNextItemWidth(S(180));
        if (ImGui.Combo(T("Language", "Idioma"), ref li, langs, langs.Length))
        {
            Cfg.Language = li switch { 1 => "en", 2 => "es", _ => string.Empty };
            plugin.SaveConfig();
        }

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

        Ui.Section(T("Normal maps", "Normal maps"), FontAwesomeIcon.Mountain);
        var down = Cfg.GameNormalGreenDown;
        if (ImGui.Checkbox(T("Game normal maps: green points down (DirectX)", "Normal maps del juego: el verde apunta abajo (DirectX)"), ref down))
        {
            Cfg.GameNormalGreenDown = down;
            plugin.SaveConfig();
            Ws.MarkDirty();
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
            ("Ctrl+D", T("Duplicate the selected layer", "Duplicar la capa seleccionada")),
            (T("Del", "Supr"), T("Delete the selected layer", "Borrar la capa seleccionada")),
            (T("Arrows (Shift: ×10)", "Flechas (Mayús: ×10)"), T("Nudge the selected flat layer", "Mover un poco la capa plana seleccionada")),
            ("V / E / B", T("Move · Eraser · Brush", "Mover · Borrador · Pincel")),
            ("[ / ]", T("Brush size", "Tamaño del pincel")),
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

    // ------------------------------------------------------------------ shortcuts and helpers

    private void Shortcuts()
    {
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) || ImGui.GetIO().WantTextInput)
            return;
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl;
        if (ctrl && io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Z))
            Redo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Z))
            Undo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Y))
            Redo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.S, false))
        {
            if (!plugin.Exporter.Saving && Ws.Scan != null && Cfg.Layers.Any(l => l.Visible))
                ImGui.OpenPopup("##save");
        }
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.D, false) && SelectedLayer is { } dup)
            DuplicateLayer(dup);
        else if (ImGui.IsKeyPressed(ImGuiKey.Delete) && SelectedLayer is { } l)
            DeleteLayer(l);
        else if (!ctrl && ImGui.IsKeyPressed(ImGuiKey.Tab, false))
            view = view == View.Body ? View.Texture : View.Body;
        else if (!ctrl && !io.KeyAlt && !NudgeShortcuts())
            BrushShortcuts();
    }

    /// <summary>Arrow keys move the selected flat layer by a texel or two (Shift: ten times more). One undo step per burst.</summary>
    private bool NudgeShortcuts()
    {
        if (SelectedLayer is not { Mode: PlacementMode.Uv } l || view != View.Texture)
            return false;
        var d = Vector2.Zero;
        if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow)) d.X -= 1;
        if (ImGui.IsKeyPressed(ImGuiKey.RightArrow)) d.X += 1;
        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow)) d.Y -= 1;
        if (ImGui.IsKeyPressed(ImGuiKey.DownArrow)) d.Y += 1;
        if (d == Vector2.Zero)
            return false;
        if (DateTime.UtcNow - lastNudge > TimeSpan.FromSeconds(0.8))
            Remember();
        lastNudge = DateTime.UtcNow;
        l.Center += d * (ImGui.GetIO().KeyShift ? 10f : 1f) / 1024f;
        Ws.MarkDirty();
        pendingWheelSave = true;
        return true;
    }

    private DateTime lastNudge;

    private void Undo()
    {
        if (history.Undo(Cfg.Layers) is { } state)
            ReplaceLayers(state);
    }

    private void Redo()
    {
        if (history.Redo(Cfg.Layers) is { } state)
            ReplaceLayers(state);
    }

    private void ReplaceLayers(System.Collections.Generic.List<Layer> state)
    {
        Cfg.Layers.Clear();
        Cfg.Layers.AddRange(state);
        if (selectedLayer is { } id && Cfg.Layers.All(l => l.Id != id))
            selectedLayer = null;
        Ws.EnsureImages();
        Ws.Save();
    }

    /// <summary>Call before a change to the layers, so it can be undone.</summary>
    private void Remember() => history.Push(Cfg.Layers);

    private Layer? SelectedLayer => selectedLayer is { } id ? Cfg.Layers.FirstOrDefault(l => l.Id == id) : null;

    private static Vector4 Muted => Ui.Muted;

    private static void Tooltip(string text) => Ui.Tooltip(text);
}
