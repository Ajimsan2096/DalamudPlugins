using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// Wardrobe extras: filters by type and race, several cards selected at once (move, delete, compare), dragging cards
/// onto folders, comparing two designs side by side, a collage of a folder and a random outfit.
/// </summary>
public sealed partial class MainWindow
{
    private const string DesignPayload = "MC_DESIGNS";

    /// <summary>Type filter (DesignOrganizer.Key, "?" for designs that apply nothing), or null for all.</summary>
    private string? wardrobeType;
    /// <summary>Race filter (race code), or null for all.</summary>
    private string? wardrobeRace;
    private readonly HashSet<Guid> wardrobeSelected = new();
    /// <summary>Designs being dragged (the payload itself carries nothing: ImGui copies bytes, these stay here).</summary>
    private List<DesignEntry> draggedDesigns = new();
    /// <summary>A card is being dragged: releasing the button is a drop, not a click.</summary>
    private bool dragFromCard;
    private (DesignEntry A, DesignEntry B)? comparing;
    private bool openCompare;
    private string moveTarget = string.Empty;
    private Task? collageTask;
    /// <summary>Result of the last collage (file or error), shown by the window thread when it finishes.</summary>
    private volatile string? collageResult;
    private volatile bool collageFailed;

    // Chips of the filters, rebuilt with each analysis.
    private List<(string Key, string Name, FontAwesomeIcon Icon, Vector4 Color, int Count)> wardrobeTypes = new();
    private List<(string Code, string Name, int Count)> wardrobeRaces = new();

    private void RefreshWardrobeFilters(GlamourerState g)
    {
        wardrobeTypes = g.Designs.GroupBy(d => DesignOrganizer.Key(d) ?? "?")
            .Select(x =>
            {
                var d = x.First();
                var (icon, color) = DesignLook(d);
                return (x.Key, x.Key == "?" ? T("Nothing applied", "No aplica nada") : DesignTypeName(d), icon, color, x.Count());
            })
            .OrderByDescending(x => x.Item5).ToList();
        wardrobeRaces = g.Designs.Where(d => d.RaceApplied && d.RaceCode != null).GroupBy(d => d.RaceCode!)
            .Select(x => (x.Key, GamePaths.RaceName(x.Key), x.Count()))
            .OrderByDescending(x => x.Item3).ToList();
        if (wardrobeType != null && wardrobeTypes.All(t => t.Key != wardrobeType))
            wardrobeType = null;
        if (wardrobeRace != null && wardrobeRaces.All(r => r.Code != wardrobeRace))
            wardrobeRace = null;
    }

    private bool PassesWardrobeFilters(DesignEntry d) =>
        (wardrobeType == null || (DesignOrganizer.Key(d) ?? "?") == wardrobeType)
        && (wardrobeRace == null || d.RaceApplied && d.RaceCode == wardrobeRace);

    /// <summary>Type and race chips: click one to show only those designs, click again to show all.</summary>
    private void DrawWardrobeFilterChips()
    {
        if (wardrobeTypes.Count > 1)
            foreach (var (key, name, icon, color, count) in wardrobeTypes)
            {
                var on = wardrobeType == key;
                if (Chip($"{name} {count}", on ? color : color with { W = 0.75f }, on ? FontAwesomeIcon.CheckCircle : icon, true, "type" + key))
                    wardrobeType = on ? null : key;
            }
        if (wardrobeRaces.Count > 1)
            foreach (var (code, name, count) in wardrobeRaces)
            {
                var on = wardrobeRace == code;
                if (Chip($"{name} {count}", on ? Purple : Purple with { W = 0.75f }, on ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.User, true, "race" + code))
                    wardrobeRace = on ? null : code;
                Tooltip(T("Designs that apply this race. Click again to show all.", "Diseños que aplican esta raza. Clic otra vez para ver todos."));
            }
    }

    // ------------------------------------------------------------------ selection

    /// <summary>Ctrl+click on a picture: adds it to (or takes it out of) the selection.</summary>
    private void ToggleSelected(DesignEntry d)
    {
        if (!wardrobeSelected.Remove(d.Id))
            wardrobeSelected.Add(d.Id);
    }

