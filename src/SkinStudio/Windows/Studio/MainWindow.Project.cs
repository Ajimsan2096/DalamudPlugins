using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private List<SavedProject>? savedProjects, unsavedCopies;
    private string? savedProjectsError;
    private string projectFilter = string.Empty;
    private bool anyCopies;

    private void DrawProjectMenu()
    {
        using var menu = Ui.Menu(ProjectMenu);
        if (!menu)
            return;
        if (ImGui.IsWindowAppearing())
            anyCopies = Ws.Unsaved.Find().Count > 0;
        // What is being saved must stay the open project until it is done.
        var saving = plugin.Exporter.Saving ? T("Wait until the mod is saved.", "Espera a que se guarde el mod.") : null;
        Ui.MenuTitle(Fit(ModFolder.DisplayName(Cfg.ModName), S(300)));
        if (Ui.MenuRow(FontAwesomeIcon.File, T("New project…", "Proyecto nuevo…"), T("Removes every layer, to start again. It can be undone.", "Quita todas las capas, para empezar de nuevo. Se puede deshacer."),
                       Ui.Accent, problem: saving ?? (Layers.Count == 0 ? T("This project has no layers: it is already new.", "Este proyecto no tiene capas: ya está como nuevo.") : null)))
            Open(Panel.NewProject);
        if (Ui.MenuRow(FontAwesomeIcon.FolderOpen, T("Open a saved mod…", "Abrir un mod guardado…"),
                       T("Every mod saved with Body Studio keeps its layers and pictures: open one to change it and save it again.",
                         "Cada mod guardado con Body Studio guarda sus capas e imágenes: abre uno para cambiarlo y guardarlo de nuevo."),
                       Ui.Accent, problem: saving ?? (plugin.Penumbra.Available ? null : T("Penumbra is not loaded.", "Penumbra no está cargado."))))
            Open(Panel.OpenProject);
        if (Ui.MenuRow(FontAwesomeIcon.History, T("Recover layers that were not saved…", "Recuperar capas sin guardar…"),
                       TF("When another project takes the place of layers you had not saved, a copy of them is kept here. The last {0} are kept.",
                          "Cuando otro proyecto ocupa el lugar de capas que no habías guardado, aquí queda una copia. Se conservan las últimas {0}.", UnsavedStore.Copies),
                       Ui.Accent, problem: saving ?? (anyCopies ? null : T("There is nothing to recover.", "No hay nada que recuperar."))))
            Open(Panel.Copies);
        ImGui.Separator();
        if (Ui.MenuRow(FontAwesomeIcon.Save, T("Save as mod…", "Guardar como mod…"), T("Save the result as a Penumbra mod (Ctrl+S).", "Guarda el resultado como mod de Penumbra (Ctrl+S)."),
                       Ui.Accent, "Ctrl+S", plugin.Exporter.Blocker))
            Open(Panel.Save);
        if (Ui.MenuRow(FontAwesomeIcon.FileExport, T("Export only the design…", "Exportar solo el diseño…"),
                       T("Saves what your visible layers paint as transparent pictures the size of the skin's textures, everything in its place and without the skin of the body's author: to share your work, or to put it on the same body again (add the picture and press “Fill”; for shine, choose the channel in the file's name too).",
                         "Guarda lo que pintan tus capas visibles como imágenes transparentes del tamaño de las texturas de la piel, todo en su sitio y sin la piel del autor del cuerpo: para compartir tu trabajo o ponerlo otra vez en el mismo cuerpo (añade la imagen y pulsa “Llenar”; en el brillo, elige también el canal que dice el nombre del archivo)."),
                       Ui.Accent, problem: Ws.Scan == null ? T("Read your body first.", "Primero lee tu cuerpo.")
                           : ExportingDesign ? T("Exporting the design…", "Exportando el diseño…")
                           : Layers.Any(Design.Holds) ? null : T("There is nothing to export: no layer paints on this body.", "No hay nada que exportar: ninguna capa pinta en este cuerpo.")))
            ExportDesign();
    }

    private void DrawNewProject()
    {
        if (Layers.Count == 0)
            Ui.Hint(T("This project has no layers: it is already new.", "Este proyecto no tiene capas: ya está como nuevo."));
        else
        {
            Ui.Status(TF("Remove all {0} layer(s)?", "¿Quitar las {0} capa(s)?", Layers.Count), StatusKind.Warning);
            Ui.Hint(T("Ctrl+Z brings them back. Mods you saved are not touched.", "Ctrl+Z las recupera. Los mods que guardaste no se tocan."));
            HintCopy();
        }
        var start = T("Start a new project", "Empezar un proyecto nuevo");
        var cancel = T("Cancel", "Cancelar");
        PanelFooter(Ui.ButtonWidth(FontAwesomeIcon.File, start) + ImGui.GetStyle().ItemSpacing.X + PlainButtonWidth(cancel));
        using (ImRaii.Disabled(Layers.Count == 0 || plugin.Exporter.Saving))
            if (Ui.Button(FontAwesomeIcon.File, start, true))
            {
                Ws.KeepUnsaved();
                Ed.ReplaceAll(Array.Empty<Layer>(), new ProjectName(ModFolder.FreeName(ModRoot(), ModFolder.NewProjectName), string.Empty));
                Close(Panel.NewProject);
            }
        ImGui.SameLine();
        if (ImGui.Button(cancel))
            Close(Panel.NewProject);
    }

    private void HintCopy()
    {
        if (Layers.Count > 0 && !Cfg.LayersKept)
            Ui.Hint(T("They are not saved: a copy is kept in “Project” → “Recover layers that were not saved”.",
                      "No están guardadas: queda una copia en “Proyecto” → “Recuperar capas sin guardar”."));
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
        if (savedProjectsError != null)
            Ui.Status(savedProjectsError, StatusKind.Error, true);
        var list = savedProjects ?? new List<SavedProject>();
        if (list.Count == 0)
        {
            Ui.Hint(T("No mod saved with Body Studio was found in Penumbra's mod folder.", "No se encontró ningún mod guardado con Body Studio en la carpeta de mods de Penumbra."));
            return;
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", T("Search…", "Buscar…"), ref projectFilter, 100);
        if (Layers.Count > 0)
            Ui.Hint(T("Your current layers are replaced (Ctrl+Z brings them back).", "Tus capas actuales se reemplazan (Ctrl+Z las recupera)."));
        HintCopy();
        DrawProjectRows(list.Where(p => projectFilter.Length == 0 || p.Name.Contains(projectFilter, StringComparison.OrdinalIgnoreCase)
                                        || p.Folder.Contains(projectFilter, StringComparison.OrdinalIgnoreCase)), Panel.OpenProject, OpenProject);
    }

    private void DrawCopies()
    {
        var list = unsavedCopies ?? new List<SavedProject>();
        if (Layers.Count > 0)
            Ui.Hint(T("Your current layers are replaced (Ctrl+Z brings them back).", "Tus capas actuales se reemplazan (Ctrl+Z las recupera)."));
        HintCopy();
        DrawProjectRows(list, Panel.Copies, RecoverCopy);
    }

    private void DrawProjectRows(IEnumerable<SavedProject> rows, Panel panel, Action<SavedProject> open)
    {
        using var off = ImRaii.Disabled(plugin.Exporter.Saving);
        using var child = ImRaii.Child("##projects", Vector2.Zero, true);
        if (!child)
            return;
        foreach (var p in rows)
        {
            using var id = ImRaii.PushId(p.Folder);
            var current = string.Equals(p.Folder, Cfg.LastSavedFolder, StringComparison.OrdinalIgnoreCase);
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable("##p", current, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetTextLineHeightWithSpacing() * 2 - ImGui.GetStyle().ItemSpacing.Y)))
            {
                open(p);
                Close(panel);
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

    private void OpenProject(SavedProject p) => Open(p, Path.Combine(plugin.Penumbra.ModDirectory(), p.Folder), p.Folder);

    private void RecoverCopy(SavedProject p)
    {
        var root = ModRoot();
        Open(p, Ws.Unsaved.FolderOf(p), p.Mod.Length > 0 && root.Length > 0 && Directory.Exists(Path.Combine(root, p.Mod)) ? p.Mod : string.Empty);
    }

    private void Open(SavedProject p, string dir, string mod)
    {
        try
        {
            var project = ProjectFile.Load(dir);
            Ws.KeepUnsaved();
            if (p.Author.Length > 0)
                Cfg.ModAuthor = p.Author;
            Ws.FitToBody(project.Layers, project.Body);
            Ed.ReplaceAll(project.Layers, new ProjectName(p.Name, mod));
            Cfg.LayersKept = true;
            plugin.SaveConfig();
            _ = Ws.Pictures.LoadAll(project.Layers);
            Plugin.Notify(TF("Opened “{0}”: {1} layer(s).", "Abierto “{0}”: {1} capa(s).", p.Name, project.Layers.Count), false);
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, $"Body Studio: could not open the project of {p.Folder}");
            Plugin.Notify(TF("Could not open “{0}”: {1}", "No se pudo abrir “{0}”: {1}", p.Name, ex.Message), true);
        }
    }
}
