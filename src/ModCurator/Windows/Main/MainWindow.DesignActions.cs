using System;
using Dalamud.Bindings.ImGui;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Fixes;
using Newtonsoft.Json.Linq;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>Previews and actions for Glamourer designs (moved, renamed, mod associations removed) through the bridge.</summary>
public sealed partial class MainWindow
{
    private string ClosingNote => plugin.Glamourer.Version() == null
        ? T("Glamourer is not loaded: the files are changed now and it reads them when it starts.",
            "Glamourer no está cargado: los archivos se cambian ahora y los lee al arrancar.")
        : T("Glamourer only reads folders when it starts, so Mod Curator closes it for a moment (your character loses the glamour for a few seconds), backs up the design files, changes them and opens it again.",
            "Glamourer solo lee las carpetas al arrancar, así que Mod Curator lo cierra un momento (tu personaje pierde el glamour unos segundos), hace copia de los archivos de los diseños, los cambia y lo vuelve a abrir.");

    /// <summary>Opens a design in Glamourer and says how it went (older Glamourer versions can't select a design).</summary>
    private void OpenInGlamourer(DesignEntry d)
    {
        switch (plugin.Glamourer.Open(d.Id))
        {
            case Ipc.GlamourerIpc.OpenResult.Design:
                break;
            case Ipc.GlamourerIpc.OpenResult.DesignsTab:
            case Ipc.GlamourerIpc.OpenResult.Command:
                ImGui.SetClipboardText(d.Name);
                SetStatus(TF("Your Glamourer can't open a design from other plugins: its window is open and “{0}” is copied, paste it in its search box.",
                             "Tu Glamourer no permite abrir un diseño desde otros plugins: su ventana está abierta y “{0}” está copiado, pégalo en su buscador.", d.Name));
                break;
            default:
                SetStatus(T("Glamourer could not be opened. Is it loaded? Details in /xllog.", "No se pudo abrir Glamourer. ¿Está cargado? Detalles en /xllog."), true);
                break;
        }
    }

    private void StartDesigns(List<DesignEdit> edits, ChangeKind kind)
    {
        if (!plugin.Designs.Start(edits, kind))
            SetStatus(T("Wait until the current Glamourer changes finish.", "Espera a que terminen los cambios de Glamourer en curso."), true);
    }

    /// <summary>Preview of design moves; the target folder of each can be edited.</summary>
    /// <param name="intro">What the preview says first; null: the text of the organizer (folder of each type).</param>
    /// <param name="applying">Called with the moves chosen, right before they start.</param>
    private void PreviewDesignMoves(string title, IEnumerable<(DesignEntry Design, string Folder, string Note, bool Warn)> moves,
                                    string? intro = null, Action<List<DesignEdit>>? applying = null)
    {
        var items = moves.Select(x => new PreviewItem
        {
            Label = x.Design.Leaf,
            From = x.Design.Folder.Length == 0 ? RootName : x.Design.Folder,
            To = x.Folder,
            Note = x.Note,
            Warn = x.Warn,
            Selected = !x.Warn,
            Tag = x.Design,
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = title,
            Intro = (intro ?? T("Each design goes to the folder of its type, learnt from your own design folders (outfits, appearance, full looks, the folder of each race / character…). You can change any target (use / for subfolders). ",
                      "Cada diseño va a la carpeta de su tipo, aprendida de tus propias carpetas de diseños (ropa, apariencia, looks completos, la carpeta de cada raza / personaje…). Puedes cambiar cualquier destino (usa / para subcarpetas). "))
                    + ClosingNote + " " + T("Undo → “Design moves” puts them back.", "Deshacer → “Movimientos de diseños” los devuelve."),
            Items = items,
            ToHeader = T("Goes to folder", "Va a la carpeta"),
            Editable = true,
            ApplyLabel = T("Move {0} designs", "Mover {0} diseños"),
            Busy = () => plugin.Designs.Busy,
            Apply = chosen =>
            {
                var edits = chosen.Select(i =>
                {
                    var d = (DesignEntry)i.Tag!;
                    return new DesignEdit { Id = d.Id, Leaf = d.Leaf, Folder = CleanFolder(i.To), OldFolder = d.Folder, OldName = d.Name };
                }).Where(e => e.Folder != e.OldFolder).ToList();
                applying?.Invoke(edits);
                StartDesigns(edits, ChangeKind.DesignMove);
            },
        });
    }