    private List<DesignEntry> SelectedDesigns() =>
        wardrobeReport?.Snapshot.Glamourer?.Designs.Where(d => wardrobeSelected.Contains(d.Id)).ToList() ?? new List<DesignEntry>();

    /// <summary>The row of actions for the selected cards; nothing when none is selected.</summary>
    private void DrawSelectionBar()
    {
        if (wardrobeSelected.Count == 0)
            return;
        var chosen = SelectedDesigns();
        if (chosen.Count == 0)
        {
            wardrobeSelected.Clear();
            return;
        }
        ImGui.AlignTextToFramePadding();
        IconText(FontAwesomeIcon.CheckSquare, Accent, TF("{0} selected", "{0} seleccionados", chosen.Count));
        ImGui.SameLine(0, S(14));
        using (ImRaii.Disabled(plugin.Designs.Busy))
        {
            if (IconTextButton(FontAwesomeIcon.FolderOpen, T("Move to…", "Mover a…"), "selmove"))
            {
                moveTarget = chosen[0].Folder;
                ImGui.OpenPopup("##selmove");
            }
        }
        DrawMovePopup(chosen);
        ImGui.SameLine();
        using (ImRaii.Disabled(PicturesBusy))
            if (IconTextButton(FontAwesomeIcon.Trash, T("Delete…", "Borrar…"), "seldelete"))
                PreviewDeleteDesigns(chosen);
        ImGui.SameLine();
        using (ImRaii.Disabled(chosen.Count != 2))
            if (IconTextButton(FontAwesomeIcon.Columns, T("Compare", "Comparar"), "selcompare"))
                Compare(chosen[0], chosen[1]);
        if (chosen.Count != 2)
            Tooltip(T("Select exactly two designs to compare them.", "Selecciona exactamente dos diseños para compararlos."));
        ImGui.SameLine();
        if (IconTextButton(FontAwesomeIcon.Times, T("Clear", "Quitar selección"), "selclear"))
            wardrobeSelected.Clear();
        ImGui.SameLine();
        ImGui.TextColored(Muted, T("Ctrl+click a picture to select it; drag cards onto a folder to move them.",
                                   "Ctrl+clic en una foto para seleccionarla; arrastra tarjetas a una carpeta para moverlas."));
    }

