using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SkinStudio.Core;
using SkinStudio.Services;
using SkinStudio.Tutorial;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private readonly FileDialogManager fileDialog = new();
    private string? selectedGroup;
    private bool scannedOnce;

    private const float MinLeftWidth = 300f, MaxLeftWidth = 640f;

    private bool openSettings, openSave;

    public MainWindow(Plugin plugin) : base("Body Studio###SkinStudioMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(900, 560), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
        Size = new Vector2(1250, 780);
        SizeCondition = ImGuiCond.FirstUseEver;
        Ws.Settling += SettlePainted;
    }

    public void Dispose()
    {
        Ws.Settling -= SettlePainted;
        DisposeCanvas();
        DisposeBody3D();
        DisposeBrushPreview();
        DisposeSigils();
        DisposeMakeup();
    }

    private Workspace Ws => plugin.Workspace;
    private ProjectEditor Ed => Ws.Editor;
    private IReadOnlyList<Layer> Layers => Ed.Layers;
    private Configuration Cfg => plugin.Configuration;

    private static float S(float px) => Ui.S(px);

    private static float FieldWidth => Math.Max(S(110), ImGui.GetContentRegionAvail().X * 0.58f);

    public void OpenSettings()
    {
        OpenMain();
        openSettings = true;
    }

    public void OpenMain()
    {
        IsOpen = true;
        BringToFront();
    }

    private TutorialService Tut => plugin.Tutorial;

    internal bool BodyViewShown => view == View.Body;

    internal void ShowForTour(TourView v)
    {
        if (v is TourView.Texture or TourView.Body)
            makeupEditing = false;
        if (v == TourView.Texture)
            view = View.Texture;
        else if (v == TourView.Body)
            view = View.Body;
    }

    private void Spot(string key, Vector2 start)
    {
        if (inFaceEditor)
            return;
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

    public override void OnClose()
    {
        FinishDrags();
        SettlePainted();
    }

    private void FinishDrags()
    {
        EndStroke();
        if (drag is Drag.Move or Drag.Scale or Drag.Rotate || drag3D is Drag3D.MoveLayer or Drag3D.SlideLayer or Drag3D.ScaleLayer or Drag3D.TurnLayer)
            Ed.End();
        drag = Drag.None;
        drag3D = Drag3D.None;
    }

    private static bool AnyMouseDown =>
        ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseDown(ImGuiMouseButton.Right) || ImGui.IsMouseDown(ImGuiMouseButton.Middle);

    /// <summary>What has to be done once per frame, whether the main window or only the face editor is showing.</summary>
    private void PrepareFrame()
    {
        if (AnyMouseDown)
            Ws.Painter.Hold();
        PrepareSkins();
        PrepareStroke();
        fileDialog.Draw();
    }

    public override void Draw()
    {
        Tut.AnchorWindow(TutorialService.WindowKey);
        PrepareFrame();
        Shortcuts(panelFocused && !FaceEditing);
        DrawHeader();

        var leftWidth = S(Math.Clamp(Cfg.LeftPanelWidth, MinLeftWidth, MaxLeftWidth));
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
                if (FaceEditing)
                    DrawEditingElsewhere();
                else
                    DrawView();
            }
        }
        PlacePanel(viewTop);
    }

    private void DrawView()
    {
        viewDrawn = true;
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
        if (Ws.Scan != null && !inFaceEditor)
            Tut.Anchor(view == View.Body ? "view.body" : "view.canvas");
    }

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
            Cfg.LeftPanelWidth = Math.Clamp(Cfg.LeftPanelWidth + ImGui.GetIO().MouseDelta.X / ImGuiHelpers.GlobalScale, MinLeftWidth, MaxLeftWidth);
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
        if (hovered || active)
            dl.AddLine(new Vector2(x, pos.Y + S(4)), new Vector2(x, pos.Y + height - S(4)), ImGui.GetColorU32(color), S(2));
        for (var i = -1; i <= 1; i++)
            dl.AddCircleFilled(new Vector2(x, mid + i * S(6)), S(1.6f), ImGui.GetColorU32(color with { W = Math.Max(color.W, 0.6f) }));
    }

    private void Shortcuts(bool fromPanel)
    {
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && !fromPanel || ImGui.GetIO().WantTextInput ||
            ImGui.IsAnyItemActive() || Ui.AnyPopupOpen)
            return;
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl;
        if (ctrl && io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Z))
            Ed.Redo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Z))
            Ed.Undo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Y))
            Ed.Redo();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.S, false))
        {
            if (plugin.Exporter.Blocker is { } blocker)
                Plugin.Notify(blocker, true);
            else
                openSave = true;
        }
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.C, false))
            CopySelection();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.V, false))
            PasteLayers();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.D, false))
            DuplicateSelection();
        else if (ImGui.IsKeyPressed(ImGuiKey.Delete, false))
            DeleteSelection();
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

    private bool NudgeShortcuts()
    {
        if (view != View.Texture || Painting || Ed.Selected is not { Mode: PlacementMode.Uv, Fixed: false } l || l.GroupKey != selectedGroup)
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

    private static Vector4 Muted => Ui.Muted;

    private static void Tooltip(string text) => Ui.Tooltip(text);
}
