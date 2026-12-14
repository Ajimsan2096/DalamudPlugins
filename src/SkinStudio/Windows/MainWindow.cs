using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SkinStudio.Core;
using SkinStudio.Services;
using SkinStudio.Tutorial;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The studio: the skins of your body on the left with the layers placed on them, the selected skin's texture in the
/// middle (with its UV layout) where layers are moved, scaled and turned with the mouse.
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

    private static float S(float px) => px * ImGuiHelpers.GlobalScale;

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
        ImGui.Separator();

        var leftWidth = S(330);
        using (var left = Dalamud.Interface.Utility.Raii.ImRaii.Child("##left", new Vector2(leftWidth, 0), false))
        {
            if (left)
                DrawLeft();
        }
        ImGui.SameLine();
        using (var right = Dalamud.Interface.Utility.Raii.ImRaii.Child("##canvas", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (right)
            {
                var tabs = ImGui.GetCursorScreenPos();
                DrawViewTabs();
                Spot("view.tabs", tabs);
                using (var inner = Dalamud.Interface.Utility.Raii.ImRaii.Child("##view", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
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
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Sync, T("Read my body", "Leer mi cuerpo")) && !Ws.Scanning)
            Ws.Rescan();
        Tut.Anchor("header.read");
        Tooltip(T("Reads the body your character shows now: take off your gear (or wear your body mod's smallclothes) to get the whole body.",
                  "Lee el cuerpo que tu personaje muestra ahora: quítate el equipo (o ponte la ropa interior de tu mod de cuerpo) para tener el cuerpo entero."));
        ImGui.SameLine();
        var liveStart = ImGui.GetCursorScreenPos();
        var live = Cfg.LivePreview;
        if (ImGui.Checkbox(T("Live preview on my character", "Vista previa en mi personaje"), ref live))
        {
            Cfg.LivePreview = live;
            plugin.SaveConfig();
            if (live)
                Ws.MarkDirty();
            else
                Ws.StopPreview();
        }
        Tooltip(T("Shows the result on your character with a temporary Penumbra mod. Nothing is installed; it goes away when you turn this off or close the game. Sync plugins may share it while it is on.",
                  "Muestra el resultado en tu personaje con un mod temporal de Penumbra. No se instala nada; se quita al desactivar esto o cerrar el juego. Los plugins de sincronización pueden compartirlo mientras está activo."));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(110));
        var sizes = new[] { T("Full size", "Tamaño completo"), T("Half size", "Mitad"), T("Quarter size", "Un cuarto") };
        var idx = Cfg.PreviewDivisor switch { 1 => 0, 4 => 2, _ => 1 };
        if (ImGui.Combo("##previewSize", ref idx, sizes, sizes.Length))
        {
            Cfg.PreviewDivisor = idx switch { 0 => 1, 2 => 4, _ => 2 };
            plugin.SaveConfig();
            Ws.MarkDirty();
        }
        Tut.AnchorRect("header.live", liveStart, ImGui.GetItemRectMax());
        Tooltip(T("Size of the preview textures: smaller ones update faster. The saved mod is always full size.",
                  "Tamaño de las texturas de la vista previa: las pequeñas se actualizan antes. El mod guardado siempre va a tamaño completo."));

        ImGui.SameLine();
        var right = ImGui.GetContentRegionAvail().X;
        var saveText = T("Save as mod…", "Guardar como mod…");
        var settingsW = ImGui.GetFrameHeight();
        var saveW = ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Save, saveText);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + right - saveW - settingsW * 2 - spacing * 2);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.GraduationCap))
            Tut.Start();
        Tooltip("Guided tour: every part of Skin Studio, step by step.");
        ImGui.SameLine();
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(plugin.Exporter.Saving || Ws.Scan == null || !Cfg.Layers.Any()))
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Save, saveText))
                ImGui.OpenPopup("##save");
        Tut.Anchor("header.save");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Cog))
            ImGui.OpenPopup("##settings");
        Tut.Anchor("header.settings");
        Tooltip(T("Settings", "Ajustes"));
        DrawSavePopup();
        DrawSettingsPopup();

        // Status line
        if (!penumbra)
            ImGui.TextColored(Red, T("Penumbra is not loaded: Skin Studio needs it to read your body and to preview and save.",
                                     "Penumbra no está cargado: Skin Studio lo necesita para leer tu cuerpo, la vista previa y guardar."));
        else if (Ws.Scanning)
            ImGui.TextColored(Muted, T("Reading your body…", "Leyendo tu cuerpo…"));
        else if (Ws.ScanError != null)
            ImGui.TextColored(Red, Ws.ScanError);
        else if (Ws.Scan is { } scan)
        {
            var statusStart = ImGui.GetCursorScreenPos();
            ImGui.TextColored(Muted, TF("Collection: {0} · {1} skin(s)", "Colección: {0} · {1} piel(es)", scan.CollectionName, scan.Groups.Count));
            if (scan.Notes.Count > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Orange, TF("· {0} file(s) could not be read", "· {0} archivo(s) no se pudieron leer", scan.Notes.Count));
                Tooltip(string.Join("\n", scan.Notes.Take(15)));
            }
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Copy details", "Copiar detalles")))
            {
                ImGui.SetClipboardText(string.Join("\n", scan.Details));
                Plugin.Notify(T("Details of the reading copied: paste them where you report the problem.",
                                "Detalles de la lectura copiados: pégalos donde informes del problema."), false);
            }
            Tooltip(T("Copies what was read from each model and material and why each part was kept or left out.",
                      "Copia lo que se leyó de cada modelo y material y por qué se usó o se dejó fuera cada parte."));
            Tut.AnchorRect("header.status", statusStart, ImGui.GetItemRectMax());
        }
        var extra = plugin.Exporter.Status ?? Ws.BakeError ?? Ws.PreviewError;
        if (Ws.Baking || extra != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Ws.BakeError != null || Ws.PreviewError != null ? Orange : Muted,
                              Ws.Baking ? T("· painting…", "· pintando…") : "· " + extra);
        }
    }

    private void DrawSavePopup()
    {
        if (!ImGui.BeginPopup("##save"))
            return;
        ImGui.TextUnformatted(T("Save as a Penumbra mod", "Guardar como mod de Penumbra"));
        ImGui.Separator();
        var name = Cfg.ModName;
        ImGui.SetNextItemWidth(S(260));
        if (ImGui.InputText(T("Name", "Nombre"), ref name, 100))
            Cfg.ModName = name;
        var author = Cfg.ModAuthor;
        ImGui.SetNextItemWidth(S(260));
        if (ImGui.InputText(T("Author", "Autor"), ref author, 100))
            Cfg.ModAuthor = author;
        var enable = Cfg.EnableAfterSave;
        if (ImGui.Checkbox(T("Enable it in my collection, above my other mods", "Activarlo en mi colección, por encima de mis otros mods"), ref enable))
            Cfg.EnableAfterSave = enable;
        var pmp = Cfg.PmpFolder.Length > 0;
        if (ImGui.Checkbox(T("Also make a .pmp file to share", "Crear también un archivo .pmp para compartir"), ref pmp))
            Cfg.PmpFolder = pmp ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : string.Empty;
        if (pmp)
        {
            ImGui.TextColored(Muted, Cfg.PmpFolder);
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Change…", "Cambiar…")))
                fileDialog.OpenFolderDialog(T("Folder for the .pmp", "Carpeta para el .pmp"), (ok, folder) =>
                {
                    if (ok)
                        Cfg.PmpFolder = folder;
                }, Cfg.PmpFolder, true);
        }
        ImGui.TextColored(Muted, T("Saving again with the same name updates that mod.", "Guardar otra vez con el mismo nombre actualiza ese mod."));
        if (ImGui.Button(T("Save", "Guardar")))
        {
            plugin.SaveConfig();
            _ = plugin.Exporter.Save();
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrawSettingsPopup()
    {
        if (!ImGui.BeginPopup("##settings"))
            return;
        var langs = new[] { T("Same as Dalamud", "Igual que Dalamud"), "English", "Español" };
        var li = Cfg.Language switch { "en" => 1, "es" => 2, _ => 0 };
        ImGui.SetNextItemWidth(S(180));
        if (ImGui.Combo(T("Language", "Idioma"), ref li, langs, langs.Length))
        {
            Cfg.Language = li switch { 1 => "en", 2 => "es", _ => string.Empty };
            plugin.SaveConfig();
        }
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
        Tooltip(T("While dragging on the flat texture, layers snap to the texture's edges and centre and to other layers. Hold Alt to drag freely.",
                  "Al arrastrar sobre la textura plana, las capas se ajustan a los bordes y al centro de la textura y a otras capas. Mantén Alt para moverlas libremente."));
        var down = Cfg.GameNormalGreenDown;
        if (ImGui.Checkbox(T("Game normal maps: green points down (DirectX)", "Normal maps del juego: el verde apunta abajo (DirectX)"), ref down))
        {
            Cfg.GameNormalGreenDown = down;
            plugin.SaveConfig();
            Ws.MarkDirty();
        }
        Tooltip(T("Leave this on unless relief from projected normal maps looks upside down in game.",
                  "Déjalo activado salvo que el relieve de los normal maps proyectados se vea al revés en el juego."));
        ImGui.Separator();
        if (ImGui.Button("Start the guided tour"))
        {
            ImGui.CloseCurrentPopup();
            Tut.Start();
        }
        ImGui.EndPopup();
    }

    // ------------------------------------------------------------------ shortcuts and helpers

    private void Shortcuts()
    {
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) || ImGui.GetIO().WantTextInput)
            return;
        var ctrl = ImGui.GetIO().KeyCtrl;
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Z))
            Undo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Y))
            Redo();
        else if (ImGui.IsKeyPressed(ImGuiKey.Delete) && SelectedLayer is { } l)
            DeleteLayer(l);
        else if (!ctrl && !ImGui.GetIO().KeyAlt)
            BrushShortcuts();
    }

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
        Ws.Save();
    }

    /// <summary>Call before a change to the layers, so it can be undone.</summary>
    private void Remember() => history.Push(Cfg.Layers);

    private Layer? SelectedLayer => selectedLayer is { } id ? Cfg.Layers.FirstOrDefault(l => l.Id == id) : null;

    public static readonly Vector4 Red = new(1f, 0.47f, 0.47f, 1f);
    public static readonly Vector4 Orange = new(1f, 0.72f, 0.35f, 1f);
    public static readonly Vector4 Accent = new(0.55f, 0.66f, 1f, 1f);

    private static Vector4 Muted
    {
        get
        {
            var t = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            return t with { W = t.W * 0.65f };
        }
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }
}
