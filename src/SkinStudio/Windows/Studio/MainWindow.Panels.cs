using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>The small windows for one thing each: they open over the main window, stay until they are closed and don't block anything.</summary>
internal sealed partial class MainWindow
{
    private enum Panel { Save, Settings, NewProject, OpenProject, Copies, Shortcuts, Face, Sigils, CleanSkin, Wet, Brushes, Fonts, TextLooks, Symbols, Performance }

    private readonly HashSet<Panel> panels = new();
    private readonly HashSet<Panel> panelsRaised = new();
    private bool mainFocused, mainWasFocused;
    private (Vector2 Pos, Vector2 Size)? mainPlace;

    private void Open(Panel p)
    {
        if (panels.Add(p))
            PanelOpened(p);
        panelsRaised.Add(p);
    }

    private void Close(Panel p)
    {
        if (panels.Remove(p))
            PanelClosed(p);
    }

    private void PanelOpened(Panel p)
    {
        switch (p)
        {
            case Panel.Save:
                saveTarget = null;
                saveFocus = true;
                break;
            case Panel.OpenProject:
                RefreshSavedProjects();
                break;
            case Panel.Copies:
                unsavedCopies = Ws.Unsaved.Find();
                break;
            case Panel.Fonts:
                Ws.Fonts.Prepare();
                MeasureDownloads();
                break;
        }
    }

    private void PanelClosed(Panel p)
    {
        if (p == Panel.Save)
            plugin.SaveConfig();
        // What was found is big, and the mods can change until the next time.
        if (p == Panel.CleanSkin)
        {
            eraser.Close();
            cleanReplaces.Clear();
            ForgetCleanThumbs();
        }
    }

    private void DrawPanels((Vector2 Pos, Vector2 Size)? main)
    {
        foreach (var p in panels.ToList())
            DrawPanel(p, main);
        mainWasFocused = mainFocused;
    }

    private void DrawPanel(Panel p, (Vector2 Pos, Vector2 Size)? main)
    {
        // Width, tallest it grows to, and whether its size is the user's to choose.
        var (title, icon, width, height, free) = p switch
        {
            Panel.Save => (T("Save as a Penumbra mod", "Guardar como mod de Penumbra"), FontAwesomeIcon.Save, 470f, 0f, false),
            Panel.Settings => (T("Settings", "Ajustes"), FontAwesomeIcon.Cog, 480f, 0f, false),
            Panel.NewProject => (T("New project", "Proyecto nuevo"), FontAwesomeIcon.File, 400f, 0f, false),
            Panel.OpenProject => (T("Open a saved mod", "Abrir un mod guardado"), FontAwesomeIcon.FolderOpen, 520f, 460f, true),
            Panel.Copies => (T("Recover layers that were not saved", "Recuperar capas sin guardar"), FontAwesomeIcon.History, 520f, 380f, true),
            Panel.Shortcuts => (T("Keyboard shortcuts", "Atajos de teclado"), FontAwesomeIcon.Keyboard, 680f, 0f, false),
            Panel.Face => (T("Face options", "Opciones de la cara"), FontAwesomeIcon.Smile, 420f, 0f, false),
            Panel.Sigils => (T("Sigil library", "Biblioteca de sigilos"), FontAwesomeIcon.Cross, 580f, 540f, true),
            Panel.CleanSkin => (T("Erase from my skin", "Borrar de mi piel"), FontAwesomeIcon.Eraser, 520f, 540f, true),
            Panel.Wet => (T("Wet skin", "Piel mojada"), FontAwesomeIcon.Tint, 470f, 0f, false),
            Panel.Fonts => (T("Font library", "Biblioteca de fuentes"), FontAwesomeIcon.Font, 760f, 620f, true),
            Panel.TextLooks => (T("Text styles", "Estilos de texto"), FontAwesomeIcon.Magic, 620f, 520f, true),
            Panel.Performance => (T("Performance", "Rendimiento"), FontAwesomeIcon.TachometerAlt, 460f, 0f, false),
            Panel.Symbols => (T("Symbols and characters", "Símbolos y caracteres"), FontAwesomeIcon.Icons, 660f, 520f, true),
            _ => (T("Brush library", "Biblioteca de pinceles"), FontAwesomeIcon.PaintBrush, 760f, 560f, true),
        };
        if (free)
        {
            ImGui.SetNextWindowSize(Ui.S(width, height), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(Ui.S(400, 260), new Vector2(float.MaxValue));
        }
        else
            ImGui.SetNextWindowSizeConstraints(new Vector2(S(width), 0), new Vector2(S(width), float.MaxValue));
        if (main is { } m)
            ImGui.SetNextWindowPos(m.Pos + m.Size / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        if (panelsRaised.Remove(p))
            ImGui.SetNextWindowFocus();

        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Ui.S(14, 12)).Push(ImGuiStyleVar.WindowRounding, S(8));
        var open = true;
        var flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings;
        if (!free)
            flags |= ImGuiWindowFlags.AlwaysAutoResize;
        if (ImGui.Begin($"{title}###SkinStudio{p}", ref open, flags))
        {
            // The main window would cover them when it is clicked.
            if (mainFocused && !mainWasFocused && !Ui.AnyPopupOpen)
                ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            var focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
            Ui.TakeKeyboard();
            if (focused && !Ui.AnyPopupOpen && !ImGui.IsAnyItemActive())
                UndoShortcuts();
            using (ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, S(6)))
                DrawPanelBody(p);
            if (focused && !Ui.AnyPopupOpen && !ImGui.IsAnyItemActive() && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
                open = false;
        }
        ImGui.End();
        if (!open)
            Close(p);
    }

    private void DrawPanelBody(Panel p)
    {
        switch (p)
        {
            case Panel.Save:
                DrawSave();
                break;
            case Panel.Settings:
                DrawSettings();
                break;
            case Panel.NewProject:
                DrawNewProject();
                break;
            case Panel.OpenProject:
                DrawOpenProject();
                break;
            case Panel.Copies:
                DrawCopies();
                break;
            case Panel.Shortcuts:
                DrawShortcutTable();
                break;
            case Panel.Face:
                if (Ws.Scan is { Face: not null } scan)
                    DrawFaceShape(scan);
                else
                    Ui.Hint(T("Your face has not been read. Read your body first.", "No se ha leído tu cara. Primero lee tu cuerpo."));
                break;
            case Panel.Sigils:
                DrawSigils(CurrentGroup);
                break;
            case Panel.CleanSkin:
                DrawCleanSkin(CurrentGroup);
                break;
            case Panel.Wet:
                DrawWetSkin(CurrentGroup);
                break;
            case Panel.Brushes:
                DrawBrushLibrary();
                break;
            case Panel.Fonts:
                DrawFontLibrary();
                break;
            case Panel.TextLooks:
                DrawTextLooks();
                break;
            case Panel.Performance:
                DrawPerformance();
                break;
            case Panel.Symbols:
                DrawSymbols();
                break;
        }
    }

    /// <summary>The buttons that end a small window, at its right: what it is for first, then the way out.</summary>
    private static void PanelFooter(float buttons)
    {
        ImGui.Dummy(Ui.S(0, 4));
        ImGui.Separator();
        ImGui.Dummy(Ui.S(0, 2));
        var x = ImGui.GetWindowContentRegionMax().X - buttons;
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), x));
    }

    private static float PlainButtonWidth(string text) => ImGui.CalcTextSize(text).X + ImGui.GetStyle().FramePadding.X * 2;
}
