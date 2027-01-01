using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using DalamudPlugins.Shared.Textures;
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

    private const float MinLayersWidth = 230f, MaxLayersWidth = 560f, MinInspectorWidth = 280f, MaxInspectorWidth = 560f, MinViewWidth = 340f;

    /// <summary>What the mouse does in the view now, for the line at the bottom, and where the view starts.</summary>
    private string viewHelp = string.Empty;
    private float viewLeft;

    public MainWindow(Plugin plugin) : base("Body Studio###SkinStudioMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(980, 580), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
        Size = new Vector2(1360, 820);
        SizeCondition = ImGuiCond.FirstUseEver;
        Ws.Settling += SettlePainted;
    }

    public void Dispose()
    {
        Ws.Settling -= SettlePainted;
        Closing.Each(DisposeCanvas, DisposeBody3D, DisposeBrushPreview, DisposeSigils, DisposeCleanSkin, DisposeMakeup, DisposeText);
    }

    private Workspace Ws => plugin.Workspace;
    private ProjectEditor Ed => Ws.Editor;
    private IReadOnlyList<Layer> Layers => Ed.Layers;
    private Configuration Cfg => plugin.Configuration;

    private static float S(float px) => Ui.S(px);


    /// <summary>Puts the name of a control at its left, or over it when it is long, leaves the rest of the line to the control and gives its id.</summary>
    private static string Field(string label, float reserve = 0)
    {
        var column = MathF.Floor(ImGui.GetContentRegionAvail().X * 0.42f);
        ImGui.AlignTextToFramePadding();
        var x = ImGui.GetCursorPosX();
        ImGui.TextUnformatted(label);
        if (ImGui.CalcTextSize(label).X <= column - S(6))
            LineAt(x + column);
        ImGui.SetNextItemWidth(reserve > 0 ? -reserve : -1);
        return "##" + label;
    }

    /// <summary>Goes on in the same line at a place of the window; unlike SameLine's own offset, also inside a group.</summary>
    private static void LineAt(float x)
    {
        ImGui.SameLine();
        ImGui.SetCursorPosX(x);
    }

    public void OpenSettings()
    {
        OpenMain();
        Open(Panel.Settings);
    }

    public void OpenMain()
    {
        IsOpen = true;
        BringToFront();
    }

    private TutorialService Tut => plugin.Tutorial;

    internal bool BodyViewShown => view == View.Body;

    internal void ShowForTour(TourView v, string? anchor)
    {
        ShowInspector(anchor);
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
        SettleColour(true);
        StopPicking();
        SettlePainted();
        // The copies made ahead for the next stroke are as big as what is painted.
        Ws.Strokes.Prepare(Array.Empty<RgbaImage>());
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
        SettleColour();
        Ws.Seen();
        if (AnyMouseDown)
            Ws.Painter.Hold();
        PrepareSkins();
        PrepareStroke();
        PrunePictures();
        LetGoOfOldBody();
        textThumbs.Tick();
        fontNames.Tick();
        fileDialog.Draw();
    }

    public override void Draw()
    {
        Tut.AnchorWindow(TutorialService.WindowKey);
        PrepareFrame();
        Shortcuts();
        DrawHeader();

        // The view keeps enough room: the side panels give way when the window is narrow.
        var room = ImGui.GetContentRegionAvail();
        var height = room.Y - StatusBarHeight - ImGui.GetStyle().ItemSpacing.Y;
        var layers = S(Math.Clamp(Cfg.LayersPanelWidth, MinLayersWidth, MaxLayersWidth));
        var inspector = S(Math.Clamp(Cfg.InspectorWidth, MinInspectorWidth, MaxInspectorWidth));
        var over = layers + inspector + S(SplitterWidth) * 2 + S(MinViewWidth) - room.X;
        if (over > 0)
        {
            var less = Math.Min(over, inspector - S(MinInspectorWidth));
            inspector -= less;
            layers = Math.Max(S(MinLayersWidth), layers - (over - less));
        }

        SidePanel("##left", new Vector2(layers, height), DrawLeft);
        DrawSplitter("splitLeft", height, () => Cfg.LayersPanelWidth, v => Cfg.LayersPanelWidth = v, Configuration.DefaultLayersWidth, MinLayersWidth, MaxLayersWidth, 1);
        viewLeft = ImGui.GetCursorScreenPos().X;
        viewHelp = string.Empty;
        using (var middle = ImRaii.Child("##canvas", new Vector2(room.X - layers - inspector - S(SplitterWidth) * 2, height), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (middle)
            {
                if (FaceEditing)
                    DrawEditingElsewhere();
                else
                    DrawView();
            }
        }
        ImGui.SameLine(0, 0);
        DrawSplitter("splitRight", height, () => Cfg.InspectorWidth, v => Cfg.InspectorWidth = v, Configuration.DefaultInspectorWidth, MinInspectorWidth, MaxInspectorWidth, -1);
        SidePanel("##inspector", new Vector2(0, height), DrawInspector);
        DrawStatusBar();

        mainPlace = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
        mainFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
    }

    private static void SidePanel(string id, Vector2 size, Action content)
    {
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.30f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(6)))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(8, 8)))
        using (var panel = ImRaii.Child(id, size, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
            if (panel)
                content();
    }

    private void DrawView()
    {
        viewDrawn = true;
        DrawViewBar();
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

    private const float SplitterWidth = 8f;

    private void DrawSplitter(string id, float height, Func<float> get, Action<float> set, float normal, float min, float max, int way)
    {
        ImGui.SameLine(0, 0);
        var width = S(SplitterWidth);
        var pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##" + id, new Vector2(width, Math.Max(height, 1)));
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        if (hovered || active)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
        if (active && ImGui.GetIO().MouseDelta.X != 0)
            set(Math.Clamp(get() + way * ImGui.GetIO().MouseDelta.X / ImGuiHelpers.GlobalScale, min, max));
        if (ImGui.IsItemDeactivated())
            plugin.SaveConfig();
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            set(normal);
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
        ImGui.SameLine(0, 0);
    }

    private void Shortcuts()
    {
        Ui.TakeKeyboard();
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) || ImGui.IsAnyItemActive() || Ui.AnyPopupOpen)
            return;
        var io = ImGui.GetIO();
        // AltGr is Ctrl+Alt: it types characters, it is not a shortcut.
        var ctrl = io.KeyCtrl && !io.KeyAlt;
        if (UndoShortcuts() || BrushSizeShortcuts())
        {
        }
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.S, false))
        {
            if (plugin.Exporter.Blocker is { } blocker)
                Plugin.Notify(blocker, true);
            else
                Open(Panel.Save);
        }
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.C, false))
            CopySelection();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.V, false))
            PasteLayers();
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.D, false))
            DuplicateSelection();
        else if (ImGui.IsKeyPressed(ImGuiKey.Delete, false))
            DeleteSelection();
        else if (!ctrl && !io.KeyAlt && ImGui.IsKeyPressed(ImGuiKey.Tab, false))
        {
            // ImGui would also jump to the next field and start typing in it.
            ImGuiP.NavMoveRequestCancel();
            view = view == View.Body ? View.Texture : View.Body;
        }
        else if (!Painting && !inFaceEditor && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            IsOpen = false;
        else if (!ctrl && !io.KeyAlt && view == View.Texture && ImGui.IsKeyPressed(ImGuiKey.G, false))
            ToggleWire();
        else if (Nudge3DShortcuts())
        {
        }
        else if (!ctrl && !io.KeyAlt && !NudgeShortcuts())
            BrushShortcuts();
    }

    private bool UndoShortcuts()
    {
        var io = ImGui.GetIO();
        if (!io.KeyCtrl || io.KeyAlt)
            return false;
        if (ImGui.IsKeyPressed(ImGuiKey.Y) || io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Z))
            Ed.Redo();
        else if (ImGui.IsKeyPressed(ImGuiKey.Z))
            Ed.Undo();
        else
            return false;
        return true;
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
