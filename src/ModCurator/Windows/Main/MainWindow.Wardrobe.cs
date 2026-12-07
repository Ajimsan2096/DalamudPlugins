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
/// The wardrobe: the designs as cards with a picture of your character wearing each one (mods included). Wear a
/// design, try it on and go back, open it in Glamourer, delete it (undoable), mark favourites and take the pictures.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Vector4 WearColor = new(0.28f, 0.52f, 0.33f, 1f);
    private static readonly Vector4 WearHover = new(0.34f, 0.62f, 0.40f, 1f);
    private static readonly Vector4 Gold = new(1f, 0.82f, 0.25f, 1f);

    private bool onlyFavorites;
    private List<DesignEntry> wardrobeRows = new();
    private List<DesignEntry>? wardrobeSource;
    private string wardrobeKey = string.Empty;

    private void DrawViewSwitch()
    {
        var gallery = plugin.Configuration.DesignGallery;
        if (ImGui.RadioButton(T("Wardrobe", "Vestidor"), gallery) && !gallery)
            SetGallery(true);
        Tooltip(T("Cards with a picture of your character wearing each design.", "Tarjetas con una foto de tu personaje con cada diseño puesto."));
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

    private void DrawWardrobe(List<DesignEntry> rows)
    {
        DrawWardrobeBar(rows);
        var cfg = plugin.Configuration;
        var key = $"{onlyFavorites}\n{cfg.FavoriteDesigns.Count}\n{string.Join(',', cfg.FavoriteDesigns)}";
        if (!ReferenceEquals(rows, wardrobeSource) || key != wardrobeKey)
        {
            wardrobeSource = rows;
            wardrobeKey = key;
            wardrobeRows = rows.Where(d => !onlyFavorites || cfg.FavoriteDesigns.Contains(d.Id))
                .OrderByDescending(d => cfg.FavoriteDesigns.Contains(d.Id))
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        if (wardrobeRows.Count == 0)
        {
            Hint(onlyFavorites ? T("No favourite designs here yet: click the star of a card.", "Aún no hay diseños favoritos aquí: pulsa la estrella de una tarjeta.")
                               : T("No designs match the filter.", "Ningún diseño coincide con el filtro."));
            return;
        }

        using var child = ImRaii.Child("##wardrobe", Vector2.Zero, false);
        if (!child)
            return;
        var style = ImGui.GetStyle();
        var w = MathF.Round(S(150) * Math.Clamp(cfg.CardScale, 0.6f, 2f));
        var imgH = MathF.Round(w * Thumbnails.Height / Thumbnails.Width);
        var cardH = imgH + style.ItemSpacing.Y + ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeightWithSpacing() + ImGui.GetFrameHeight();
        var cols = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + style.ItemSpacing.X) / (w + style.ItemSpacing.X)));
        var lines = (wardrobeRows.Count + cols - 1) / cols;

        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(lines, cardH + style.ItemSpacing.Y);
        while (clipper.Step())
        {
            for (var line = clipper.DisplayStart; line < clipper.DisplayEnd; line++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var i = line * cols + c;
                    if (i >= wardrobeRows.Count)
                        break;
                    if (c > 0)
                        ImGui.SameLine();
                    DrawCard(wardrobeRows[i], w, imgH);
                }
            }
        }
        clipper.End();
        clipper.Destroy();
    }

    private void DrawWardrobeBar(List<DesignEntry> rows)
    {
        var wardrobe = plugin.Wardrobe;
        var thumbs = plugin.Thumbnails;
        var cfg = plugin.Configuration;

        if (wardrobe.Trying != null || wardrobe.HasSavedState)
        {
            using (ImRaii.PushColor(ImGuiCol.Button, WearColor).Push(ImGuiCol.ButtonHovered, WearHover))
            {
                using (ImRaii.Disabled(thumbs.Busy))
                    if (ImGui.Button(T("Back to my look", "Volver a mi aspecto")))
                        ShowResult(wardrobe.EndTry(), T("Your previous look is back.", "Vuelves a tener tu aspecto de antes."));
            }
            Tooltip(T("Puts back what you wore before trying designs on.", "Devuelve lo que llevabas antes de probarte diseños."));
            ImGui.SameLine();
        }
        using (ImRaii.Disabled(thumbs.Busy))
        {
            if (ImGui.Button(T("Revert to game look", "Quitar glamour")))
                ShowResult(wardrobe.Revert(), T("Back to your game gear (and Glamourer automation).", "Vuelves a tu equipo del juego (y la automatización de Glamourer)."));
        }
        Tooltip(T("Glamourer's “revert to automation”: your real gear plus the automation set, if any.",
                  "El “volver a la automatización” de Glamourer: tu equipo real más el conjunto automático, si lo hay."));

        ImGui.SameLine();
        ImGui.Checkbox(T("Only favourites", "Solo favoritos"), ref onlyFavorites);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(90));
        var scale = cfg.CardScale;
        if (ImGui.SliderFloat("##cardscale", ref scale, 0.6f, 2f, T("size %.1f", "tamaño %.1f")))
            cfg.CardScale = scale;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("Size of the cards.", "Tamaño de las tarjetas."));

        // Pictures
        if (thumbs.Busy)
        {
            var (done, total) = thumbs.Progress;
            ImGui.ProgressBar(total == 0 ? 0 : (float)done / total, new Vector2(S(220), 0), TF("Pictures {0}/{1}", "Fotos {0}/{1}", done, total));
            ImGui.SameLine();
            if (ImGui.Button(T("Stop", "Parar")))
                thumbs.Stop();
            ImGui.SameLine();
            ImGui.TextColored(Muted, T("Keep your character on screen and don't move the camera.", "Deja tu personaje en pantalla y no muevas la cámara."));
        }
        else
        {
            var missing = rows.Where(d => !thumbs.Has(d.Id)).Select(d => d.Id).ToList();
            var outdated = rows.Where(d => thumbs.Outdated(d.Id)).Select(d => d.Id).ToList();
            using (ImRaii.Disabled(missing.Count == 0 || !Wardrobe.HasCharacter))
                if (ImGui.Button(TF("Take missing pictures ({0})", "Hacer fotos que faltan ({0})", missing.Count)))
                    StartPictures(missing);
            Tooltip(T("Puts on each design (with its mods), waits a moment and takes a picture of your character. At the end your look is put back.",
                      "Se pone cada diseño (con sus mods), espera un momento y hace una foto de tu personaje. Al final vuelves a tu aspecto."));
            if (outdated.Count > 0)
            {
                ImGui.SameLine();
                using (ImRaii.Disabled(!Wardrobe.HasCharacter))
                    if (ImGui.Button(TF("Retake outdated ({0})", "Repetir desfasadas ({0})", outdated.Count)))
                        StartPictures(outdated);
                Tooltip(T("Designs changed after their picture was taken.", "Diseños que cambiaron después de hacerles la foto."));
            }
            ImGui.SameLine();
            using (ImRaii.Disabled(rows.Count == 0 || !Wardrobe.HasCharacter))
                if (ImGui.Button(TF("Retake all shown ({0})", "Repetir todas las mostradas ({0})", rows.Count)) && ImGui.GetIO().KeyCtrl)
                    StartPictures(rows.Select(d => d.Id).ToList());
            Tooltip(T("Hold Ctrl and click. Takes the picture of every design that matches the filter again.",
                      "Mantén Ctrl y haz clic. Vuelve a hacer la foto de todos los diseños que coinciden con el filtro."));
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Picture settings", "Ajustes de foto")))
                ImGui.OpenPopup("##picsettings");
            DrawPictureSettings();
        }
        if (!Plugin.GameGui.GameUiHidden && !Plugin.ClientState.IsGPosing)
            Hint(T("Tip: hide the game interface (Scroll Lock by default) or use GPose before taking pictures, so menus and name plates don't show in them. Dalamud windows like this one are never in the pictures.",
                   "Consejo: oculta la interfaz del juego (Bloq Despl por defecto) o usa GPose antes de hacer las fotos, para que no salgan menús ni el nombre. Las ventanas de Dalamud, como esta, nunca salen en las fotos."));
        ImGui.Spacing();
    }

    private void DrawPictureSettings()
    {
        using var popup = ImRaii.Popup("##picsettings");
        if (!popup)
            return;
        var cfg = plugin.Configuration;
        ImGui.SetNextItemWidth(S(180));
        var delay = cfg.ThumbnailDelay;
        if (ImGui.SliderFloat(T("Wait (seconds)", "Espera (segundos)"), ref delay, 0.5f, 6f, "%.1f"))
            cfg.ThumbnailDelay = delay;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("Time after putting on each design before the picture, so gear, mods and textures finish loading. Raise it if some pictures come out with the previous clothes.",
                  "Tiempo tras ponerse cada diseño antes de la foto, para que terminen de cargar ropa, mods y texturas. Súbelo si alguna foto sale con la ropa anterior."));
        ImGui.SetNextItemWidth(S(180));
        var zoom = cfg.ThumbnailZoom;
        if (ImGui.SliderFloat(T("Framing", "Encuadre"), ref zoom, 0.7f, 1.5f, "%.2f"))
            cfg.ThumbnailZoom = zoom;
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.SaveConfig();
        Tooltip(T("1 = head to feet. Raise it if heads or hats are cut off, lower it for a closer picture.",
                  "1 = de la cabeza a los pies. Súbelo si se cortan cabezas o sombreros; bájalo para una foto más cercana."));
        ImGui.TextColored(Muted, TF("{0} pictures saved.", "{0} fotos guardadas.", plugin.Thumbnails.Count()));
    }

    private void StartPictures(List<Guid> ids)
    {
        if (plugin.Thumbnails.Start(ids))
            SetStatus(TF("Taking {0} pictures…", "Haciendo {0} fotos…", ids.Count));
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

        // Wear
        var icon = ImGui.GetFrameHeight();
        var half = MathF.Floor((w - icon - style.ItemSpacing.X * 2) / 2);
        using (ImRaii.Disabled(plugin.Thumbnails.Busy))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, WearColor).Push(ImGuiCol.ButtonHovered, WearHover))
                if (ImGui.Button(T("Wear this", "Ponérmelo"), new Vector2(w, 0)))
                    ShowResult(wardrobe.Wear(d.Id), TF("You are wearing “{0}”.", "Llevas puesto “{0}”.", d.Name));
            Tooltip(T("Applies the design and its mods to your character (Glamourer's apply).", "Aplica el diseño y sus mods a tu personaje (el aplicar de Glamourer)."));

            // Try, edit, delete
            using (ImRaii.PushFont(UiBuilder.IconFont))
            using (ImRaii.PushColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive], trying))
                if (ImGui.Button((trying ? FontAwesomeIcon.Undo : FontAwesomeIcon.Bolt).ToIconString(), new Vector2(icon, 0)))
                    ToggleTry(d);
            Tooltip(trying ? T("Back to the look you had before trying designs on.", "Volver al aspecto que tenías antes de probarte diseños.")
                           : T("Try it on: your current look is kept and “Back to my look” puts it back.",
                               "Probártelo: se guarda tu aspecto actual y “Volver a mi aspecto” lo devuelve."));
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Edit", "Editar"), new Vector2(half, 0)))
            plugin.Glamourer.Open(d.Id);
        Tooltip(T("Open it in Glamourer.", "Abrirlo en Glamourer."));
        ImGui.SameLine();
        using (ImRaii.Disabled(plugin.Thumbnails.Busy))
            if (ImGui.Button(T("Delete", "Borrar"), new Vector2(half, 0)))
                PreviewDeleteDesigns(new[] { d });
        Tooltip(T("Delete the design in Glamourer (asks first; a copy is kept and “Undo design delete” brings it back).",
                  "Borrar el diseño en Glamourer (pregunta antes; se guarda una copia y “Deshacer borrar diseños” lo recupera)."));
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
        if (plugin.Thumbnails.Busy)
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
        using (ImRaii.Disabled(thumbs.Busy || !Wardrobe.HasCharacter))
        {
            if (ImGui.MenuItem(T("Take its picture", "Hacerle la foto")))
                StartPictures(new List<Guid> { d.Id });
            if (ImGui.IsItemHovered())
                Tooltip(T("Puts it on, waits and takes the picture; then your look is put back.", "Te lo pones, espera y hace la foto; después vuelves a tu aspecto."));
            if (ImGui.MenuItem(T("Picture of my current look", "Foto de mi aspecto actual")) && thumbs.CaptureCurrent(d.Id))
                SetStatus(T("Taking the picture…", "Haciendo la foto…"));
            if (ImGui.IsItemHovered())
                Tooltip(T("Uses what your character wears now as this design's picture (nothing is applied).",
                          "Usa lo que lleva ahora tu personaje como foto de este diseño (no se aplica nada)."));
        }
        using (ImRaii.Disabled(!thumbs.Has(d.Id) || thumbs.Busy))
            if (ImGui.MenuItem(T("Delete picture", "Borrar foto")))
                thumbs.DeletePicture(d.Id);
        ImGui.Separator();
        if (ImGui.MenuItem(T("Open in Glamourer", "Abrir en Glamourer")))
            plugin.Glamourer.Open(d.Id);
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
            Busy = () => plugin.Designs.Busy || plugin.Thumbnails.Busy,
            Apply = chosen =>
            {
                var (done, error) = plugin.Wardrobe.Delete(chosen.Select(i => (DesignEntry)i.Tag!));
                SetStatus(error != null ? TF("{0} designs deleted. {1}", "{0} diseños borrados. {1}", done, error)
                                        : TF("{0} designs deleted.", "{0} diseños borrados.", done), error != null);
            },
        });
    }
}