    /// <summary>Folder picker for “Move to…”: an existing folder or a new one typed in.</summary>
    private void DrawMovePopup(List<DesignEntry> chosen)
    {
        using var popup = ImRaii.Popup("##selmove");
        if (!popup)
            return;
        ImGui.TextUnformatted(TF("Move {0} designs to:", "Mover {0} diseños a:", chosen.Count));
        ImGui.SetNextItemWidth(S(260));
        ImGui.InputTextWithHint("##target", T("folder (use / for subfolders)", "carpeta (usa / para subcarpetas)"), ref moveTarget, 200);
        using (var list = ImRaii.Child("##folders", new Vector2(S(260), S(180)), true))
        {
            if (list)
            {
                if (ImGui.Selectable(RootName, moveTarget.Length == 0))
                    moveTarget = string.Empty;
                foreach (var n in Descendants(wardrobeTree))
                    if (ImGui.Selectable(n.Path, moveTarget == n.Path))
                        moveTarget = n.Path;
            }
        }
        if (ImGui.Button(T("Preview the move", "Ver la vista previa")))
        {
            MoveDesignsTo(chosen, CleanFolder(moveTarget));
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
            ImGui.CloseCurrentPopup();
    }

    private void MoveDesignsTo(IEnumerable<DesignEntry> designs, string folder)
    {
        var moves = designs.Where(d => d.Folder != folder).Select(d => (d, folder, string.Empty, false)).ToList();
        if (moves.Count == 0)
        {
            SetStatus(T("They are already in that folder.", "Ya están en esa carpeta."));
            return;
        }
        PreviewDesignMoves(TF("Move designs to {0}", "Mover diseños a {0}", folder.Length == 0 ? RootName : folder), moves);
    }

    // ------------------------------------------------------------------ drag and drop

    /// <summary>Makes the last item (a card's picture) draggable: it carries the card, or the whole selection if it is part of it.</summary>
    private void DesignDragSource(DesignEntry d)
    {
        if (!ImGui.BeginDragDropSource())
            return;
        dragFromCard = true;
        draggedDesigns = wardrobeSelected.Contains(d.Id) ? SelectedDesigns() : new List<DesignEntry> { d };
        ImGui.SetDragDropPayload(DesignPayload, ReadOnlySpan<byte>.Empty, ImGuiCond.None);
        IconText(FontAwesomeIcon.Tshirt, Pink, draggedDesigns.Count == 1 ? d.Name : TF("{0} designs", "{0} diseños", draggedDesigns.Count));
        ImGui.TextColored(Muted, T("Drop on a folder to move.", "Suéltalo en una carpeta para moverlo."));
        ImGui.EndDragDropSource();
    }

    /// <summary>Makes the last item (a folder row or header) accept dragged cards; dropping opens the move preview.</summary>
    private void FolderDropTarget(string folder)
    {
        if (!ImGui.BeginDragDropTarget())
            return;
        var payload = ImGui.AcceptDragDropPayload(DesignPayload, ImGuiDragDropFlags.None);
        if (!payload.IsNull && payload.IsDelivery() && draggedDesigns.Count > 0)
        {
            MoveDesignsTo(draggedDesigns, folder);
            draggedDesigns = new List<DesignEntry>();
        }
        ImGui.EndDragDropTarget();
    }

    // ------------------------------------------------------------------ compare

    private void Compare(DesignEntry a, DesignEntry b)
    {
        comparing = (a, b);
        openCompare = true;
    }

    /// <summary>Two designs side by side: pictures, and what each applies (type, race, gear, mods, tags).</summary>
    private void DrawCompare()
    {
        if (openCompare)
        {
            ImGui.OpenPopup("###compare");
            openCompare = false;
        }
        if (comparing is not var (a, b))
            return;
        ImGui.SetNextWindowSize(new Vector2(S(720), S(560)), ImGuiCond.Appearing);
        var open = true;
        if (!ImGui.BeginPopupModal($"{T("Compare designs", "Comparar diseños")}###compare", ref open, ImGuiWindowFlags.None))
        {
            if (!open)
                comparing = null;
            return;
        }
        try
        {
            DrawCompareBody(a, b);
        }
        finally
        {
            ImGui.EndPopup();
        }
    }

    private void DrawCompareBody(DesignEntry a, DesignEntry b)
    {
        var half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
        var modsA = a.Mods.Where(m => !m.Remove).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var modsB = b.Mods.Where(m => !m.Remove).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using (var body = ImRaii.Child("##comparebody", new Vector2(0, -ImGui.GetFrameHeightWithSpacing()), false))
        {
            if (body)
            {
                CompareColumn(a, half, modsB);
                ImGui.SameLine();
                CompareColumn(b, half, modsA);
            }
        }
        if (ImGui.Button(T("Swap", "Intercambiar")))
            comparing = (b, a);
        ImGui.SameLine();
        if (ImGui.Button(T("Close", "Cerrar")))
        {
            comparing = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private void CompareColumn(DesignEntry d, float width, HashSet<string> otherMods)
    {
        using var group = ImRaii.Group();
        using var id = ImRaii.PushId(d.Id.ToString());
        var imgW = Math.Min(width, S(240));
        var size = new Vector2(imgW, imgW * Thumbnails.Height / Thumbnails.Width);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - imgW) / 2);
        if (plugin.Thumbnails.Get(d.Id) is { } tex)
        {
            var (uv0, uv1) = CoverUv(tex.Size, size);
            ImGui.Image(tex.Handle, size, uv0, uv1);
        }
        else
        {
            ImGui.Dummy(size);
            var p = ImGui.GetItemRectMin();
            ImGui.GetWindowDrawList().AddRectFilled(p, p + size, ImGui.GetColorU32(ImGuiCol.FrameBg), S(8));
        }
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextUnformatted(d.Name);
        ImGui.TextColored(Muted, d.Folder.Length == 0 ? RootName : d.Folder);
        var (icon, color) = DesignLook(d);
        IconText(icon, color, DesignType(d));
        if (d.RaceCode != null)
            ImGui.TextColored(Muted, (d.RaceApplied ? T("Race: ", "Raza: ") : T("Made on: ", "Hecho con: ")) + GamePaths.RaceName(d.RaceCode));
        ImGui.TextColored(Muted, TF("{0} gear slots · {1} appearance values", "{0} huecos de equipo · {1} valores de apariencia", d.GearSlots, d.CustomizeValues));
        if (d.Tags.Count > 0)
            ImGui.TextColored(Muted, string.Join(", ", d.Tags));
        ImGui.Spacing();
        Caption(TF("Mods ({0})", "Mods ({0})", d.Mods.Count(m => !m.Remove)));
        foreach (var m in d.Mods.Where(m => !m.Remove).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            var shared = otherMods.Contains(m.Name);
            IconText(shared ? FontAwesomeIcon.Equals : FontAwesomeIcon.Plus, shared ? Muted : Green, m.Name.Length > 0 ? m.Name : m.Directory, shared ? Muted : null);
            Tooltip(shared ? T("Both designs use it.", "Los dos diseños lo usan.") : T("Only this design uses it.", "Solo lo usa este diseño."));
        }
        ImGui.PopTextWrapPos();
    }

    // ------------------------------------------------------------------ random outfit and collage

    /// <summary>Tries on a random design among those shown (outfits and full looks first, if there are any).</summary>
    private void TryRandom()
    {
        var shown = ShownDesigns();
        var outfits = shown.Where(d => DesignOrganizer.Key(d) is "Outfit" or "Look").ToList();
        var pool = outfits.Count > 0 ? outfits : shown;
        if (pool.Count == 0)
            return;
        // Not the one already being tried on, when there is another.
        var candidates = pool.Count > 1 ? pool.Where(d => d.Id != plugin.Wardrobe.Trying).ToList() : pool;
        var pick = candidates[Random.Shared.Next(candidates.Count)];
        ShowResult(plugin.Wardrobe.Try(pick.Id), TF("Random outfit: “{0}”. “Back to my look” puts back what you wore.",
                                                     "Look al azar: “{0}”. “Volver a mi aspecto” devuelve lo que llevabas.", pick.Name) + plugin.Wardrobe.CollectionNote);
    }

    /// <summary>Saves the pictures of the designs shown as one image, in the Pictures folder.</summary>
    private void ExportCollage()
    {
        if (collageTask is { IsCompleted: false })
            return;
        var shown = ShownDesigns().Where(d => plugin.Thumbnails.Has(d.Id)).Take(144).ToList();
        if (shown.Count == 0)
        {
            SetStatus(T("None of these designs has a picture yet.", "Ninguno de estos diseños tiene foto aún."), true);
            return;
        }
        var folder = plugin.Configuration.WardrobeFolder;
        var label = folder == null ? "all" : folder == FavoritesKey ? "favourites" : folder.Length == 0 ? "root" : folder.Replace('/', '-');
        foreach (var c in Path.GetInvalidFileNameChars())
            label = label.Replace(c, '_');
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Mod Curator");
        var file = Path.Combine(dir, $"{label}-{DateTime.Now:yyyyMMdd-HHmmss}.png");
        var thumbs = plugin.Thumbnails;
        var pictures = shown.Select(d => thumbs.IsCustom(d.Id) ? thumbs.CustomPathOf(d.Id) : thumbs.PathOf(d.Id)).ToList();
        SetStatus(TF("Making a collage of {0} pictures…", "Haciendo un collage de {0} fotos…", pictures.Count));
        collageTask = Task.Run(async () =>
        {
            try
            {
                var done = await Collage.Save(pictures, file);
                collageFailed = done == 0;
                collageResult = done == 0
                    ? T("The collage could not be made: no picture could be read.", "No se pudo hacer el collage: no se pudo leer ninguna foto.")
                    : TF("Collage of {0} pictures saved (path copied): {1}", "Collage de {0} fotos guardado (ruta copiada): {1}", done, file);
                if (done > 0)
                    collageFile = file;
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Mod Curator could not save a collage");
                collageFailed = true;
                collageResult = TF("The collage could not be saved: {0}", "No se pudo guardar el collage: {0}", ex.Message);
            }
        });
    }

    private volatile string? collageFile;

    /// <summary>Reports a finished collage from the window's thread (and copies its path).</summary>
    private void CollageFinished()
    {
        if (collageResult is not { } text)
            return;
        collageResult = null;
        if (collageFile is { } f)
        {
            ImGui.SetClipboardText(f);
            collageFile = null;
        }
        SetStatus(text, collageFailed);
    }
}