    private void PreviewDesignPlan(DesignPlan plan) =>
        PreviewDesignMoves(T("Organize designs", "Ordenar diseños"), plan.Moves.Select(m => (m.Design, m.To,
            $"{m.Reason}. {(DesignOrganizer.Key(m.Design) is { } k ? DesignOrganizer.KeyName(k) : string.Empty)}"
            + (m.Design.RaceCode != null ? $" · {GamePaths.RaceName(m.Design.RaceCode)}" : string.Empty)
            + (m.Clash ? "\n" + T("Another design already has this name there.", "Otro diseño ya tiene este nombre ahí.") : string.Empty),
            m.Clash)));

    private void PreviewDesignFindingMoves(IEnumerable<Finding> findings) =>
        PreviewDesignMoves(T("Move designs", "Mover diseños"), findings.Where(f => f.Design != null && f.DesignFolder != null)
            .Select(f => (f.Design!, f.DesignFolder!, f.Detail, false)));

    private void PreviewDesignRenames(IEnumerable<Finding> findings)
    {
        var items = findings.Where(f => f.Design != null && f.RenameTo != null).Select(f => new PreviewItem
        {
            Label = f.Design!.Folder.Length == 0 ? RootName : f.Design.Folder,
            From = f.Design.Name,
            To = f.RenameTo!,
            Note = f.Detail,
            Tag = f.Design,
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Rename designs", "Renombrar diseños"),
            Intro = T("Write a name that says what each design is (“Character – Use – Detail”). ", "Escribe un nombre que diga qué es cada diseño (“Personaje – Uso – Detalle”). ")
                    + (plugin.Glamourer.CanUpdate
                        ? T("Your Glamourer can rename designs live.", "Tu Glamourer puede renombrar diseños en vivo.")
                        : ClosingNote)
                    + " " + T("Undo → “Design renames” reverts it.", "Deshacer → “Renombrados de diseños” lo revierte."),
            Items = items,
            LabelHeader = T("Folder", "Carpeta"),
            FromHeader = T("Name now", "Nombre ahora"),
            ToHeader = T("New name", "Nombre nuevo"),
            Editable = true,
            ApplyLabel = T("Rename {0} designs", "Renombrar {0} diseños"),
            Busy = () => plugin.Designs.Busy,
            Apply = chosen => StartDesigns(chosen.Where(i => i.To.Trim().Length > 0).Select(i =>
            {
                var d = (DesignEntry)i.Tag!;
                return new DesignEdit { Id = d.Id, Leaf = d.Leaf, Name = i.To.Trim().Replace('/', '-'), OldFolder = d.Folder, OldName = d.Name };
            }).Where(e => e.Name != e.OldName).ToList(), ChangeKind.DesignRename),
        });
    }

    private void PreviewRemoveAssociations(IEnumerable<Finding> findings)
    {
        var items = findings.Where(f => f.Design != null && f.Association != null).Select(f => new PreviewItem
        {
            Label = f.Design!.Name,
            From = f.Association!.Name.Length > 0 ? f.Association.Name : f.Association.Directory,
            To = T("(removed)", "(se quita)"),
            Note = f.Detail,
            Tag = f,
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Remove associations to missing mods", "Quitar asociaciones a mods que ya no existen"),
            Intro = T("These designs enable mods that are not installed. Removing the association changes nothing in game (the mod isn't there). ",
                      "Estos diseños activan mods que no están instalados. Quitar la asociación no cambia nada en el juego (el mod no está). ")
                    + (plugin.Glamourer.CanUpdate ? T("Your Glamourer can do it live.", "Tu Glamourer puede hacerlo en vivo.") : ClosingNote)
                    + " " + T("Undo → “Removed mod associations” adds them back.", "Deshacer → “Asociaciones quitadas” las vuelve a poner."),
            Items = items,
            LabelHeader = T("Design", "Diseño"),
            FromHeader = T("Mod", "Mod"),
            ToHeader = string.Empty,
            ApplyLabel = T("Remove {0} associations", "Quitar {0} asociaciones"),
            Busy = () => plugin.Designs.Busy,
            Apply = chosen => StartDesigns(chosen.Select(i => (Finding)i.Tag!).GroupBy(f => f.Design!.Id).Select(g =>
            {
                var d = g.First().Design!;
                var edit = new DesignEdit { Id = d.Id, Leaf = d.Leaf, OldFolder = d.Folder, OldName = d.Name };
                foreach (var f in g)
                    edit.RemoveMods.Add(new JObject { ["Name"] = f.Association!.Name, ["Directory"] = f.Association.Directory });
                return edit;
            }).ToList(), ChangeKind.DesignMods),
        });
    }
}
