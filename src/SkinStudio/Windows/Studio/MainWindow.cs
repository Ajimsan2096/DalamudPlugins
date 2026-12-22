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
    private string? selectedGroup;
    private bool scannedOnce;

    public MainWindow(Plugin plugin) : base("Body Studio###SkinStudioMain")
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
        DisposeBrushPreview();
        DisposeSigils();
    }

    private Workspace Ws => plugin.Workspace;
    /// <summary>Every change to the layers goes through the editor (undo, repaint and save the same way).</summary>
    private ProjectEditor Ed => Ws.Editor;
    private System.Collections.Generic.IReadOnlyList<Layer> Layers => Ed.Layers;
    private Configuration Cfg => plugin.Configuration;

    private static float S(float px) => Ui.S(px);

    /// <summary>
    /// Width of a slider or field in the left panel: most of the line, leaving room for its label, so it grows with the
    /// panel and longer labels (German, French) are not cut.
    /// </summary>
    private static float FieldWidth => Math.Max(S(110), ImGui.GetContentRegionAvail().X * 0.58f);

    /// <summary>The left panel's width (unscaled pixels, saved): dragged with the bar between it and the canvas.</summary>
    private const float MinLeftWidth = 300f, MaxLeftWidth = 640f;

    /// <summary>Set by Dalamud's settings button or <c>/bodystudio settings</c>: the settings popup opens next frame.</summary>
    private bool openSettings;

    /// <summary>Opens the window with its settings shown (Dalamud's settings button in the plugin list).</summary>
    public void OpenSettings()
    {
        IsOpen = true;
        BringToFront();
        openSettings = true;
    }

    /// <summary>Opens the window (Dalamud's open button), or brings it to the front when it is already open.</summary>
    public void OpenMain()
    {
        IsOpen = true;
        BringToFront();
    }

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

        var leftWidth = S(Math.Clamp(Cfg.LeftPanelWidth, MinLeftWidth, MaxLeftWidth));
        // Never so wide that the canvas has no room left.
        leftWidth = Math.Min(leftWidth, Math.Max(S(MinLeftWidth), ImGui.GetContentRegionAvail().X - S(360)));
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.30f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(8, 8)))
        using (var left = ImRaii.Child("##left", new Vector2(leftWidth, 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (left)
                DrawLeft();
        }
        ImGui.SameLine(0, 0);
        DrawSplitter();
        ImGui.SameLine(0, 0);
        var viewTop = ImGui.GetCursorScreenPos().Y;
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
        PlacePanel(viewTop);
    }

    /// <summary>The bar between the left panel and the canvas: drag it to make the panel wider or narrower, double-click to reset.</summary>
    private void DrawSplitter()
    {
        var width = S(8);
        var height = ImGui.GetContentRegionAvail().Y;
        var pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##splitter", new Vector2(width, Math.Max(height, 1)));
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        if (hovered || active)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
        if (active && ImGui.GetIO().MouseDelta.X != 0)
            Cfg.LeftPanelWidth = Math.Clamp(Cfg.LeftPanelWidth + ImGui.GetIO().MouseDelta.X / Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, MinLeftWidth, MaxLeftWidth);
        if (ImGui.IsItemDeactivated())
            plugin.SaveConfig();
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            Cfg.LeftPanelWidth = Configuration.DefaultLeftPanelWidth;
            plugin.SaveConfig();
        }
        if (hovered && !active)
            ImGui.SetTooltip(T("Drag to make the panel wider or narrower · double-click: back to its size",
                               "Arrastra para ensanchar o estrechar el panel · doble clic: volver a su tamaño"));
        var x = pos.X + width / 2;
        var color = active ? Ui.Accent : hovered ? Ui.Accent with { W = 0.6f } : Muted with { W = 0.25f };
        var mid = pos.Y + height / 2;
        var dl = ImGui.GetWindowDrawList();
        // A grip of three dots in the middle, and the full line while hovered.
        if (hovered || active)
            dl.AddLine(new Vector2(x, pos.Y + S(4)), new Vector2(x, pos.Y + height - S(4)), ImGui.GetColorU32(color), S(2));
        for (var i = -1; i <= 1; i++)
            dl.AddCircleFilled(new Vector2(x, mid + i * S(6)), S(1.6f), ImGui.GetColorU32(color with { W = Math.Max(color.W, 0.6f) }));
    }

    // ------------------------------------------------------------------ shortcuts and helpers

    private void Shortcuts()
    {
        // Also after a click on the transform panel beside the window.
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && !panelFocused || ImGui.GetIO().WantTextInput)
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
            if (!plugin.Exporter.Saving && Ws.Scan != null && Layers.Any(l => l.Visible))
                ImGui.OpenPopup("##save");
        }
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.C, false))
            CopySelection();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.V, false))
            PasteLayers();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.D, false) && Ed.Selected is { } dup)
            DuplicateLayer(dup);
        else if (ImGui.IsKeyPressed(ImGuiKey.Delete) && Ed.Selected is { } l)
            DeleteLayer(l);
        else if (!ctrl && ImGui.IsKeyPressed(ImGuiKey.Tab, false))
            view = view == View.Body ? View.Texture : View.Body;
        else if (!ctrl && !io.KeyAlt && view == View.Texture && ImGui.IsKeyPressed(ImGuiKey.G, false))
            ToggleWire();
        else if (Nudge3DShortcuts())
        {
        }
        else if (!ctrl && !io.KeyAlt && !NudgeShortcuts())
            BrushShortcuts();
    }

    /// <summary>Arrow keys move the selected flat layer by a texel or two (Shift: ten times more). One undo step per burst.</summary>
    private bool NudgeShortcuts()
    {
        if (Ed.Selected is not { Mode: PlacementMode.Uv, Fixed: false } l || view != View.Texture)
            return false;
        var d = Vector2.Zero;
        if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow)) d.X -= 1;
        if (ImGui.IsKeyPressed(ImGuiKey.RightArrow)) d.X += 1;
        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow)) d.Y -= 1;
        if (ImGui.IsKeyPressed(ImGuiKey.DownArrow)) d.Y += 1;
        if (d == Vector2.Zero)
            return false;
        var step = d * (ImGui.GetIO().KeyShift ? 10f : 1f) / 1024f;
        Ed.Burst(() => l.Center += step);
        return true;
    }

    private void Undo() => Ed.Undo();

    private void Redo() => Ed.Redo();

    private static Vector4 Muted => Ui.Muted;

    private static void Tooltip(string text) => Ui.Tooltip(text);
}
