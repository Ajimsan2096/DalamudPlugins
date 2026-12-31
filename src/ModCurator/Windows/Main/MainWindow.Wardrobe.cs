using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// The wardrobe: the designs as cards with a picture of your character wearing each one (mods included), organized by
/// Glamourer's own folders: a folder tree on the left, the cards of the chosen folder on the right, one section per
/// subfolder. Wear a design, try it on and go back, open it in Glamourer, delete it (undoable), mark favourites and
/// take the pictures.
/// </summary>
public sealed partial class MainWindow
{
    private static Vector4 WearColor => PluginTheme.Fill(new(0.28f, 0.52f, 0.33f, 1f), 1f);
    private static Vector4 WearHover => PluginTheme.Fill(new(0.34f, 0.62f, 0.40f, 1f), 1f);

    /// <summary>Value of <see cref="Configuration.WardrobeFolder"/> that shows the favourites.</summary>
    private const string FavoritesKey = "★";

    /// <summary>A folder of the wardrobe tree: its designs and subfolders (only those with designs that pass the filter).</summary>
    private sealed class FolderNode
    {
        public string Name = string.Empty;
        public string Path = string.Empty;
        public readonly List<FolderNode> Children = new();
        public readonly List<DesignEntry> Designs = new();
        public int Total;
    }

    private FolderNode wardrobeTree = new();
    private List<DesignEntry> wardrobeFavorites = new();
    private List<DesignEntry>? wardrobeSource;
    private int wardrobeKey;
    /// <summary>Designs shown for the chosen folder, rebuilt only when the tree or the folder changes.</summary>
    private List<DesignEntry>? shownCache;
    private string? shownFolder;

    private int CompareDesigns(DesignEntry a, DesignEntry b)
    {
        var favs = plugin.Configuration.FavoriteDesigns;
        var f = favs.Contains(b.Id).CompareTo(favs.Contains(a.Id));
        return f != 0 ? f : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
    }

    /// <summary>Rebuilds the folder tree when the filtered designs or the favourites change.</summary>
    private void RefreshWardrobe(List<DesignEntry> rows)
    {
        // A cheap fingerprint of the favourites (no strings built every frame).
        var favs = plugin.Configuration.FavoriteDesigns;
        var key = favs.Count;
        foreach (var f in favs)
            key = key * 31 ^ f.GetHashCode();
        foreach (var (folder, id) in plugin.Configuration.FolderCollections)
            key = key * 31 ^ folder.GetHashCode() ^ id.GetHashCode();
        if (ReferenceEquals(rows, wardrobeSource) && key == wardrobeKey)
            return;
        shownCache = null;
        wardrobeSource = rows;
        wardrobeKey = key;
        var root = new FolderNode();
        FolderNode NodeOf(string folder)
        {
            var node = root;
            if (folder.Length > 0)
                foreach (var part in folder.Split('/'))
                {
                    var path = node.Path.Length == 0 ? part : $"{node.Path}/{part}";
                    var child = node.Children.FirstOrDefault(c => c.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
                    if (child == null)
                        node.Children.Add(child = new FolderNode { Name = part, Path = path });
                    node = child;
                }
            return node;
        }
        foreach (var d in rows)
            NodeOf(d.Folder).Designs.Add(d);
        // Folders linked to a collection show up even before they hold a design, so cards can be dropped on them.
        foreach (var folder in plugin.Configuration.FolderCollections.Keys)
            if (folder.Trim('/').Length > 0)
                NodeOf(folder.Trim('/'));
        Finish(root);
        wardrobeTree = root;
        wardrobeFavorites = rows.Where(d => favs.Contains(d.Id)).ToList();
        wardrobeFavorites.Sort(CompareDesigns);

        int Finish(FolderNode n)
        {
            n.Designs.Sort(CompareDesigns);
            n.Children.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
            n.Total = n.Designs.Count + n.Children.Sum(Finish);
            return n.Total;
        }
    }

    private static FolderNode? FindFolder(FolderNode root, string path)
    {
        if (root.Path == path)
            return root;
        foreach (var c in root.Children)
            if (path == c.Path || path.StartsWith(c.Path + "/", StringComparison.Ordinal))
                return FindFolder(c, path);
        return null;
    }

    private void DrawWardrobe(List<DesignEntry> rows)
    {
        RefreshWardrobe(rows);
        DrawWardrobeBar(rows);
        DrawCompare();
        DrawSubfolders();
        CollageFinished();
        try
        {
            DrawWardrobeLayout();
        }
        finally
        {
            // A drag ends when the button is released: the next click on a card is a click again.
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                dragFromCard = false;
        }
    }

    private void DrawWardrobeLayout()
    {

        using var table = ImRaii.Table("##wardrobelayout", 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV);
        if (!table)
            return;
        ImGui.TableSetupColumn("##tree", ImGuiTableColumnFlags.WidthFixed, S(210));
        ImGui.TableSetupColumn("##cards", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        using (var tree = ImRaii.Child("##wardrobetree", ImGui.GetContentRegionAvail(), false))
        {
            if (tree)
            {
                plugin.Tutorial.AnchorWindow("wardrobe.tree");
                DrawFolderTree();
            }
        }
        ImGui.TableNextColumn();
        using var cards = ImRaii.Child("##wardrobecards", ImGui.GetContentRegionAvail(), false);
        if (cards)
        {
            plugin.Tutorial.AnchorWindow("wardrobe.cards");
            DrawFolderCards();
        }
    }

    private void SelectFolder(string? path)
    {
        plugin.Configuration.WardrobeFolder = path;
        plugin.SaveConfig();
    }

    private void DrawFolderTree()
    {
        var selected = plugin.Configuration.WardrobeFolder;
        ImGui.Dummy(new Vector2(0, S(2)));
        if (TreeRow(FontAwesomeIcon.LayerGroup, Accent, T("All designs", "Todos los diseños"), wardrobeTree.Total, selected == null, "all"))
            SelectFolder(null);
        if (ImGui.BeginPopupContextItem("##allmenu"))
        {
            if (ImGui.MenuItem(T("Sort all designs by collection…", "Ordenar todos los diseños por colección…")))
                SortByCollection(null);
            if (ImGui.IsItemHovered())
                Tooltip(SortTooltip);
            ImGui.EndPopup();
        }
        if (TreeRow(FontAwesomeIcon.Star, Gold, T("Favourites", "Favoritos"), wardrobeFavorites.Count, selected == FavoritesKey, "favs"))
            SelectFolder(FavoritesKey);
        Tooltip(T("Designs marked with the star of their card.", "Diseños marcados con la estrella de su tarjeta."));
        if (wardrobeTree.Designs.Count > 0)
        {
            if (TreeRow(FontAwesomeIcon.ExclamationTriangle, Orange, T("(root)", "(raíz)"), wardrobeTree.Designs.Count, selected == string.Empty, "root"))
                SelectFolder(string.Empty);
            FolderDropTarget(string.Empty);
            Tooltip(T("Designs outside any folder. Designs › Organize can move them to the folder of their type.",
                      "Diseños fuera de cualquier carpeta. Diseños › Ordenar puede moverlos a la carpeta de su tipo."));
        }
        ImGui.Spacing();
        Caption(T("Folders", "Carpetas"));
        foreach (var c in wardrobeTree.Children)
            DrawFolderNode(c, selected);
    }

    /// <summary>A row of the folder tree that is not a folder (all, favourites, root). True when clicked.</summary>
    private static bool TreeRow(FontAwesomeIcon icon, Vector4 color, string label, int count, bool selected, string id)
    {
        var p = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetTextLineHeight() + S(8);
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Header, Accent with { W = 0.22f }).Push(ImGuiCol.HeaderHovered, Accent with { W = 0.12f }))
            clicked = ImGui.Selectable($"##{id}", selected, ImGuiSelectableFlags.None, new Vector2(width, height));
        DrawRowContent(p, width, height, S(6), icon, color, label, count, selected);
        return clicked;
    }

