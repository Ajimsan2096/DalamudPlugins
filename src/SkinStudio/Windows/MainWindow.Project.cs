using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// The project menu: start again with no layers, or open the project a saved mod keeps (its layers, pictures and
/// erased parts) to change it and save it again. Both can be undone.
/// </summary>
internal sealed partial class MainWindow
{
    private List<SavedProject>? savedProjects;
    private string? savedProjectsError;
    private string projectFilter = string.Empty;
    private bool openNewConfirm, openOpenList;

    private void DrawProjectPopups()
    {
        if (ImGui.BeginPopup("##project"))
        {
            using (ImRaii.Disabled(Cfg.Layers.Count == 0))
                if (ImGui.Selectable(T("New project (no layers)", "Proyecto nuevo (sin capas)")))
                    openNewConfirm = true;
            Tooltip(T("Removes every layer, to start again. It can be undone.", "Quita todas las capas, para empezar de nuevo. Se puede deshacer."));
            using (ImRaii.Disabled(!plugin.Penumbra.Available))
                if (ImGui.Selectable(T("Open a saved mod…", "Abrir un mod guardado…")))
                {
                    openOpenList = true;
                    RefreshSavedProjects();
                }
            Tooltip(T("Every mod saved with Skin Studio keeps its layers and pictures: open one to change it and save it again.",
                      "Cada mod guardado con Skin Studio guarda sus capas e imágenes: abre uno para cambiarlo y guardarlo de nuevo."));
            ImGui.EndPopup();
        }
        if (openNewConfirm)
        {
            openNewConfirm = false;
            ImGui.OpenPopup("##newProject");
        }
        if (openOpenList)
        {
            openOpenList = false;
            ImGui.OpenPopup("##openProject");
        }

        if (ImGui.BeginPopup("##newProject"))
        {
            Ui.Status(TF("Remove all {0} layer(s)?", "¿Quitar las {0} capa(s)?", Cfg.Layers.Count), StatusKind.Warning);
            Ui.Hint(T("Ctrl+Z brings them back. Mods you saved are not touched.", "Ctrl+Z las recupera. Los mods que guardaste no se tocan."));
            if (Ui.Button(FontAwesomeIcon.Trash, T("Remove them", "Quitarlas"), tint: Ui.Danger))
            {
                Remember();
                Cfg.Layers.Clear();
                selectedLayer = null;
                Cfg.LastSavedFolder = string.Empty;
                Ws.Save();
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button(T("Cancel", "Cancelar")))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        ImGui.SetNextWindowSizeConstraints(new Vector2(S(420), 0), new Vector2(S(560), S(520)));
        if (ImGui.BeginPopup("##openProject"))
        {
            DrawOpenProject();
            ImGui.EndPopup();
        }
    }

    private void RefreshSavedProjects()
    {
        try
        {
            savedProjects = ProjectFile.Find(plugin.Penumbra.ModDirectory());
            savedProjectsError = null;
        }
        catch (Exception ex)
        {
            savedProjects = new();
            savedProjectsError = ex.Message;
        }
    }

    private void DrawOpenProject()
    {
        Ui.Section(T("Open a saved mod", "Abrir un mod guardado"), FontAwesomeIcon.FolderOpen, true);
        if (savedProjectsError != null)
            Ui.Status(savedProjectsError, StatusKind.Error, true);
        var list = savedProjects ?? new List<SavedProject>();
        if (list.Count == 0)
        {
            Ui.Hint(T("No mod saved with Skin Studio was found in Penumbra's mod folder.", "No se encontró ningún mod guardado con Skin Studio en la carpeta de mods de Penumbra."));
            return;
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", T("Search…", "Buscar…"), ref projectFilter, 100);
        if (Cfg.Layers.Count > 0)
            Ui.Hint(T("Your current layers are replaced (Ctrl+Z brings them back).", "Tus capas actuales se reemplazan (Ctrl+Z las recupera)."));
        using var child = ImRaii.Child("##projects", new Vector2(0, Math.Min(list.Count, 8) * ImGui.GetTextLineHeightWithSpacing() * 2 + S(8)), true);
        if (!child)
            return;
        foreach (var p in list.Where(p => projectFilter.Length == 0 || p.Name.Contains(projectFilter, StringComparison.OrdinalIgnoreCase)
                                          || p.Folder.Contains(projectFilter, StringComparison.OrdinalIgnoreCase)))
        {
            using var id = ImRaii.PushId(p.Folder);
            var current = string.Equals(p.Folder, Cfg.LastSavedFolder, StringComparison.OrdinalIgnoreCase);
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable("##p", current, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetTextLineHeightWithSpacing() * 2 - ImGui.GetStyle().ItemSpacing.Y)))
            {
                OpenProject(p);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SetCursorPos(start + new Vector2(S(4), 0));
            Ui.Icon(FontAwesomeIcon.Box, Ui.Ink);
            ImGui.SameLine();
            ImGui.TextUnformatted(p.Name);
            if (current)
            {
                ImGui.SameLine();
                Ui.Chip(T("current", "actual"), Ui.Success);
            }
            ImGui.SetCursorPosX(start.X + S(4) + Ui.IconWidth(FontAwesomeIcon.Box) + ImGui.GetStyle().ItemSpacing.X);
            ImGui.TextColored(Muted, TF("{0} layer(s) · {1:g}", "{0} capa(s) · {1:g}", p.Layers, p.Saved) + (p.Author.Length > 0 ? " · " + p.Author : string.Empty));
        }
    }

    private void OpenProject(SavedProject p)
    {
        try
        {
            var layers = ProjectFile.Load(Path.Combine(plugin.Penumbra.ModDirectory(), p.Folder));
            Remember();
            Cfg.Layers.Clear();
            Cfg.Layers.AddRange(layers);
            selectedLayer = layers.LastOrDefault()?.Id;
            Cfg.ModName = p.Name;
            if (p.Author.Length > 0)
                Cfg.ModAuthor = p.Author;
            Cfg.LastSavedFolder = p.Folder;
            // Layers placed on a skin this body doesn't have go to the first skin.
            if (Ws.Scan is { Groups.Count: > 0 } scan)
                foreach (var l in layers.Where(l => scan.Groups.All(g => g.Key != l.GroupKey)))
                    l.GroupKey = scan.Groups[0].Key;
            Ws.Save();
            foreach (var l in layers)
                _ = Ws.LoadImage(l);
            Plugin.Notify(TF("Opened “{0}”: {1} layer(s).", "Abierto “{0}”: {1} capa(s).", p.Name, layers.Count), false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Skin Studio: could not open the project of {p.Folder}");
            Plugin.Notify(TF("Could not open “{0}”: {1}", "No se pudo abrir “{0}”: {1}", p.Name, ex.Message), true);
        }
    }

    // ------------------------------------------------------------------ edits that arrive in bursts (wheel, arrows)

    private bool pendingWheelSave;

    /// <summary>Wheel and arrow edits repaint at once but are written to disk once they stop.</summary>
    private void SaveWheelEdits()
    {
        if (pendingWheelSave && DateTime.UtcNow - lastWheelEdit > TimeSpan.FromSeconds(0.8) && DateTime.UtcNow - lastNudge > TimeSpan.FromSeconds(0.8))
        {
            pendingWheelSave = false;
            Ws.Save();
        }
    }
}
