using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Data;
using Newtonsoft.Json.Linq;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// Wardrobe folders linked to Penumbra collections: the pictures of the designs inside are taken with that collection's
/// mods (people with one collection per character or concept). Right click a folder to link it, to make one subfolder
/// per collection, or to sort its designs into the folder of the collection their gear mods come from.
/// </summary>
public sealed partial class MainWindow
{
    private string collectionFilter = string.Empty;
    /// <summary>Folder whose "one subfolder per collection" window is open, and the collections ticked in it.</summary>
    private string? subfoldersFor;
    private readonly HashSet<Guid> subfolderPicks = new();
    private bool openSubfolders;

    /// <summary>Penumbra's collections of the last analysis, by name.</summary>
    private List<(Guid Id, string Name)> PenumbraCollections() =>
        plugin.Scanner.Latest?.Snapshot.Penumbra?.Collections.Select(c => (c.Id, c.Name))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList() ?? new List<(Guid, string)>();

    /// <summary>The link set on exactly this folder (not inherited from a parent).</summary>
    private Guid? OwnLink(string folder) =>
        plugin.Configuration.FolderCollections.FirstOrDefault(l => l.Key.Equals(folder, StringComparison.OrdinalIgnoreCase)) is { Key: not null } l
            ? l.Value
            : null;

    private void LinkFolder(string folder, Guid? collection, string name, bool quiet = false)
    {
        var links = plugin.Configuration.FolderCollections;
        foreach (var key in links.Keys.Where(k => k.Equals(folder, StringComparison.OrdinalIgnoreCase)).ToList())
            links.Remove(key);
        if (collection is { } id)
            links[folder] = id;
        plugin.SaveConfig();
        wardrobeSource = null;
        if (quiet)
            return;
        SetStatus(collection == null
            ? TF("“{0}” takes its pictures with your own collection again.", "“{0}” vuelve a hacer sus fotos con tu propia colección.", folder)
            : TF("The pictures of “{0}” will use the collection {1}. Retake them to see its mods.",
                 "Las fotos de “{0}” usarán la colección {1}. Repítelas para ver sus mods.", folder, name));
    }