    /// <summary>Icon, label and count (right aligned) drawn over a row.</summary>
    private static void DrawRowContent(Vector2 p, float width, float height, float x, FontAwesomeIcon icon, Vector4 color, string label, int count, bool selected,
                                       (FontAwesomeIcon Icon, Vector4 Color)? badge = null)
    {
        var dl = ImGui.GetWindowDrawList();
        var y = p.Y + (height - ImGui.GetTextLineHeight()) / 2;
        float iconW;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconW = ImGui.CalcTextSize(icon.ToIconString()).X;
            dl.AddText(new Vector2(p.X + x + (S(16) - iconW) / 2, y), ImGui.GetColorU32(color), icon.ToIconString());
        }
        var countText = count.ToString();
        var countW = ImGui.CalcTextSize(countText).X;
        var textColor = ImGui.GetStyle().Colors[(int)ImGuiCol.Text] with { W = selected ? 1f : 0.85f };
        var labelX = p.X + x + S(22);
        var room = p.X + width - countW - S(14) - labelX;
        if (badge is { } b)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var bw = ImGui.CalcTextSize(b.Icon.ToIconString()).X;
                dl.AddText(new Vector2(p.X + width - countW - S(14) - bw, y), ImGui.GetColorU32(b.Color), b.Icon.ToIconString());
                room -= bw + S(6);
            }
        }
        dl.AddText(new Vector2(labelX, y), ImGui.GetColorU32(textColor), Fit(label, room));
        dl.AddText(new Vector2(p.X + width - countW - S(8), y), ImGui.GetColorU32(Muted), countText);
    }

    private void DrawFolderNode(FolderNode n, string? selected)
    {
        var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.FramePadding;
        if (n.Children.Count == 0)
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (selected == n.Path)
            flags |= ImGuiTreeNodeFlags.Selected;
        // Open the way to the selected folder.
        if (selected != null && selected.StartsWith(n.Path + "/", StringComparison.Ordinal))
            ImGui.SetNextItemOpen(true, ImGuiCond.Once);
        var p = ImGui.GetCursorScreenPos();
        var x = ImGui.GetTreeNodeToLabelSpacing();
        var width = ImGui.GetContentRegionAvail().X;
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Header, Accent with { W = 0.22f }).Push(ImGuiCol.HeaderHovered, Accent with { W = 0.12f })
                   .Push(ImGuiCol.FrameBg, Vector4.Zero))
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(S(4), S(4))))
            open = ImGui.TreeNodeEx($"###{n.Path}", flags);
        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            SelectFolder(n.Path);
        FolderDropTarget(n.Path);
        LinkTooltip(n.Path);
        var height = ImGui.GetItemRectSize().Y;
        if (ImGui.BeginPopupContextItem($"##foldermenu{n.Path}"))
        {
            try
            {
                DrawFolderMenu(n.Path);
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Folder menu failed");
                ImGui.TextColored(Muted, e.Message);
            }
            ImGui.EndPopup();
        }
        DrawRowContent(p, width, height, x - S(2), open && n.Children.Count > 0 ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder,
                       selected == n.Path ? Accent : Accent with { W = 0.65f }, n.Name, n.Total, selected == n.Path, LinkBadge(n.Path));
        if (open)
        {
            foreach (var c in n.Children)
                DrawFolderNode(c, selected);
            ImGui.TreePop();
        }
    }

    /// <summary>Card size: width, picture height and the whole card's height.</summary>
    private (float W, float ImgH, float CardH) CardSize()
    {
        var style = ImGui.GetStyle();
        var w = MathF.Round(S(150) * Math.Clamp(plugin.Configuration.CardScale, 0.6f, 2f));
        var imgH = MathF.Round(w * Thumbnails.Height / Thumbnails.Width);
        var cardH = imgH + style.ItemSpacing.Y + ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeightWithSpacing() + ImGui.GetFrameHeight();
        return (w, imgH, cardH);
    }

    private void DrawFolderCards()
    {
        var selected = plugin.Configuration.WardrobeFolder;
        if (selected == FavoritesKey)
        {
            if (wardrobeFavorites.Count == 0)
                Hint(T("No favourite designs yet: click the star of a card.", "Aún no hay diseños favoritos: pulsa la estrella de una tarjeta."));
            DrawGrid(wardrobeFavorites);
            return;
        }
        var node = selected == null ? wardrobeTree : FindFolder(wardrobeTree, selected);
        if (node != null && node.Total == 0 && selected != null && plugin.LinkedCollection(selected) is { } link && wardrobeFilter.Length == 0)
        {
            Hint(TF("This folder is empty and linked to the collection {0}: drag cards onto it in the tree, or right click the folder that holds the designs › Sort its designs by collection.",
                    "Esta carpeta está vacía y vinculada a la colección {0}: arrastra tarjetas sobre ella en el árbol, o clic derecho en la carpeta que tiene los diseños › Ordenar sus diseños por colección.", link.Name));
            return;
        }
        if (node == null || node.Total == 0)
        {
            Hint(T("No designs here match the filter.", "Ningún diseño de aquí coincide con el filtro."));
            return;
        }
        // The root alone: only its own designs (its folders are in the tree).
        if (selected == string.Empty)
        {
            DrawGrid(node.Designs);
            return;
        }
        // The folder's own designs first, then one section per subfolder that has designs. In "All" the loose designs
        // of the root get their own section, so they don't look like part of the first folder.
        if (selected == null && node.Children.Count > 0)
            DrawSection(node, T("(root)", "(raíz)"));
        else
            DrawGrid(node.Designs);
        var prefix = node.Path.Length == 0 ? 0 : node.Path.Length + 1;
        foreach (var sub in Descendants(node).Where(n => n.Designs.Count > 0))
            DrawSection(sub, sub.Path[prefix..]);
    }

    private static IEnumerable<FolderNode> Descendants(FolderNode n)
    {
        foreach (var c in n.Children)
        {
            yield return c;
            foreach (var d in Descendants(c))
                yield return d;
        }
    }

    private readonly HashSet<string> closedSections = new(StringComparer.Ordinal);

    /// <summary>A subfolder's cards under a header with its path and count; the header folds them.</summary>
    private void DrawSection(FolderNode n, string label)
    {
        if (n.Designs.Count == 0)
            return;
        ImGui.Dummy(new Vector2(0, S(6)));
        var open = !closedSections.Contains(n.Path);
        var p = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetTextLineHeight() + S(10);
        using (ImRaii.PushColor(ImGuiCol.HeaderHovered, Accent with { W = 0.10f }).Push(ImGuiCol.HeaderActive, Accent with { W = 0.16f }))
        {
            if (ImGui.Selectable($"##sec{n.Path}", false, ImGuiSelectableFlags.AllowItemOverlap, new Vector2(width, height)))
            {
                if (!closedSections.Remove(n.Path))
                    closedSections.Add(n.Path);
            }
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            SelectFolder(n.Path);
        FolderDropTarget(n.Path);
        var after = ImGui.GetCursorScreenPos();
        // The “save all” button sits on this row, after the name and the count, and has its own tooltip.
        var count = n.Designs.Count.ToString();
        var parts = label.Split('/');
        var buttonX = p.X + S(4 + 18 + 22 + 10 + 12 + 8) + ImGui.CalcTextSize(string.Join("  ›  ", parts)).X + ImGui.CalcTextSize(count).X;
        var mouse = ImGui.GetMousePos().X;
        if (mouse < buttonX || mouse > buttonX + SaveAllWidth())
            Tooltip(T("Click to fold. Right click: open this folder alone. Drop cards here to move them.", "Clic para plegar. Clic derecho: abrir solo esta carpeta. Suelta tarjetas aquí para moverlas."));
        var dl = ImGui.GetWindowDrawList();
        var y = p.Y + (height - ImGui.GetTextLineHeight()) / 2;
        var x = p.X + S(4);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(Muted), (open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString());
            x += S(18);
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(Accent), FontAwesomeIcon.FolderOpen.ToIconString());
            x += S(22);
        }
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            var text = last ? parts[i] : parts[i] + "  ›  ";
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(last ? ImGui.GetStyle().Colors[(int)ImGuiCol.Text] : Muted), text);
            x += ImGui.CalcTextSize(text).X;
        }
        var cs = ImGui.CalcTextSize(count);
        var pill = new Vector2(x + S(10), y - S(1));
        dl.AddRectFilled(pill, pill + cs + new Vector2(S(12), S(2)), ImGui.GetColorU32(Accent with { W = 0.18f }), S(8));
        dl.AddText(pill + new Vector2(S(6), S(1)), ImGui.GetColorU32(Accent), count);
        ImGui.SetCursorScreenPos(new Vector2(buttonX, p.Y + (height - ImGui.GetFrameHeight()) / 2));
        if (SaveAllButton(n.Path))
            ExportFolder(label, n.Designs);
        ImGui.SetCursorScreenPos(after);
        if (plugin.LinkedCollection(n.Path) is { } link)
        {
            var lx = buttonX + SaveAllWidth() + S(12);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                dl.AddText(new Vector2(lx, y), ImGui.GetColorU32(PenumbraColor), FontAwesomeIcon.Link.ToIconString());
                lx += ImGui.CalcTextSize(FontAwesomeIcon.Link.ToIconString()).X + S(6);
            }
            dl.AddText(new Vector2(lx, y), ImGui.GetColorU32(Muted), link.Name);
        }
        dl.AddLine(new Vector2(p.X, p.Y + height), new Vector2(p.X + width, p.Y + height), ImGui.GetColorU32(Accent with { W = 0.20f }));
        ImGui.Dummy(new Vector2(0, S(4)));
        if (open)
            DrawGrid(n.Designs);
    }

    /// <summary>Cards in rows that fill the width. Cards out of view are only a placeholder (their picture isn't loaded).</summary>
    private void DrawGrid(List<DesignEntry> designs)
    {
        if (designs.Count == 0)
            return;
        var (w, imgH, cardH) = CardSize();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var cols = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + spacing) / (w + spacing)));
        for (var i = 0; i < designs.Count; i++)
        {
            if (i % cols != 0)
                ImGui.SameLine();
            if (ImGui.IsRectVisible(new Vector2(w, cardH)))
                DrawCard(designs[i], w, imgH);
            else
                ImGui.Dummy(new Vector2(w, cardH));
        }
    }

    private void DrawWardrobeBar(List<DesignEntry> rows)
    {
        var wardrobe = plugin.Wardrobe;
        var thumbs = plugin.Thumbnails;
        var cfg = plugin.Configuration;
        using var card = Card(ImGui.GetContentRegionAvail().X, GlamourerColor);
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, S(6));

        // Row 1: search and filters (chips wrap to more lines when narrow).
        ImGui.SetNextItemWidth(S(190));
        ImGui.InputTextWithHint("##wardrobefilter", T("search designs…", "buscar diseños…"), ref wardrobeFilter, 200);
        plugin.Tutorial.Anchor("wardrobe.search");
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, TF("{0} designs", "{0} diseños", rows.Count));
        DrawWardrobeFilterChips();

        // Row 2: your look, pictures and the card size.
        using (ImRaii.Disabled(PicturesBusy))
        {
            if (wardrobe.Trying != null || wardrobe.HasSavedState)
            {
                using (ImRaii.PushColor(ImGuiCol.Button, WearColor).Push(ImGuiCol.ButtonHovered, WearHover))
                    if (IconTextButton(FontAwesomeIcon.UserCheck, T("Back to my look", "Volver a mi aspecto"), "backlook"))
                        ShowResult(wardrobe.EndTry(), T("Your previous look is back.", "Vuelves a tener tu aspecto de antes.") + wardrobe.CollectionNote);
                Tooltip(T("Puts back what you wore before trying designs on.", "Devuelve lo que llevabas antes de probarte diseños."));
                ImGui.SameLine();
            }
            var lookStart = ImGui.GetItemRectMin();
            if (IconTextButton(FontAwesomeIcon.Eraser, T("Back to game gear", "Volver al equipo del juego"), "revert"))
                ShowResult(wardrobe.Revert(), T("Back to your game gear (and Glamourer automation).", "Vuelves a tu equipo del juego (y la automatización de Glamourer).") + wardrobe.CollectionNote);
            if (wardrobe.Trying == null && !wardrobe.HasSavedState)
                lookStart = ImGui.GetItemRectMin();
            Tooltip(T("Glamourer's “revert to automation”: your real gear plus the automation set, if any.",
                      "El “volver a la automatización” de Glamourer: tu equipo real más el conjunto automático, si lo hay."));
            ImGui.SameLine();
            using (ImRaii.Disabled(ShownDesigns().Count == 0 || !Wardrobe.HasCharacter))
                if (IconTextButton(FontAwesomeIcon.Dice, T("Random", "Al azar"), "random"))
                    TryRandom();
            plugin.Tutorial.AnchorRect("wardrobe.revert", lookStart, ImGui.GetItemRectMax());
            Tooltip(T("Try on a random design from those shown (outfits and full looks first). “Back to my look” undoes it.",
                      "Probarte un diseño al azar de los mostrados (primero ropa y looks completos). “Volver a mi aspecto” lo deshace."));
        }
        ImGui.SameLine(0, S(18));

        // Pictures
        if (plugin.Studio.Busy || thumbs.Busy)
        {
            var (done, total) = plugin.Studio.Busy ? plugin.Studio.Progress : thumbs.Progress;
            done = Math.Max(0, done);
            ImGui.ProgressBar(total == 0 ? 0 : (float)done / total, new Vector2(S(200), 0), TF("Pictures {0}/{1}", "Fotos {0}/{1}", done, total));
            ImGui.SameLine();
            if (ImGui.Button(T("Stop", "Parar")))
            {
                thumbs.Stop();
                plugin.Studio.Stop();
            }
            Tooltip(plugin.Studio.Busy
                ? T("The pictures are taken in the game's fitting room: leave it open until they finish.", "Las fotos se hacen en el probador del juego: déjalo abierto hasta que terminen.")
                : T("Keep your character on screen and don't move the camera.", "Deja tu personaje en pantalla y no muevas la cámara."));
        }
        else
        {
            var shown = ShownDesigns();
            var missing = shown.Where(d => !thumbs.Has(d.Id)).ToList();
            using (ImRaii.Disabled(PicturesBusy || missing.Count == 0 || !Wardrobe.HasCharacter))
                if (IconTextButton(FontAwesomeIcon.Camera, TF("Missing pictures ({0})", "Fotos que faltan ({0})", missing.Count), "missingpics"))
                    StartPictures(missing);
            var picturesStart = ImGui.GetItemRectMin();
            Tooltip(cfg.StudioPictures
                ? T("Glamourer dresses the game's fitting room with each design (mods included) and its picture is saved. Your character is not touched. Only the designs shown (the folder chosen on the left).",
                    "Glamourer viste el probador del juego con cada diseño (mods incluidos) y se guarda su foto. Tu personaje no se toca. Solo los diseños mostrados (la carpeta elegida a la izquierda).")
                : T("Puts on each design (with its mods), waits a moment and takes a picture of your character. At the end your look is put back. Only the designs shown (the folder chosen on the left).",
                    "Se pone cada diseño (con sus mods), espera un momento y hace una foto de tu personaje. Al final vuelves a tu aspecto. Solo los diseños mostrados (la carpeta elegida a la izquierda).")
                  + "\n" + PicturesScope(missing.Count));
            ImGui.SameLine();
            using (ImRaii.Disabled(PicturesBusy || shown.Count == 0 || !Wardrobe.HasCharacter))
                if (IconTextButton(FontAwesomeIcon.Redo, TF("Retake all ({0})", "Repetir todas ({0})", shown.Count), "retakeall"))
                    ImGui.OpenPopup("##retakeall");
            plugin.Tutorial.AnchorRect("wardrobe.pictures", picturesStart, ImGui.GetItemRectMax());
            Tooltip(T("Takes again the picture of every design shown (the folder chosen on the left, with its subfolders), one by one.",
                      "Vuelve a hacer la foto de cada diseño mostrado (la carpeta elegida a la izquierda, con sus subcarpetas), uno a uno.")
                    + "\n" + PicturesScope(shown.Count));
            using (var confirm = ImRaii.Popup("##retakeall"))
            {
                if (confirm)
                {
                    ImGui.TextUnformatted(TF("Retake the pictures of {0} designs?", "¿Repetir las fotos de {0} diseños?", shown.Count));
                    ImGui.TextColored(Muted, PicturesScope(shown.Count));
                    if (ImGui.Button(T("Retake them", "Repetirlas")))
                    {
                        StartPictures(shown);
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    if (ImGui.Button(T("Cancel", "Cancelar")))
                        ImGui.CloseCurrentPopup();
                }
            }
            ImGui.SameLine();
            using (ImRaii.Disabled(PicturesBusy))
            using (ImRaii.PushFont(UiBuilder.IconFont))
                if (ImGui.Button(FontAwesomeIcon.Camera.ToIconString() + "##picmenu"))
                    ImGui.OpenPopup("##picsettings");
            plugin.Tutorial.Anchor("wardrobe.picmenu");
            Tooltip(T("More picture options: outdated, retake, collage, wait and framing.", "Más opciones de foto: desfasadas, repetir, collage, espera y encuadre."));
            DrawPictureSettings(rows);
        }
        if (!cfg.StudioPictures && !Plugin.GameGui.GameUiHidden && !Plugin.ClientState.IsGPosing)
        {
            ImGui.SameLine();
            using (ImRaii.PushFont(UiBuilder.IconFont))
                ImGui.TextColored(Orange, FontAwesomeIcon.ExclamationTriangle.ToIconString());
            Tooltip(T("Before taking pictures, hide the game interface (Scroll Lock by default) or use GPose, so menus and name plates don't show in them. Dalamud windows like this one are never in the pictures.",
                      "Antes de hacer fotos, oculta la interfaz del juego (Bloq Despl por defecto) o usa GPose, para que no salgan menús ni el nombre. Las ventanas de Dalamud, como esta, nunca salen en las fotos."));
        }

        SameLineAt(ImGui.GetContentRegionMax().X - S(110) - CardPad - S(24));
        Icon(FontAwesomeIcon.SearchPlus, Muted);
        ImGui.SameLine(0, S(6));
        ImGui.SetNextItemWidth(S(110));
        var scale = cfg.CardScale;
        if (ImGui.SliderFloat("##cardscale", ref scale, 0.6f, 2f, T("size %.1f", "tamaño %.1f")))
            cfg.CardScale = scale;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("Size of the cards.", "Tamaño de las tarjetas."));

        // Row 3, only with a selection: what to do with the selected cards.
        DrawSelectionBar();
    }

    private void DrawPictureSettings(List<DesignEntry> rows)
    {
        using var popup = ImRaii.Popup("##picsettings");
        if (!popup)
            return;
        var cfg = plugin.Configuration;
        var thumbs = plugin.Thumbnails;
        var studio = cfg.StudioPictures;
        if (ImGui.RadioButton(T("Fitting room", "Probador"), studio))
            cfg.StudioPictures = true;
        Tooltip(T("Glamourer dresses the game's fitting room with each design; the picture has a clean background and the same framing, and your character is not touched. Uses game internals: if a patch breaks it, switch to “My character”.",
                  "Glamourer viste el probador del juego con cada diseño; la foto tiene fondo limpio y el mismo encuadre, y tu personaje no se toca. Usa partes internas del juego: si un parche lo rompe, cambia a “Mi personaje”."));
        ImGui.SameLine();
        if (ImGui.RadioButton(T("My character", "Mi personaje"), !studio))
            cfg.StudioPictures = false;
        Tooltip(T("Puts each design on your character and photographs it on screen (hide the game interface first).",
                  "Te pone cada diseño y te fotografía en pantalla (oculta antes la interfaz del juego)."));
        if (studio != cfg.StudioPictures)
            plugin.SaveConfig();
        ImGui.Separator();
        var outdated = ShownDesigns().Where(d => thumbs.Outdated(d.Id) || plugin.PictureCollectionChanged(d)).ToList();
        using (ImRaii.Disabled(outdated.Count == 0 || !Wardrobe.HasCharacter))
            if (ImGui.Selectable(TF("Retake outdated pictures ({0})", "Repetir fotos desfasadas ({0})", outdated.Count)))
                StartPictures(outdated);
        Tooltip(T("Designs changed after their picture was taken, and pictures taken with another collection than the one of their folder.",
                  "Diseños que cambiaron después de hacerles la foto, y fotos hechas con otra colección que la de su carpeta."));
        using (ImRaii.Disabled(collageTask is { IsCompleted: false }))
            if (ImGui.Selectable(T("Save a collage of these pictures", "Guardar un collage de estas fotos")))
                ExportCollage();
        Tooltip(T("One image with the pictures of the designs shown (up to 144), saved in Pictures › Mod Curator. Handy to share a folder of looks.",
                  "Una imagen con las fotos de los diseños mostrados (hasta 144), guardada en Imágenes › Mod Curator. Útil para compartir una carpeta de looks."));
        ImGui.Separator();
        ImGui.SetNextItemWidth(S(180));
        var delay = cfg.ThumbnailDelay;
        if (ImGui.SliderFloat(T("Margin (seconds)", "Margen (segundos)"), ref delay, 0.3f, 6f, "%.1f"))
            cfg.ThumbnailDelay = delay;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("Extra time after each design has loaded (in the fitting room the plugin waits for the model to load first), for textures and mods. Raise it if some pictures come out half loaded.",
                  "Tiempo extra después de que cada diseño haya cargado (en el probador el plugin espera primero a que cargue el modelo), para texturas y mods. Súbelo si alguna foto sale a medio cargar."));
        using var framing = ImRaii.Disabled(cfg.StudioPictures);
        ImGui.SetNextItemWidth(S(180));
        var zoom = cfg.ThumbnailZoom;
        if (ImGui.SliderFloat(T("Framing", "Encuadre"), ref zoom, 0.7f, 1.5f, "%.2f"))
            cfg.ThumbnailZoom = zoom;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("1 = head to feet. Raise it if heads or hats are cut off, lower it for a closer picture.",
                  "1 = de la cabeza a los pies. Súbelo si se cortan cabezas o sombreros; bájalo para una foto más cercana."));
        ImGui.TextColored(Muted, TF("{0} pictures saved.", "{0} fotos guardadas.", thumbs.Count()));
    }

    /// <summary>The designs shown on the right: the chosen folder with its subfolders, the root, the favourites or all.</summary>
    private List<DesignEntry> ShownDesigns()
    {
        var selected = plugin.Configuration.WardrobeFolder;
        if (shownCache != null && shownFolder == selected)
            return shownCache;
        shownFolder = selected;
        return shownCache = BuildShown(selected);
    }

    private List<DesignEntry> BuildShown(string? selected)
    {
        if (selected == FavoritesKey)
            return wardrobeFavorites;
        if (selected == string.Empty)
            return wardrobeTree.Designs;
        var node = selected == null ? wardrobeTree : FindFolder(wardrobeTree, selected);
        return node == null ? new List<DesignEntry>() : node.Designs.Concat(Descendants(node).SelectMany(n => n.Designs)).ToList();
    }

    /// <summary>Roughly how long a run of pictures takes, for the tooltips.</summary>
    private string PicturesScope(int count)
    {
        var seconds = count * (Math.Clamp(plugin.Configuration.ThumbnailDelay, 0.3f, 10f) + 1.2f);
        return TF("About {0} min. Each design starts from your current look, waits until it has fully loaded and only then the picture is taken.",
                  "Unos {0} min. Cada diseño parte de tu aspecto actual, espera a que termine de cargar y solo entonces se hace la foto.",
                  Math.Max(1, (int)Math.Ceiling(seconds / 60)));
    }

    /// <summary>Pictures are being taken, or your character is being dressed to save a design: its look must not change.</summary>
    private bool PicturesBusy => plugin.Thumbnails.Busy || plugin.Studio.Busy || plugin.Mcdf.Dressing;

    /// <summary>Takes the pictures of these designs with the chosen method (the fitting room studio, or your character).</summary>
    private void StartPictures(List<DesignEntry> designs)
    {
        if (PicturesBusy)
            return;
        var started = plugin.Configuration.StudioPictures
            ? plugin.Studio.RunBatch(designs)
            : plugin.Thumbnails.Start(designs.Select(d => d.Id));
        if (started)
            SetStatus(TF("Taking {0} pictures…", "Haciendo {0} fotos…", designs.Count));
    }

    private void ShowResult(string? error, string ok) => SetStatus(error ?? ok, error != null);

    private void DrawCard(DesignEntry d, float w, float imgH)
    {
        using var id = ImRaii.PushId(d.Id.ToString());
        using var group = ImRaii.Group();
        var wardrobe = plugin.Wardrobe;
        var thumbs = plugin.Thumbnails;
        var style = ImGui.GetStyle();
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(w, imgH);
        var dl = ImGui.GetWindowDrawList();
        var trying = wardrobe.Trying == d.Id;
        var current = wardrobe.Current == d.Id;

        // Picture (click: try it on / back; right click: more)
        var round = S(8);
        ImGui.InvisibleButton("##picture", size);
        if (thumbs.Get(d.Id) is { } tex)
        {
            var (uv0, uv1) = CoverUv(tex.Size, size);
            dl.AddImageRounded(tex.Handle, p, p + size, uv0, uv1, 0xFFFFFFFF, round);
        }
        else
        {
            dl.AddRectFilled(p, p + size, ImGui.GetColorU32(ImGuiCol.FrameBg), round);
            var broken = thumbs.Broken(d.Id);
            var text = thumbs.Capturing == d.Id ? T("Taking…", "Haciendo…")
                       : broken ? T("Picture can't be read", "La foto no se puede leer")
                       : thumbs.Has(d.Id) ? T("Loading…", "Cargando…") : T("No picture", "Sin foto");
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var icon = (broken ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Camera).ToIconString();
                var isz = ImGui.CalcTextSize(icon);
                dl.AddText(p + new Vector2((size.X - isz.X) / 2, size.Y / 2 - isz.Y - S(4)), ImGui.GetColorU32(broken ? Orange : Muted with { W = 0.5f }), icon);
            }
            text = Fit(text, size.X - S(8));
            var ts = ImGui.CalcTextSize(text);
            dl.AddText(p + new Vector2((size.X - ts.X) / 2, size.Y / 2 + S(2)), ImGui.GetColorU32(Muted), text);
        }

        var hovered = ImGui.IsItemHovered();
        // The top strip holds the star and the marks: clicks there are theirs.
        var onMarks = ImGui.GetMousePos().Y < p.Y + ImGui.GetTextLineHeight() + S(8);
        // Click on release, so a drag onto a folder doesn't also try the design on.
        if (ImGui.IsItemDeactivated() && hovered && !onMarks && !dragFromCard)
        {
            if (ImGui.GetIO().KeyCtrl || ImGui.GetIO().KeyShift)
                ToggleSelected(d);
            else
                ToggleTry(d);
        }
        DesignDragSource(d);
        var picked = wardrobeSelected.Contains(d.Id);
        if (hovered)
            CardTooltip(d);
        if (ImGui.BeginPopupContextItem("##cardmenu"))
        {
            DrawCardMenu(d);
            ImGui.EndPopup();
        }
        if (picked)
        {
            dl.AddRectFilled(p, p + size, ImGui.GetColorU32(Accent with { W = 0.18f }), round);
            dl.AddRect(p, p + size, ImGui.GetColorU32(Accent), round, ImDrawFlags.None, S(3));
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var check = FontAwesomeIcon.CheckCircle.ToIconString();
                var cs = ImGui.CalcTextSize(check);
                var cp = p + new Vector2(S(6), size.Y - cs.Y - S(6));
                dl.AddCircleFilled(cp + cs / 2, cs.X * 0.62f, 0xC0000000);
                dl.AddText(cp, ImGui.GetColorU32(AccentOverDark), check);
            }
        }
        else if (trying || current)
            dl.AddRect(p, p + size, ImGui.GetColorU32(trying ? Green : WearHover), round, ImDrawFlags.None, S(2));
        else if (hovered)
            dl.AddRect(p, p + size, ImGui.GetColorU32(Accent with { W = 0.7f }), round, ImDrawFlags.None, S(1.5f));
        if (trying)
        {
            var label = T("Trying on", "Probándote");
            var ls = ImGui.CalcTextSize(label);
            var lp = new Vector2(p.X + (size.X - ls.X) / 2 - S(8), p.Y + size.Y - ls.Y - S(12));
            dl.AddRectFilled(lp, lp + ls + new Vector2(S(16), S(6)), ImGui.GetColorU32(Green with { W = 0.85f }), S(10));
            dl.AddText(lp + new Vector2(S(8), S(3)), PluginTheme.MarkOn(Green), label);
        }

        // Star, outdated mark and issues over the picture
        var after = ImGui.GetCursorScreenPos();
        var fav = plugin.Configuration.FavoriteDesigns.Contains(d.Id);
        ImGui.SetCursorScreenPos(p + new Vector2(S(5), S(4)));
        // A dark dot behind the star keeps it readable over light pictures.
        dl.AddCircleFilled(p + new Vector2(S(5), S(4)) + new Vector2(ImGui.GetTextLineHeight() / 2), ImGui.GetTextLineHeight() * 0.72f, 0x70000000);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(fav ? GoldOverDark : new Vector4(1, 1, 1, 0.6f), FontAwesomeIcon.Star.ToIconString());
        if (ImGui.IsItemClicked())
            ToggleFavorite(d.Id);
        Tooltip(fav ? T("Favourite (shown first). Click to remove it.", "Favorito (sale primero). Clic para quitarlo.")
                    : T("Mark as favourite (shown first).", "Marcar como favorito (sale primero)."));
        var right = p.X + w - S(5);
        if (designIssues.TryGetValue(d.Id, out var issues))
        {
            var label = $"{FontAwesomeIcon.ExclamationTriangle.ToIconString()}";
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                right -= ImGui.CalcTextSize(label).X;
                ImGui.SetCursorScreenPos(new Vector2(right, p.Y + S(4)));
                ImGui.TextColored(Orange, label);
            }
            if (ImGui.IsItemClicked())
                ShowDesignIssues(d);
            Tooltip(TF("{0} issues. Click to see them.", "{0} pendientes. Clic para verlos.", issues));
            right -= S(4);
        }
        if (thumbs.Outdated(d.Id))
        {
            var label = FontAwesomeIcon.History.ToIconString();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                right -= ImGui.CalcTextSize(label).X;
                ImGui.SetCursorScreenPos(new Vector2(right, p.Y + S(4)));
                ImGui.TextColored(Orange, label);
            }
            Tooltip(T("The design changed after this picture was taken. Right click the picture to take it again.",
                      "El diseño cambió después de hacer esta foto. Clic derecho en la foto para repetirla."));
        }
        if (plugin.PictureCollectionChanged(d))
        {
            var label = FontAwesomeIcon.Unlink.ToIconString();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                right -= ImGui.CalcTextSize(label).X + S(4);
                ImGui.SetCursorScreenPos(new Vector2(right, p.Y + S(4)));
                ImGui.TextColored(Orange, label);
            }
            Tooltip(plugin.LinkedCollection(d) is { } link
                ? TF("This picture was taken without the collection of its folder ({0}). Right click the picture to take it again.",
                     "Esta foto se hizo sin la colección de su carpeta ({0}). Clic derecho en la foto para repetirla.", link.Name)
                : T("This picture was taken with a collection its folder no longer uses. Right click the picture to take it again.",
                    "Esta foto se hizo con una colección que su carpeta ya no usa. Clic derecho en la foto para repetirla."));
        }
        ImGui.SetCursorScreenPos(after);

        // Name
        var name = Fit(d.Name, w);
        var nameSize = ImGui.CalcTextSize(name);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (w - nameSize.X) / 2));
        ImGui.TextColored(trying ? Green : ImGui.GetStyle().Colors[(int)ImGuiCol.Text], name);
        if (name != d.Name)
            Tooltip(d.Name);

        // Wear (full width), then four equal icon buttons: try, save as .mcdf, edit, delete. Icons fit at any card size.
        var gap = MathF.Min(style.ItemSpacing.X, S(4));
        var quarter = MathF.Floor((w - gap * 3) / 4);
        var last = w - quarter * 3 - gap * 3;
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, S(6));
        using (ImRaii.Disabled(PicturesBusy))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, WearColor).Push(ImGuiCol.ButtonHovered, WearHover))
                if (ImGui.Button(Fit(T("Wear this", "Ponérmelo"), w - style.FramePadding.X * 2), new Vector2(w, 0)))
                    ShowResult(wardrobe.Wear(d.Id), TF("You are wearing “{0}”.", "Llevas puesto “{0}”.", d.Name) + wardrobe.CollectionNote);
            Tooltip(T("Applies the design and its mods to your character (Glamourer's apply). In a folder linked to a collection, your character also moves to that collection.",
                      "Aplica el diseño y sus mods a tu personaje (el aplicar de Glamourer). En una carpeta vinculada a una colección, tu personaje pasa también a esa colección."));

            using (ImRaii.PushColor(ImGuiCol.Button, style.Colors[(int)ImGuiCol.ButtonActive], trying))
                if (IconButton(trying ? FontAwesomeIcon.Undo : FontAwesomeIcon.Bolt, "try", quarter))
                    ToggleTry(d);
            Tooltip(trying ? T("Back to the look you had before trying designs on.", "Volver al aspecto que tenías antes de probarte diseños.")
                           : T("Try it on: your current look is kept and “Back to my look” puts it back.",
                               "Probártelo: se guarda tu aspecto actual y “Volver a mi aspecto” lo devuelve."));
        }
        ImGui.SameLine(0, gap);
        using (ImRaii.Disabled(PicturesBusy || plugin.Mcdf.Busy || !Wardrobe.HasCharacter))
        using (ImRaii.PushColor(ImGuiCol.Text, Accent, plugin.Mcdf.Design == d.Id))
            if (IconButton(FontAwesomeIcon.FileExport, "mcdf", quarter))
                ExportMcdf(d);
        Tooltip(McdfTooltip);
        ImGui.SameLine(0, gap);
        if (IconButton(FontAwesomeIcon.Edit, "edit", quarter))
            OpenInGlamourer(d);
        Tooltip(T("Edit: open it in Glamourer.", "Editar: abrirlo en Glamourer."));
        ImGui.SameLine(0, gap);
        using (ImRaii.Disabled(PicturesBusy))
            if (IconButton(FontAwesomeIcon.Trash, "delete", last))
                PreviewDeleteDesigns(new[] { d });
        Tooltip(T("Delete the design in Glamourer (asks first; a copy is kept and Undo → “Deleted designs” brings it back).",
                  "Borrar el diseño en Glamourer (pregunta antes; se guarda una copia y Deshacer → “Diseños borrados” lo recupera)."));
    }

    /// <summary>A button showing only an icon, of the given width.</summary>
    private static bool IconButton(FontAwesomeIcon icon, string id, float width)
    {
        var danger = icon == FontAwesomeIcon.Trash;
        var bg = ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg];
        using var colors = ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(bg, 0.8f))
            .Push(ImGuiCol.ButtonHovered, danger ? Red with { W = 0.35f } : Accent with { W = 0.30f })
            .Push(ImGuiCol.ButtonActive, danger ? Red with { W = 0.5f } : Accent with { W = 0.45f });
        // No side padding: the icon stays whole in the smallest cards.
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, ImGui.GetStyle().FramePadding.Y));
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.Button($"{icon.ToIconString()}##{id}", new Vector2(width, 0));
    }

    private const string SaveAllLabel = ".mcdf";

    private static float SaveAllWidth()
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        var icon = ImGui.CalcTextSize(FontAwesomeIcon.FileExport.ToIconString()).X;
        font.Pop();
        return icon + ImGui.CalcTextSize(SaveAllLabel).X + S(6 + 16);
    }

    /// <summary>The button of a folder's header that saves all its designs.</summary>
    private bool SaveAllButton(string id)
    {
        var p = ImGui.GetCursorScreenPos();
        var size = new Vector2(SaveAllWidth(), ImGui.GetFrameHeight());
        bool clicked;
        using (ImRaii.Disabled(PicturesBusy || plugin.Mcdf.Busy || !Wardrobe.HasCharacter))
        {
            using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, S(6)))
                clicked = ImGui.Button($"##saveall{id}", size);
            var dl = ImGui.GetWindowDrawList();
            var color = ImGui.GetColorU32(ImGuiCol.Text);
            var at = p + new Vector2(S(8), (size.Y - ImGui.GetTextLineHeight()) / 2);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var icon = FontAwesomeIcon.FileExport.ToIconString();
                dl.AddText(at, color, icon);
                at.X += ImGui.CalcTextSize(icon).X + S(6);
            }
            dl.AddText(at, color, SaveAllLabel);
        }
        Tooltip(FolderMcdfTooltip);
        return clicked;
    }

    private static string FolderMcdfTooltip =>
        T("Save all the designs of this folder as .mcdf, one by one: you choose where, and your character puts on each design, waits until it has loaded and saves it in its own file. Your look comes back at the end. You can stop it at the bottom of the window.",
          "Guardar todos los diseños de esta carpeta como .mcdf, uno a uno: eliges dónde, y tu personaje se pone cada diseño, espera a que cargue y lo guarda en su propio archivo. Al final vuelves a tu aspecto. Se puede parar en la parte de abajo de la ventana.");

    /// <summary>Asks for a folder, then saves these designs in it one by one.</summary>
    private void ExportFolder(string label, IEnumerable<DesignEntry> shown)
    {
        var designs = shown.ToList();
        var last = plugin.Configuration.McdfFolder;
        var start = last != null && System.IO.Directory.Exists(last) ? last : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        fileDialog.OpenFolderDialog(TF("Where to save the {0} designs of “{1}”", "Dónde guardar los {0} diseños de “{1}”", designs.Count, label), (ok, folder) =>
        {
            if (!ok || string.IsNullOrWhiteSpace(folder))
                return;
            plugin.Configuration.McdfFolder = folder;
            plugin.SaveConfig();
            var error = PicturesBusy ? T("Wait until the pictures are finished.", "Espera a que terminen las fotos.") : plugin.Mcdf.StartAll(designs, folder);
            if (error != null)
                SetStatus(error, true);
        }, start, true);
    }

    private static string McdfTooltip =>
        T("Save as .mcdf to share it: puts the design on, waits until it has loaded and saves it with its mods in one file (Lightless, Player Sync and Brio can open it). You choose where first. “Back to my look” puts back what you wore.",
          "Guardar como .mcdf para compartirlo: te pone el diseño, espera a que cargue y lo guarda con sus mods en un archivo (lo abren Lightless, Player Sync y Brio). Antes eliges dónde. “Volver a mi aspecto” devuelve lo que llevabas.");

    /// <summary>Asks where to save the design's .mcdf, then dresses your character with it and saves it.</summary>
    private void ExportMcdf(DesignEntry d)
    {
        var folder = plugin.Configuration.McdfFolder;
        var start = folder != null && System.IO.Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        fileDialog.SaveFileDialog(TF("Save “{0}” to share it", "Guardar “{0}” para compartirlo", d.Name), McdfFile.Extension, McdfFile.NameFor(d.Name), McdfFile.Extension, (ok, file) =>
        {
            if (!ok || string.IsNullOrWhiteSpace(file))
                return;
            if (!file.EndsWith(McdfFile.Extension, StringComparison.OrdinalIgnoreCase))
                file += McdfFile.Extension;
            plugin.Configuration.McdfFolder = System.IO.Path.GetDirectoryName(file);
            plugin.SaveConfig();
            // Pictures may have started while the dialog was open.
            var error = PicturesBusy ? T("Wait until the pictures are finished.", "Espera a que terminen las fotos.") : plugin.Mcdf.Start(d, file);
            if (error != null)
                SetStatus(error, true);
        }, start, true);
    }

    private void ToggleTry(DesignEntry d)
    {
        if (PicturesBusy)
            return;
        if (plugin.Wardrobe.Trying == d.Id)
            ShowResult(plugin.Wardrobe.EndTry(), T("Your previous look is back.", "Vuelves a tener tu aspecto de antes.") + plugin.Wardrobe.CollectionNote);
        else
            ShowResult(plugin.Wardrobe.Try(d.Id), TF("Trying on “{0}”. “Back to my look” puts back what you wore.", "Probándote “{0}”. “Volver a mi aspecto” devuelve lo que llevabas.", d.Name) + plugin.Wardrobe.CollectionNote);
    }

    private void ToggleFavorite(Guid id)
    {
        var favs = plugin.Configuration.FavoriteDesigns;
        if (!favs.Remove(id))
            favs.Add(id);
        plugin.SaveConfig();
    }

    private void ShowDesignIssues(DesignEntry d)
    {
        ShowIssues(Tab.Designs, d.Name);
    }

    private void CardTooltip(DesignEntry d)
    {
        using var tip = ImRaii.Tooltip();
        ImGui.TextUnformatted(d.Name);
        ImGui.TextColored(Muted, d.Folder.Length == 0 ? T("(root)", "(raíz)") : d.Folder);
        ImGui.TextColored(Muted, DesignType(d));
        if (d.Tags.Count > 0)
            ImGui.TextColored(Muted, string.Join(", ", d.Tags));
        if (d.Mods.Count > 0)
        {
            ImGui.Separator();
            ImGui.TextUnformatted(TF("Mods ({0}):", "Mods ({0}):", d.Mods.Count));
            foreach (var m in d.Mods.Take(12))
                ImGui.BulletText(m.Name.Length > 0 ? m.Name : m.Directory);
            if (d.Mods.Count > 12)
                ImGui.TextColored(Muted, TF("…and {0} more", "…y {0} más", d.Mods.Count - 12));
        }
        ImGui.Separator();
        ImGui.TextColored(Muted, T("Click: try it on / back. Ctrl+click: select. Drag: move to a folder. Right click: pictures and more.",
                                   "Clic: probártelo / volver. Ctrl+clic: seleccionar. Arrastrar: mover a una carpeta. Clic derecho: fotos y más."));
    }

    private void DrawCardMenu(DesignEntry d)
    {
        var thumbs = plugin.Thumbnails;
        using (ImRaii.Disabled(PicturesBusy || !Wardrobe.HasCharacter))
        {
            if (ImGui.MenuItem(T("Take its picture", "Hacerle la foto")))
                StartPictures(new List<DesignEntry> { d });
            if (ImGui.IsItemHovered())
                Tooltip(plugin.Configuration.StudioPictures
                    ? T("In the game's fitting room, dressed by Glamourer (your character is not touched).", "En el probador del juego, vestido por Glamourer (tu personaje no se toca).")
                    : T("Puts it on, waits and takes the picture; then your look is put back.", "Te lo pones, espera y hace la foto; después vuelves a tu aspecto."));
            if (ImGui.MenuItem(T("Picture of my current look", "Foto de mi aspecto actual")) && thumbs.CaptureCurrent(d.Id))
                SetStatus(T("Taking the picture…", "Haciendo la foto…"));
            if (ImGui.IsItemHovered())
                Tooltip(T("Uses what your character wears now as this design's picture (nothing is applied).",
                          "Usa lo que lleva ahora tu personaje como foto de este diseño (no se aplica nada)."));
        }
        using (ImRaii.Disabled(PicturesBusy || plugin.Mcdf.Busy || !Wardrobe.HasCharacter))
            if (ImGui.MenuItem(T("Save as .mcdf to share…", "Guardar como .mcdf para compartir…")))
                ExportMcdf(d);
        if (ImGui.IsItemHovered())
            Tooltip(McdfTooltip);
        DrawAutomationMenu(d);
        using (ImRaii.Disabled(PicturesBusy))
            if (ImGui.MenuItem(T("Open in the fitting room", "Abrir en el probador")))
                plugin.OpenStudio(d, false);
        if (ImGui.IsItemHovered())
            Tooltip(T("Shows this design in the game's fitting room, in a window with the live view and every step (to check it or to report a problem).",
                      "Muestra este diseño en el probador del juego, en una ventana con la vista en vivo y cada paso (para comprobarlo o para avisar de un problema)."));
        if (ImGui.MenuItem(T("Use a picture from my computer…", "Usar una foto de mi ordenador…")))
            ChooseCustomPicture(d);
        if (ImGui.IsItemHovered())
            Tooltip(T("PNG, JPG, WEBP… of any size: it fills the card, cropped from the centre. It is kept until you remove it, even if you take new pictures.",
                      "PNG, JPG, WEBP… de cualquier tamaño: llena la tarjeta, recortada desde el centro. Se queda hasta que la quites, aunque hagas fotos nuevas."));
        if (thumbs.IsCustom(d.Id))
        {
            if (ImGui.MenuItem(T("Remove my picture", "Quitar mi foto")))
            {
                thumbs.RemoveCustom(d.Id);
                SetStatus(T("Your picture was removed.", "Se ha quitado tu foto."));
            }
        }
        else
        {
            using (ImRaii.Disabled(!thumbs.Has(d.Id) || PicturesBusy))
                if (ImGui.MenuItem(T("Delete picture", "Borrar foto")))
                    thumbs.DeletePicture(d.Id);
        }
        ImGui.Separator();
        if (ImGui.MenuItem(T("Open in Glamourer", "Abrir en Glamourer")))
            OpenInGlamourer(d);
        if (designIssues.ContainsKey(d.Id) && ImGui.MenuItem(T("Show its issues", "Ver sus pendientes")))
            ShowDesignIssues(d);
        var fav = plugin.Configuration.FavoriteDesigns.Contains(d.Id);
        if (ImGui.MenuItem(fav ? T("Remove from favourites", "Quitar de favoritos") : T("Add to favourites", "Añadir a favoritos")))
            ToggleFavorite(d.Id);
        ImGui.Separator();
        if (ImGui.MenuItem(wardrobeSelected.Contains(d.Id) ? T("Unselect", "Quitar de la selección") : T("Select (Ctrl+click)", "Seleccionar (Ctrl+clic)")))
            ToggleSelected(d);
        var other = wardrobeSelected.Count == 1 && !wardrobeSelected.Contains(d.Id) ? SelectedDesigns().FirstOrDefault() : null;
        using (ImRaii.Disabled(other == null))
            if (ImGui.MenuItem(other != null ? TF("Compare with “{0}”", "Comparar con “{0}”", other.Name) : T("Compare with the selected design", "Comparar con el diseño seleccionado")))
                Compare(other!, d);
        if (other == null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Tooltip(T("Select one design first (Ctrl+click), then use this on another.", "Selecciona primero un diseño (Ctrl+clic) y usa esto en otro."));
    }

    private readonly Dalamud.Interface.ImGuiFileDialog.FileDialogManager fileDialog = new();
    private string? lastPictureFolder;

    /// <summary>Opens a file picker; the chosen image becomes the design's picture.</summary>
    private void ChooseCustomPicture(DesignEntry d)
    {
        var filters = "Images{" + string.Join(',', Thumbnails.ImageExtensions) + "}";
        var start = lastPictureFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        fileDialog.OpenFileDialog(TF("Picture for {0}", "Foto para {0}", d.Name), filters, (ok, files) =>
        {
            if (!ok || files.Count == 0)
                return;
            lastPictureFolder = System.IO.Path.GetDirectoryName(files[0]);
            var error = plugin.Thumbnails.SetCustom(d.Id, files[0]);
            SetStatus(error ?? TF("New picture for {0}.", "Nueva foto para {0}.", d.Name), error != null);
        }, 1, start, true);
    }

    /// <summary>
    /// UVs that make a picture fill a box without stretching ("cover"): the longer side is cropped equally on both ends,
    /// so any image adapts to the card's size and shape.
    /// </summary>
    private static (Vector2 Uv0, Vector2 Uv1) CoverUv(Vector2 image, Vector2 box)
    {
        if (image.X <= 0 || image.Y <= 0 || box.X <= 0 || box.Y <= 0)
            return (Vector2.Zero, Vector2.One);
        var imageAspect = image.X / image.Y;
        var boxAspect = box.X / box.Y;
        if (imageAspect > boxAspect)
        {
            var keep = boxAspect / imageAspect;
            return (new Vector2((1 - keep) / 2, 0), new Vector2((1 + keep) / 2, 1));
        }
        var keepY = imageAspect / boxAspect;
        return (new Vector2(0, (1 - keepY) / 2), new Vector2(1, (1 + keepY) / 2));
    }

    /// <summary>Preview of deleting designs; the delete keeps a copy of each and can be undone.</summary>
    private void PreviewDeleteDesigns(IEnumerable<DesignEntry> designs)
    {
        var items = designs.Select(d => new PreviewItem
        {
            Label = d.Name,
            From = d.Folder.Length == 0 ? RootName : d.Folder,
            To = T("(deleted)", "(se borra)"),
            Note = d.Mods.Count > 0 ? TF("{0} mod associations.", "{0} mods asociados.", d.Mods.Count) : string.Empty,
            Tag = d,
            Picture = () => plugin.Thumbnails.Get(d.Id),
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Delete designs", "Borrar diseños"),
            Icon = FontAwesomeIcon.Trash,
            Danger = true,
            Gallery = true,
            Intro = T("The designs are deleted in Glamourer. Mod Curator keeps a copy of each in glamourer-backups/deleted, and Undo → “Deleted designs” creates them again in the same folder (their picture and star go with them). Mods are not touched.",
                      "Los diseños se borran en Glamourer. Mod Curator guarda una copia de cada uno en glamourer-backups/deleted, y Deshacer → “Diseños borrados” los vuelve a crear en la misma carpeta (con su foto y su estrella). Los mods no se tocan."),
            Items = items,
            LabelHeader = T("Design", "Diseño"),
            FromHeader = T("Folder", "Carpeta"),
            ToHeader = string.Empty,
            ApplyLabel = T("Delete {0} designs", "Borrar {0} diseños"),
            Busy = () => plugin.Designs.Busy || PicturesBusy,
            Apply = chosen =>
            {
                var (done, error) = plugin.Wardrobe.Delete(chosen.Select(i => (DesignEntry)i.Tag!));
                SetStatus(error != null ? TF("{0} designs deleted. {1}", "{0} diseños borrados. {1}", done, error)
                                        : TF("{0} designs deleted.", "{0} diseños borrados.", done), error != null);
            },
        });
    }
}
