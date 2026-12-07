using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Windows;

/// <summary>
/// The wardrobe: the designs as cards with a picture of your character wearing each one (mods included), organized by
/// Glamourer's own folders: a folder tree on the left, the cards of the chosen folder on the right, one section per
/// subfolder. Wear a design, try it on and go back, open it in Glamourer, delete it (undoable), mark favourites and
/// take the pictures.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Vector4 WearColor = new(0.28f, 0.52f, 0.33f, 1f);
    private static readonly Vector4 WearHover = new(0.34f, 0.62f, 0.40f, 1f);
    private static readonly Vector4 Gold = new(1f, 0.82f, 0.25f, 1f);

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
    private string wardrobeKey = string.Empty;

    private void DrawViewSwitch()
    {
        var gallery = plugin.Configuration.DesignGallery;
        if (ImGui.RadioButton(T("Wardrobe", "Vestidor"), gallery) && !gallery)
            SetGallery(true);
        Tooltip(T("Cards with a picture of your character wearing each design, by folder.", "Tarjetas con una foto de tu personaje con cada diseño puesto, por carpetas."));
        ImGui.SameLine();
        if (ImGui.RadioButton(T("List", "Lista"), !gallery) && gallery)
            SetGallery(false);
        Tooltip(T("The table, with type, folder, tags and the tools to organize designs.", "La tabla, con tipo, carpeta, etiquetas y las herramientas para ordenar diseños."));
    }

    private void SetGallery(bool on)
    {
        plugin.Configuration.DesignGallery = on;
        plugin.SaveConfig();
    }

    private int CompareDesigns(DesignEntry a, DesignEntry b)
    {
        var favs = plugin.Configuration.FavoriteDesigns;
        var f = favs.Contains(b.Id).CompareTo(favs.Contains(a.Id));
        return f != 0 ? f : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
    }

    /// <summary>Rebuilds the folder tree when the filtered designs or the favourites change.</summary>
    private void RefreshWardrobe(List<DesignEntry> rows)
    {
        var favs = plugin.Configuration.FavoriteDesigns;
        var key = $"{favs.Count}\n{string.Join(',', favs)}";
        if (ReferenceEquals(rows, wardrobeSource) && key == wardrobeKey)
            return;
        wardrobeSource = rows;
        wardrobeKey = key;
        var root = new FolderNode();
        foreach (var d in rows)
        {
            var node = root;
            if (d.Folder.Length > 0)
                foreach (var part in d.Folder.Split('/'))
                {
                    var path = node.Path.Length == 0 ? part : $"{node.Path}/{part}";
                    var child = node.Children.FirstOrDefault(c => c.Path == path);
                    if (child == null)
                        node.Children.Add(child = new FolderNode { Name = part, Path = path });
                    node = child;
                }
            node.Designs.Add(d);
        }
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
                DrawFolderTree();
        }
        ImGui.TableNextColumn();
        using var cards = ImRaii.Child("##wardrobecards", ImGui.GetContentRegionAvail(), false);
        if (cards)
            DrawFolderCards();
    }

    private void SelectFolder(string? path)
    {
        plugin.Configuration.WardrobeFolder = path;
        plugin.SaveConfig();
    }

    private void DrawFolderTree()
    {
        var selected = plugin.Configuration.WardrobeFolder;
        const ImGuiTreeNodeFlags leaf = ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanAvailWidth;
        ImGui.TreeNodeEx($"{T("All designs", "Todos los diseños")} ({wardrobeTree.Total})###all", leaf | (selected == null ? ImGuiTreeNodeFlags.Selected : 0));
        if (ImGui.IsItemClicked())
            SelectFolder(null);
        using (ImRaii.PushColor(ImGuiCol.Text, Gold))
            ImGui.TreeNodeEx($"{T("Favourites", "Favoritos")} ({wardrobeFavorites.Count})###favs", leaf | (selected == FavoritesKey ? ImGuiTreeNodeFlags.Selected : 0));
        if (ImGui.IsItemClicked())
            SelectFolder(FavoritesKey);
        Tooltip(T("Designs marked with the star of their card.", "Diseños marcados con la estrella de su tarjeta."));
        ImGui.Separator();
        if (wardrobeTree.Designs.Count > 0)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Orange))
                ImGui.TreeNodeEx($"{T("(root)", "(raíz)")} ({wardrobeTree.Designs.Count})###root", leaf | (selected == string.Empty ? ImGuiTreeNodeFlags.Selected : 0));
            if (ImGui.IsItemClicked())
                SelectFolder(string.Empty);
            Tooltip(T("Designs outside any folder. The List view can move them to the folder of their type.",
                      "Diseños fuera de cualquier carpeta. La vista Lista puede moverlos a la carpeta de su tipo."));
        }
        foreach (var c in wardrobeTree.Children)
            DrawFolderNode(c, selected);
    }

    private void DrawFolderNode(FolderNode n, string? selected)
    {
        var flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.OpenOnDoubleClick | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (n.Children.Count == 0)
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (selected == n.Path)
            flags |= ImGuiTreeNodeFlags.Selected;
        // Open the way to the selected folder.
        if (selected != null && selected.StartsWith(n.Path + "/", StringComparison.Ordinal))
            ImGui.SetNextItemOpen(true, ImGuiCond.Once);
        var open = ImGui.TreeNodeEx($"{n.Name} ({n.Total})###{n.Path}", flags);
        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            SelectFolder(n.Path);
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

    private void DrawSection(FolderNode n, string label)
    {
        if (n.Designs.Count == 0)
            return;
        ImGui.Spacing();
        var open = ImGui.CollapsingHeader($"{label.Replace("/", "  ›  ")}  ({n.Designs.Count})###sec{n.Path}", ImGuiTreeNodeFlags.DefaultOpen);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            SelectFolder(n.Path);
        Tooltip(T("Right click: open this folder alone.", "Clic derecho: abrir solo esta carpeta."));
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

        using (ImRaii.Disabled(PicturesBusy))
        {
            if (wardrobe.Trying != null || wardrobe.HasSavedState)
            {
                using (ImRaii.PushColor(ImGuiCol.Button, WearColor).Push(ImGuiCol.ButtonHovered, WearHover))
                    if (ImGui.Button(T("Back to my look", "Volver a mi aspecto")))
                        ShowResult(wardrobe.EndTry(), T("Your previous look is back.", "Vuelves a tener tu aspecto de antes."));
                Tooltip(T("Puts back what you wore before trying designs on.", "Devuelve lo que llevabas antes de probarte diseños."));
                ImGui.SameLine();
            }
            if (ImGui.Button(T("Revert to game look", "Quitar glamour")))
                ShowResult(wardrobe.Revert(), T("Back to your game gear (and Glamourer automation).", "Vuelves a tu equipo del juego (y la automatización de Glamourer)."));
            Tooltip(T("Glamourer's “revert to automation”: your real gear plus the automation set, if any.",
                      "El “volver a la automatización” de Glamourer: tu equipo real más el conjunto automático, si lo hay."));
        }
        ImGui.SameLine();
        ImGui.TextColored(Muted, "|");
        ImGui.SameLine();

        // Pictures
        if (PicturesBusy)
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
            using (ImRaii.Disabled(missing.Count == 0 || !Wardrobe.HasCharacter))
                if (ImGui.Button(TF("Missing pictures ({0})", "Fotos que faltan ({0})", missing.Count)))
                    StartPictures(missing);
            Tooltip(cfg.StudioPictures
                ? T("Glamourer dresses the game's fitting room with each design (mods included) and its picture is saved. Your character is not touched. Only the designs shown (the folder chosen on the left).",
                    "Glamourer viste el probador del juego con cada diseño (mods incluidos) y se guarda su foto. Tu personaje no se toca. Solo los diseños mostrados (la carpeta elegida a la izquierda).")
                : T("Puts on each design (with its mods), waits a moment and takes a picture of your character. At the end your look is put back. Only the designs shown (the folder chosen on the left).",
                    "Se pone cada diseño (con sus mods), espera un momento y hace una foto de tu personaje. Al final vuelves a tu aspecto. Solo los diseños mostrados (la carpeta elegida a la izquierda).")
                  + "\n" + PicturesScope(missing.Count));
            ImGui.SameLine();
            using (ImRaii.Disabled(shown.Count == 0 || !Wardrobe.HasCharacter))
                if (ImGui.Button(TF("Retake all ({0})", "Repetir todas ({0})", shown.Count)))
                    ImGui.OpenPopup("##retakeall");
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
            using (ImRaii.PushFont(UiBuilder.IconFont))
                if (ImGui.Button(FontAwesomeIcon.Camera.ToIconString() + "##picmenu"))
                    ImGui.OpenPopup("##picsettings");
            Tooltip(T("More picture options: outdated, retake, wait and framing.", "Más opciones de foto: desfasadas, repetir, espera y encuadre."));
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

        ImGui.SameLine(ImGui.GetContentRegionMax().X - S(110));
        ImGui.SetNextItemWidth(S(110));
        var scale = cfg.CardScale;
        if (ImGui.SliderFloat("##cardscale", ref scale, 0.6f, 2f, T("size %.1f", "tamaño %.1f")))
            cfg.CardScale = scale;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("Size of the cards.", "Tamaño de las tarjetas."));
    }

    private void DrawPictureSettings(List<DesignEntry> rows)
    {
        using var popup = ImRaii.Popup("##picsettings");
        if (!popup)
            return;
        var cfg = plugin.Configuration;
        var thumbs = plugin.Thumbnails;
        var studio = cfg.StudioPictures;
        if (ImGui.RadioButton(T("Fitting room (studio)", "Probador (estudio)"), studio))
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
        var outdated = ShownDesigns().Where(d => thumbs.Outdated(d.Id)).ToList();
        using (ImRaii.Disabled(outdated.Count == 0 || !Wardrobe.HasCharacter))
            if (ImGui.Selectable(TF("Retake outdated pictures ({0})", "Repetir fotos desfasadas ({0})", outdated.Count)))
                StartPictures(outdated);
        Tooltip(T("Designs changed after their picture was taken.", "Diseños que cambiaron después de hacerles la foto."));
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

    private bool PicturesBusy => plugin.Thumbnails.Busy || plugin.Studio.Busy;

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
        if (thumbs.Get(d.Id) is { } tex)
        {
            ImGui.Image(tex.Handle, size);
        }
        else
        {
            ImGui.Dummy(size);
            dl.AddRectFilled(p, p + size, ImGui.GetColorU32(ImGuiCol.FrameBg));
            var text = thumbs.Capturing == d.Id ? T("Taking…", "Haciendo…")
                       : thumbs.Has(d.Id) ? "…" : T("No picture", "Sin foto");
            var ts = ImGui.CalcTextSize(text);
            dl.AddText(p + (size - ts) / 2, ImGui.GetColorU32(Muted), text);
        }
        var hovered = ImGui.IsItemHovered();
        // The top strip holds the star and the marks: clicks there are theirs.
        var onMarks = ImGui.GetMousePos().Y < p.Y + ImGui.GetTextLineHeight() + S(8);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && !onMarks)
            ToggleTry(d);
        if (hovered)
            CardTooltip(d);
        if (ImGui.BeginPopupContextItem("##cardmenu"))
        {
            DrawCardMenu(d);
            ImGui.EndPopup();
        }
        if (trying || current)
            dl.AddRect(p, p + size, ImGui.GetColorU32(trying ? Green : WearHover), 0, ImDrawFlags.None, 2f);
        else if (hovered)
            dl.AddRect(p, p + size, ImGui.GetColorU32(ImGuiCol.ButtonHovered), 0, ImDrawFlags.None, 1f);

        // Star, outdated mark and issues over the picture
        var after = ImGui.GetCursorScreenPos();
        var fav = plugin.Configuration.FavoriteDesigns.Contains(d.Id);
        ImGui.SetCursorScreenPos(p + new Vector2(S(5), S(4)));
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(fav ? Gold : Muted with { W = 0.85f }, FontAwesomeIcon.Star.ToIconString());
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
            Tooltip(TF("{0} issues. Click to see them.", "{0} avisos. Clic para verlos.", issues));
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
        ImGui.SetCursorScreenPos(after);

        // Name
        var name = Fit(d.Name, w);
        var nameSize = ImGui.CalcTextSize(name);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (w - nameSize.X) / 2));
        ImGui.TextColored(trying ? Green : ImGui.GetStyle().Colors[(int)ImGuiCol.Text], name);
        if (name != d.Name)
            Tooltip(d.Name);

        // Wear (full width), then three equal icon buttons: try, edit, delete. Icons fit at any card size.
        var third = MathF.Floor((w - style.ItemSpacing.X * 2) / 3);
        var last = w - third * 2 - style.ItemSpacing.X * 2;
        using (ImRaii.Disabled(PicturesBusy))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, WearColor).Push(ImGuiCol.ButtonHovered, WearHover))
                if (ImGui.Button(Fit(T("Wear this", "Ponérmelo"), w - style.FramePadding.X * 2), new Vector2(w, 0)))
                    ShowResult(wardrobe.Wear(d.Id), TF("You are wearing “{0}”.", "Llevas puesto “{0}”.", d.Name));
            Tooltip(T("Applies the design and its mods to your character (Glamourer's apply).", "Aplica el diseño y sus mods a tu personaje (el aplicar de Glamourer)."));

            using (ImRaii.PushColor(ImGuiCol.Button, style.Colors[(int)ImGuiCol.ButtonActive], trying))
                if (IconButton(trying ? FontAwesomeIcon.Undo : FontAwesomeIcon.Bolt, "try", third))
                    ToggleTry(d);
            Tooltip(trying ? T("Back to the look you had before trying designs on.", "Volver al aspecto que tenías antes de probarte diseños.")
                           : T("Try it on: your current look is kept and “Back to my look” puts it back.",
                               "Probártelo: se guarda tu aspecto actual y “Volver a mi aspecto” lo devuelve."));
        }
        ImGui.SameLine();
        if (IconButton(FontAwesomeIcon.Edit, "edit", third))
            OpenInGlamourer(d);
        Tooltip(T("Edit: open it in Glamourer.", "Editar: abrirlo en Glamourer."));
        ImGui.SameLine();
        using (ImRaii.Disabled(PicturesBusy))
            if (IconButton(FontAwesomeIcon.Trash, "delete", last))
                PreviewDeleteDesigns(new[] { d });
        Tooltip(T("Delete the design in Glamourer (asks first; a copy is kept and “Undo design delete” brings it back).",
                  "Borrar el diseño en Glamourer (pregunta antes; se guarda una copia y “Deshacer borrar diseños” lo recupera)."));
    }

    /// <summary>A button showing only an icon, of the given width.</summary>
    private static bool IconButton(FontAwesomeIcon icon, string id, float width)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.Button($"{icon.ToIconString()}##{id}", new Vector2(width, 0));
    }

    /// <summary>Cuts a name with "…" so it fits in the card.</summary>
    private static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        var s = text;
        while (s.Length > 1 && ImGui.CalcTextSize(s + "…").X > width)
            s = s[..^1];
        return s.TrimEnd() + "…";
    }

    private void ToggleTry(DesignEntry d)
    {
        if (PicturesBusy)
            return;
        if (plugin.Wardrobe.Trying == d.Id)
            ShowResult(plugin.Wardrobe.EndTry(), T("Your previous look is back.", "Vuelves a tener tu aspecto de antes."));
        else
            ShowResult(plugin.Wardrobe.Try(d.Id), TF("Trying on “{0}”. “Back to my look” puts back what you wore.", "Probándote “{0}”. “Volver a mi aspecto” devuelve lo que llevabas.", d.Name));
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
        search = d.Name;
        onlyRule = null;
        forceTab = Tab.Issues;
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
        ImGui.TextColored(Muted, T("Click: try it on / back. Right click: pictures and more.", "Clic: probártelo / volver. Clic derecho: fotos y más."));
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
        using (ImRaii.Disabled(PicturesBusy))
            if (ImGui.MenuItem(T("Open in the studio", "Abrir en el estudio")))
                plugin.OpenStudio(d, false);
        if (ImGui.IsItemHovered())
            Tooltip(T("Shows this design in the game's fitting room, in a window with the live view and every step (to check it or to report a problem).",
                      "Muestra este diseño en el probador del juego, en una ventana con la vista en vivo y cada paso (para comprobarlo o para avisar de un problema)."));
        using (ImRaii.Disabled(!thumbs.Has(d.Id) || PicturesBusy))
            if (ImGui.MenuItem(T("Delete picture", "Borrar foto")))
                thumbs.DeletePicture(d.Id);
        ImGui.Separator();
        if (ImGui.MenuItem(T("Open in Glamourer", "Abrir en Glamourer")))
            OpenInGlamourer(d);
        if (designIssues.ContainsKey(d.Id) && ImGui.MenuItem(T("Show its issues", "Ver sus avisos")))
            ShowDesignIssues(d);
        var fav = plugin.Configuration.FavoriteDesigns.Contains(d.Id);
        if (ImGui.MenuItem(fav ? T("Remove from favourites", "Quitar de favoritos") : T("Add to favourites", "Añadir a favoritos")))
            ToggleFavorite(d.Id);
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
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Delete designs", "Borrar diseños"),
            Intro = T("The designs are deleted in Glamourer. Mod Curator keeps a copy of each in glamourer-backups/deleted, and “Undo design delete” creates them again in the same folder (their picture and star go with them). Mods are not touched.",
                      "Los diseños se borran en Glamourer. Mod Curator guarda una copia de cada uno en glamourer-backups/deleted, y “Deshacer borrar diseños” los vuelve a crear en la misma carpeta (con su foto y su estrella). Los mods no se tocan."),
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