    /// <summary>A small link icon at the right of a folder row: its own link (Penumbra's colour), inherited (faint) or broken (orange).</summary>
    private (FontAwesomeIcon Icon, Vector4 Color)? LinkBadge(string folder)
    {
        if (plugin.LinkBroken(folder))
            return (FontAwesomeIcon.Unlink, Orange);
        if (plugin.LinkedCollection(folder) is not { } link)
            return null;
        return (FontAwesomeIcon.Link, link.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) ? PenumbraColor : Muted);
    }

    private void LinkTooltip(string folder)
    {
        if (!ImGui.IsItemHovered())
            return;
        if (plugin.LinkBroken(folder))
            Tooltip(T("This folder is linked to a Penumbra collection that no longer exists: its pictures and its designs use your own collection. Right click to choose another.",
                      "Esta carpeta está vinculada a una colección de Penumbra que ya no existe: sus fotos y sus diseños usan tu propia colección. Clic derecho para elegir otra."));
        else if (plugin.LinkedCollection(folder) is { } link)
            Tooltip(link.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)
                ? TF("Pictures and “Wear this” use the collection {0}. Right click to change it.", "Las fotos y “Ponérmelo” usan la colección {0}. Clic derecho para cambiarla.", link.Name)
                : TF("Pictures and “Wear this” use the collection {0} (from “{1}”). Right click to change it.", "Las fotos y “Ponérmelo” usan la colección {0} (de “{1}”). Clic derecho para cambiarla.", link.Name, link.Folder));
    }

    /// <summary>Right-click menu of a folder of the wardrobe tree.</summary>
    private void DrawFolderMenu(string folder)
    {
        ImGui.TextColored(Accent, folder);
        ImGui.Separator();
        if (FindFolder(wardrobeTree, folder) is { Total: > 0 } node)
        {
            using (ImRaii.Disabled(PicturesBusy || plugin.Mcdf.Busy || !Wardrobe.HasCharacter))
                if (ImGui.MenuItem(TF("Save its {0} designs as .mcdf…", "Guardar sus {0} diseños como .mcdf…", node.Total)))
                    ExportFolder(folder, node.Designs.Concat(Descendants(node).SelectMany(c => c.Designs)));
            if (ImGui.IsItemHovered())
                Tooltip(FolderMcdfTooltip);
            ImGui.Separator();
        }
        ImGui.TextColored(Muted, T("Collection for its designs", "Colección para sus diseños"));
        var colls = PenumbraCollections();
        if (colls.Count == 0)
        {
            ImGui.TextColored(Muted, T("Penumbra is not loaded, or there is no analysis yet.", "Penumbra no está cargado o aún no hay análisis."));
            return;
        }
        var own = OwnLink(folder);
        var leaf = folder.Contains('/') ? folder[(folder.LastIndexOf('/') + 1)..] : folder;
        // A collection with the folder's name: offered first, never set by itself.
        if (own == null && colls.FirstOrDefault(c => CollectionLinks.FolderName(c.Name).Equals(leaf, StringComparison.OrdinalIgnoreCase)) is { Name: not null } same)
        {
            if (ImGui.MenuItem(TF("Use “{0}” (same name)", "Usar “{0}” (mismo nombre)", same.Name)))
                LinkFolder(folder, same.Id, same.Name);
        }
        var parent = folder.Contains('/') ? plugin.LinkedCollection(folder[..folder.LastIndexOf('/')]) : null;
        if (ImGui.MenuItem(parent is { } p
                ? TF("As its parent folder ({0})", "Como su carpeta superior ({0})", p.Name)
                : T("My own collection (no link)", "Mi propia colección (sin vínculo)"), own == null))
            LinkFolder(folder, null, string.Empty);
        // Plain menu items (a child window inside the popup didn't show for some players).
        if (colls.Count <= 10)
        {
            foreach (var c in colls)
                CollectionItem(folder, c, own);
        }
        else if (ImGui.BeginMenu(TF("Choose a collection ({0})", "Elegir una colección ({0})", colls.Count)))
        {
            ImGui.SetNextItemWidth(S(220));
            ImGui.InputTextWithHint("##collfilter", T("filter collections…", "filtrar colecciones…"), ref collectionFilter, 100);
            var any = false;
            foreach (var c in colls.Where(c => collectionFilter.Length == 0 || (c.Name ?? string.Empty).Contains(collectionFilter, StringComparison.CurrentCultureIgnoreCase)))
            {
                CollectionItem(folder, c, own);
                any = true;
            }
            if (!any)
                ImGui.TextColored(Muted, T("No collection matches.", "Ninguna colección coincide."));
            ImGui.EndMenu();
        }
        ImGui.Separator();
        if (ImGui.MenuItem(T("A subfolder for each collection…", "Una subcarpeta por colección…")))
            OpenSubfolders(folder);
        if (ImGui.IsItemHovered())
            Tooltip(T("Choose collections: each gets a subfolder here, already linked. Then drag designs into them, or sort them below.",
                      "Elige colecciones: cada una tiene una subcarpeta aquí, ya vinculada. Después arrastra diseños a ellas, u ordénalos abajo."));
        if (ImGui.MenuItem(T("Sort its designs by collection…", "Ordenar sus diseños por colección…")))
            SortByCollection(folder);
        if (ImGui.IsItemHovered())
            Tooltip(SortTooltip);
        var changed = ShownIn(folder).Where(plugin.PictureCollectionChanged).ToList();
        using (ImRaii.Disabled(changed.Count == 0 || PicturesBusy || !Wardrobe.HasCharacter))
            if (ImGui.MenuItem(TF("Retake pictures from another collection ({0})", "Repetir fotos de otra colección ({0})", changed.Count)))
                StartPictures(changed);
    }

    private void CollectionItem(string folder, (Guid Id, string Name) c, Guid? own)
    {
        var name = string.IsNullOrEmpty(c.Name) ? c.Id.ToString() : c.Name;
        if (ImGui.MenuItem($"{name}##{c.Id}", string.Empty, own == c.Id))
            LinkFolder(folder, c.Id, name);
    }

    private static string SortTooltip => T("Each design goes to the folder of the collection whose mods change most of its gear (pieces its own mod associations change don't count). Collections without a folder get one here. Preview first; can be undone.",
                                           "Cada diseño va a la carpeta de la colección cuyos mods cambian más piezas de su ropa (no cuentan las que cambian sus propias asociaciones de mods). Las colecciones sin carpeta reciben una aquí. Vista previa primero; se puede deshacer.");

    /// <summary>The designs of a folder and its subfolders, as the tree has them (with the filter).</summary>
    private List<DesignEntry> ShownIn(string folder) =>
        FindFolder(wardrobeTree, folder) is { } node ? node.Designs.Concat(Descendants(node).SelectMany(n => n.Designs)).ToList() : new List<DesignEntry>();

    // ------------------------------------------------------------------ one subfolder per collection

    private void OpenSubfolders(string folder)
    {
        subfoldersFor = folder;
        subfolderPicks.Clear();
        collectionFilter = string.Empty;
        openSubfolders = true;
    }

    private void DrawSubfolders()
    {
        if (openSubfolders)
        {
            ImGui.OpenPopup("##subfolders");
            openSubfolders = false;
        }
        if (subfoldersFor is not { } parent)
            return;
        ImGui.SetNextWindowSize(new Vector2(S(420), 0), ImGuiCond.Appearing);
        var open = true;
        if (!ImGui.BeginPopupModal(T("A subfolder for each collection", "Una subcarpeta por colección") + "###subfolders", ref open, ImGuiWindowFlags.NoSavedSettings))
        {
            if (!open)
                subfoldersFor = null;
            return;
        }
        ImGui.TextWrapped(TF("Tick the collections that get a subfolder in “{0}”. Each one is linked to its collection, so its pictures use its mods. The folders show up empty: drag designs into them, or use “Sort its designs by collection”.",
                             "Marca las colecciones que tendrán una subcarpeta en “{0}”. Cada una queda vinculada a su colección, así sus fotos usan sus mods. Las carpetas aparecen vacías: arrastra diseños a ellas o usa “Ordenar sus diseños por colección”.", parent));
        var linked = plugin.Configuration.FolderCollections.Values.ToHashSet();
        var colls = PenumbraCollections();
        ImGui.SetNextItemWidth(S(200));
        ImGui.InputTextWithHint("##subfilter", T("filter collections…", "filtrar colecciones…"), ref collectionFilter, 100);
        ImGui.SameLine();
        var shown = colls.Where(c => collectionFilter.Length == 0 || c.Name.Contains(collectionFilter, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (ImGui.SmallButton(T("All", "Todas")))
            subfolderPicks.UnionWith(shown.Where(c => !linked.Contains(c.Id)).Select(c => c.Id));
        ImGui.SameLine();
        if (ImGui.SmallButton(T("None", "Ninguna")))
            subfolderPicks.Clear();
        using (var list = ImRaii.Child("##subfolderlist", new Vector2(-1, Math.Min(shown.Count, 14) * ImGui.GetFrameHeightWithSpacing() + S(6)), true))
        {
            if (list)
            {
                foreach (var c in shown)
                {
                    var on = subfolderPicks.Contains(c.Id);
                    if (ImGui.Checkbox($"{c.Name}##{c.Id}", ref on))
                    {
                        if (on)
                            subfolderPicks.Add(c.Id);
                        else
                            subfolderPicks.Remove(c.Id);
                    }
                    if (linked.Contains(c.Id))
                    {
                        ImGui.SameLine();
                        var where = plugin.Configuration.FolderCollections.First(l => l.Value == c.Id).Key;
                        ImGui.TextColored(Muted, TF("already: {0}", "ya: {0}", where));
                    }
                }
            }
        }
        var picks = colls.Where(c => subfolderPicks.Contains(c.Id)).ToList();
        using (ImRaii.Disabled(picks.Count == 0))
        {
            if (IconTextButton(FontAwesomeIcon.FolderPlus, TF("Create {0} folders", "Crear {0} carpetas", picks.Count), "makesub"))
            {
                foreach (var c in picks)
                    LinkFolder($"{parent}/{CollectionLinks.FolderName(c.Name)}", c.Id, c.Name, true);
                SetStatus(TF("{0} folders linked to their collection in “{1}”.", "{0} carpetas vinculadas a su colección en “{1}”.", picks.Count, parent));
                subfoldersFor = null;
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
        {
            subfoldersFor = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    // ------------------------------------------------------------------ sort designs by collection

    private Snapshot? modKeysFor;
    private Dictionary<string, HashSet<string>> modKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Proposes moving each design of <paramref name="scope"/> (null: every design) to the folder of the collection
    /// its gear mods come from. Collections without a linked folder get one under the scope (linked when applied).
    /// </summary>
    private void SortByCollection(string? scope)
    {
        var snap = plugin.Scanner.Latest?.Snapshot;
        if (snap?.Penumbra is not { } pen || snap.Glamourer is not { } glam)
        {
            SetStatus(T("Penumbra is not loaded, or there is no analysis yet.", "Penumbra no está cargado o aún no hay análisis."), true);
            return;
        }
        if (!ReferenceEquals(modKeysFor, snap))
        {
            modKeysFor = snap;
            modKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in pen.Mods)
                if (DesignPieces.ModKeys(m.Files.AllPaths) is { Count: > 0 } keys)
                    modKeys[m.Dir] = keys;
        }
        var collections = pen.Collections
            .Select(c => (c.Id, (IReadOnlyCollection<string>)c.Settings.Where(s => s.Value.Enabled).Select(s => s.Key).ToList()))
            .ToList();
        var names = pen.Collections.ToDictionary(c => c.Id, c => c.Name);
        var links = plugin.Configuration.FolderCollections;
        var baseFolder = scope ?? "Collections";
        var items = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        var newLinks = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var moves = new List<(DesignEntry, string, string, bool)>();
        int unclear = 0, placed = 0;
        foreach (var d in glam.Designs.Where(d => scope == null || CollectionLinks.IsInside(d.Folder, scope)))
        {
            var keys = new List<string>();
            if (plugin.Glamourer.Design(d.Id)?["Equipment"] is JObject eq)
            {
                foreach (var (slot, _, _) in DesignPieces.Slots)
                {
                    if (eq[slot] is not JObject e || e.Value<bool?>("Apply") != true || e.Value<ulong?>("ItemId") is not { } item || item == 0 || item > uint.MaxValue)
                        continue;
                    if (items.GetRowOrDefault((uint)item) is { } row && DesignPieces.ItemKey(slot, row.ModelMain) is { } key)
                        keys.Add(key);
                }
            }
            if (DesignPieces.Suggest(keys, modKeys, collections, d.Mods.Select(m => m.Directory).ToList()) is not { } best)
            {
                unclear++;
                continue;
            }
            // The folder linked to that collection (one inside the scope first), else a new one under the scope.
            var target = links.Where(l => l.Value == best.Collection).Select(l => l.Key)
                             .OrderBy(f => CollectionLinks.IsInside(f, baseFolder) ? 0 : 1).FirstOrDefault()
                         ?? newLinks.FirstOrDefault(l => l.Value == best.Collection).Key
                         ?? $"{baseFolder}/{CollectionLinks.FolderName(names[best.Collection])}";
            if (!links.Values.Contains(best.Collection))
                newLinks[target] = best.Collection;
            if (CollectionLinks.IsInside(d.Folder, target))
            {
                placed++;
                continue;
            }
            moves.Add((d, target, TF("Its gear mods come from {0}: {1} of its {2} pieces.", "Los mods de su ropa son de {0}: {1} de sus {2} piezas.",
                                     names[best.Collection], best.Pieces, best.Of), false));
        }
        if (moves.Count == 0)
        {
            SetStatus(TF("Nothing to move: {0} designs are already in the folder of their collection, and {1} don't use mods only one collection has.",
                         "Nada que mover: {0} diseños ya están en la carpeta de su colección y {1} no usan mods que solo tenga una colección.", placed, unclear));
            return;
        }
        PreviewDesignMoves(T("Sort designs by collection", "Ordenar diseños por colección"), moves,
            T("Each design goes to the folder of the collection whose mods change most of its gear, so its picture is taken with those mods. ",
              "Cada diseño va a la carpeta de la colección cuyos mods cambian más piezas de su ropa, para que su foto se haga con esos mods. ")
            + (newLinks.Count > 0
                ? TF("{0} new folders are linked to their collection when you apply. ", "Al aplicar se vinculan {0} carpetas nuevas a su colección. ", newLinks.Count)
                : string.Empty)
            + TF("{0} designs don't use mods only one collection has and stay where they are. You can change any target (use / for subfolders). ",
                 "{0} diseños no usan mods que solo tenga una colección y se quedan donde están. Puedes cambiar cualquier destino (usa / para subcarpetas). ", unclear),
            edits =>
            {
                foreach (var (folder, id) in newLinks)
                    if (edits.Any(e => string.Equals(e.Folder, folder, StringComparison.OrdinalIgnoreCase)))
                        LinkFolder(folder, id, names[id], true);
            });
    }
}
