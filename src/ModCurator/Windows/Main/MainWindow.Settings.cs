using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Tutorial;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    // ================================================================== settings

    private string ignoredFilter = string.Empty;
    private int ignoredShown = 40;

    private void DrawSettings()
    {
        var cfg = plugin.Configuration;
        var changed = false;
        var rescan = false;
        var full = ImGui.GetContentRegionAvail().X - S(4);
        ImGui.Spacing();

        // ---------------------------------------------------------------- language
        using (Card(full, Accent))
        {
            IconText(FontAwesomeIcon.Language, Accent, "Language · Idioma · Sprache · Langue · 言語");
            var lang = (int)Text.FromCode(cfg.Language);
            if (Segmented("lang", ref lang, Text.Languages.Select(l => l.Name).ToArray()))
            {
                cfg.Language = Text.Code((UiLang)lang);
                cfg.Spanish = (UiLang)lang == UiLang.Spanish;
                changed = rescan = true;
            }
            if (Text.Language is UiLang.German or UiLang.French or UiLang.Japanese)
                Hint(T("Translated from the English text. Anything not translated yet shows in English.",
                       "Traducido del texto en inglés. Lo que aún no esté traducido se ve en inglés."));
        }
        plugin.Tutorial.Anchor("settings.language");
        ImGui.Spacing();

        // ---------------------------------------------------------------- colours
        using (Card(full, Pink))
        {
            IconText(FontAwesomeIcon.Palette, Pink, T("Colours of the windows", "Colores de las ventanas"));
            PluginTheme.DrawSettings(Text.Code(Text.Language), plugin.SaveConfig);
        }
        ImGui.Spacing();

        // ---------------------------------------------------------------- guided tours
        DrawTutorialCard(full);
        ImGui.Spacing();

        // ---------------------------------------------------------------- analysis
        using (Card(full, Blue))
        {
            IconText(FontAwesomeIcon.Sync, Blue, T("Analysis and live help", "Análisis y ayuda en directo"));
            var autoAnalyze = cfg.AutoAnalyze;
            if (ImGui.Checkbox(T("Analyse automatically when Penumbra or Glamourer change", "Analizar automáticamente cuando cambian Penumbra o Glamourer"), ref autoAnalyze))
            {
                cfg.AutoAnalyze = autoAnalyze;
                changed = true;
            }
            Tooltip(T("Off: only when you press “Analyse” or type /curator scan (and once when the game starts). New-mod notices need it on.",
                      "Desactivado: solo cuando pulsas “Analizar” o escribes /curator scan (y una vez al iniciar el juego). Los avisos de mods nuevos necesitan que esté activado."));
            var notify = cfg.NotifyNewMods;
            if (ImGui.Checkbox(T("Notify me when a new mod is installed (where it goes, duplicates, problems)", "Avisarme al instalar un mod nuevo (dónde va, duplicados, problemas)"), ref notify))
            {
                cfg.NotifyNewMods = notify;
                changed = true;
            }
            var info = cfg.ShowInfo;
            if (ImGui.Checkbox(T("Show reminders (things to keep in mind, like mods not enabled anywhere)", "Mostrar recordatorios (cosas a tener en cuenta, como mods no activados en ninguna parte)"), ref info))
            {
                cfg.ShowInfo = info;
                changed = true;
            }
        }
        plugin.Tutorial.Anchor("settings.analysis");
        ImGui.Spacing();

        // ---------------------------------------------------------------- folders
        using (Card(full, PenumbraColor))
        {
            IconText(FontAwesomeIcon.FolderTree, PenumbraColor, T("Suggested folders", "Carpetas sugeridas"));
            var race = cfg.RaceSubfolders;
            if (ImGui.Checkbox(T("Race subfolders for hair, face and body mods (Hair/Viera M)", "Subcarpetas por raza para pelo, cara y cuerpo (Hair/Viera M)"), ref race))
            {
                cfg.RaceSubfolders = race;
                changed = rescan = true;
            }
            var archive = cfg.ArchiveFolder;
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.InputText(T("Archive folder", "Carpeta de archivo"), ref archive, 100))
                cfg.ArchiveFolder = archive;
            if (ImGui.IsItemDeactivatedAfterEdit())
                changed = rescan = true;
            var big = cfg.BigFolderSize;
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.SliderInt(T("Folder is “very large” from", "Carpeta “muy grande” desde"), ref big, 20, 200))
            {
                cfg.BigFolderSize = big;
                changed = rescan = true;
            }
            var mixed = cfg.MixedFolderSize;
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.SliderInt(T("Check folders for mixed types from", "Revisar si una carpeta mezcla tipos desde"), ref mixed, 4, 40))
            {
                cfg.MixedFolderSize = mixed;
                changed = rescan = true;
            }
            Tooltip(T("Folders with at least this many mods (and not “very large”) are checked: if they mix several types with a few mods each, a split is suggested.",
                      "Las carpetas con al menos estos mods (y que no son “muy grandes”) se revisan: si mezclan varios tipos con unos cuantos mods cada uno, se propone dividirlas."));
            var share = cfg.SameTypeShare;
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.SliderInt(T("“Almost all the same type” from", "“Casi todo del mismo tipo” desde"), ref share, 60, 100, "%d %%"))
            {
                cfg.SameTypeShare = share;
                changed = rescan = true;
            }
            Tooltip(T("When splitting a folder: if one type reaches this share, the folder is split by race instead of by type (and a folder of accessories by piece).",
                      "Al dividir una carpeta: si un tipo llega a este porcentaje, se divide por raza en vez de por tipo (y una carpeta de accesorios, por pieza)."));
        }

        // Tables can't go inside a card: the folder names stay in their foldable headers.
        if (ImGui.CollapsingHeader(T("Folder names", "Nombres de las carpetas")))
        {
            Hint(T("Leave empty to use the default. Use / for subfolders.", "Déjalo vacío para usar el de por defecto. Usa / para subcarpetas."));
            using var table = ImRaii.Table("folders", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp);
            if (table)
            {
                ImGui.TableSetupColumn(T("Content", "Contenido"), ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn(T("Default", "Por defecto"), ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn(T("Yours", "La tuya"), ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableHeadersRow();
                foreach (var (key, def) in FolderScheme.Folders)
                {
                    using var id = ImRaii.PushId(key);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(SchemeLabel(key));
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Muted, def);
                    ImGui.TableNextColumn();
                    var v = cfg.FolderNames.GetValueOrDefault(key, string.Empty);
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.InputText("##v", ref v, 100))
                    {
                        if (string.IsNullOrWhiteSpace(v))
                            cfg.FolderNames.Remove(key);
                        else
                            cfg.FolderNames[key] = v;
                    }
                    if (ImGui.IsItemDeactivatedAfterEdit())
                        changed = rescan = true;
                }
            }
        }

        if (ImGui.CollapsingHeader(T("Glamourer design folders", "Carpetas de diseños de Glamourer")))
        {
            Hint(T("Only used for types of design you have no folder for yet (otherwise your own folder is learnt). Leave empty to use the default. Use / for subfolders.",
                   "Solo se usan para los tipos de diseño que aún no tienen carpeta tuya (si la tienen, se aprende la tuya). Déjalo vacío para usar el de por defecto. Usa / para subcarpetas."));
            using var table = ImRaii.Table("designfolders", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp);
            if (table)
            {
                ImGui.TableSetupColumn(T("Design type", "Tipo de diseño"), ImGuiTableColumnFlags.WidthStretch, 1.6f);
                ImGui.TableSetupColumn(T("Default", "Por defecto"), ImGuiTableColumnFlags.WidthStretch, 1.2f);
                ImGui.TableSetupColumn(T("Yours", "La tuya"), ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableHeadersRow();
                foreach (var (key, def) in DesignOrganizer.Folders)
                {
                    using var id = ImRaii.PushId("d" + key);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(DesignOrganizer.KeyName(key));
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Muted, def);
                    ImGui.TableNextColumn();
                    var v = cfg.DesignFolderNames.GetValueOrDefault(key, string.Empty);
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.InputText("##v", ref v, 100))
                    {
                        if (string.IsNullOrWhiteSpace(v))
                            cfg.DesignFolderNames.Remove(key);
                        else
                            cfg.DesignFolderNames[key] = v;
                    }
                    if (ImGui.IsItemDeactivatedAfterEdit())
                        changed = rescan = true;
                }
            }
        }
        plugin.Tutorial.Anchor("settings.folders");
        ImGui.Spacing();

        // ---------------------------------------------------------------- wardrobe
        using (Card(full, GlamourerColor))
        {
            IconText(FontAwesomeIcon.Tshirt, GlamourerColor, T("Wardrobe", "Vestidor"));
            var follow = cfg.WearLinkedCollection;
            if (ImGui.Checkbox(T("Designs from a folder linked to a collection put my character on that collection", "Los diseños de una carpeta vinculada a una colección ponen a mi personaje en esa colección"), ref follow))
            {
                cfg.WearLinkedCollection = follow;
                changed = true;
            }
            Tooltip(T("“Wear this” and trying on change your character's collection in Penumbra, so the mods of that collection show (and sync plugins send them). A design from an unlinked folder, “Back to game gear” and “Back to my look” put back the one it had.",
                      "“Ponérmelo” y probar cambian la colección de tu personaje en Penumbra, para que se vean los mods de esa colección (y los plugins de sincronización los envíen). Un diseño de una carpeta sin vínculo, “Volver al equipo del juego” y “Volver a mi aspecto” devuelven la que tenía."));
        }
        ImGui.Spacing();

        // ---------------------------------------------------------------- races
        using (Card(full, Purple))
        {
            IconText(FontAwesomeIcon.Users, Purple, T("Races you play", "Razas que juegas"));
            Hint(T("Used to tell you about hair, face and body mods that can't show on your characters. Filled in by itself when you log in.",
                   "Sirve para avisarte de mods de pelo, cara y cuerpo que no pueden verse en tus personajes. Se rellena solo al entrar con cada personaje."));
            var track = cfg.TrackPlayedRaces;
            if (ImGui.Checkbox(T("Add the race of each character I log in with", "Añadir la raza de cada personaje con el que entro"), ref track))
            {
                cfg.TrackPlayedRaces = track;
                changed = true;
            }
            var first = true;
            foreach (var (code, names) in cfg.PlayedRaces.OrderBy(x => x.Key, StringComparer.Ordinal).ToList())
            {
                if (Chip($"{GamePaths.RaceName(code)}  ×", Purple, FontAwesomeIcon.User, !first, "race" + code))
                {
                    cfg.PlayedRaces.Remove(code);
                    changed = rescan = true;
                }
                first = false;
                Tooltip((names.Length > 0 ? names + "\n" : string.Empty) + T("Click to remove.", "Clic para quitarla."));
            }
            var missing = GamePaths.RaceCodes.Where(c => !cfg.PlayedRaces.ContainsKey(c)).ToList();
            if (missing.Count > 0)
            {
                ImGui.SetNextItemWidth(S(220));
                using var combo = ImRaii.Combo("##addrace", T("Add a race…", "Añadir una raza…"));
                if (combo)
                    foreach (var code in missing)
                        if (ImGui.Selectable(GamePaths.RaceName(code) + "##" + code))
                        {
                            cfg.PlayedRaces.TryAdd(code, string.Empty);
                            changed = rescan = true;
                        }
            }
        }
        plugin.Tutorial.Anchor("settings.races");
        ImGui.Spacing();

        // ---------------------------------------------------------------- ignored
        using (Card(full, Muted))
        {
            IconText(FontAwesomeIcon.EyeSlash, Muted, TF("Ignored ({0})", "Ignorados ({0})", cfg.Ignored.Count));
            if (cfg.Ignored.Count == 0)
            {
                Hint(T("Nothing ignored. Issues you ignore, and mods or designs marked “never move”, are listed here so you can bring them back one by one.",
                       "Nada ignorado. Lo que ignores, y los mods o diseños marcados “no mover nunca”, aparecen aquí para recuperarlos uno a uno."));
            }
            else
            {
                ImGui.SetNextItemWidth(S(220));
                ImGui.InputTextWithHint("##ignfilter", T("filter…", "filtrar…"), ref ignoredFilter, 100);
                ImGui.SameLine();
                if (ImGui.Button(TF("Stop ignoring all ({0})", "Dejar de ignorar todo ({0})", cfg.Ignored.Count)))
                    plugin.ClearIgnored();
                var rows = cfg.Ignored.Select(k => (Key: k, Text: DescribeIgnored(k)))
                    .Where(x => Match(ignoredFilter, x.Text))
                    .OrderBy(x => x.Text, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var (key, text) in rows.Take(ignoredShown))
                {
                    using var id = ImRaii.PushId(key);
                    if (FlatIcon(FontAwesomeIcon.Undo, "unignore", Accent))
                        plugin.Ignore(key, false);
                    Tooltip(T("Stop ignoring", "Dejar de ignorar"));
                    ImGui.SameLine(0, S(6));
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(text);
                }
                if (rows.Count > ignoredShown && ImGui.Button(TF("Show more ({0})", "Mostrar más ({0})", rows.Count - ignoredShown)))
                    ignoredShown += 40;
            }
        }
        plugin.Tutorial.Anchor("settings.ignored");
        ImGui.Spacing();

        // ---------------------------------------------------------------- sync plugins
        using (Card(full, Teal))
        {
            IconText(FontAwesomeIcon.CloudUploadAlt, Teal, T("What you share (sync plugins)", "Lo que compartes (plugins de sincronización)"));
            Hint(T("Limits used by Tools › What you share to flag heavy mods. Player Sync and Lightless use similar ones to warn others or hide you.",
                   "Límites que usa Herramientas › Lo que compartes para marcar los mods pesados. Player Sync y Lightless usan unos parecidos para avisar a otros u ocultarte."));
            var vram = cfg.SyncVramLimitMb;
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.SliderInt(T("VRAM limit", "Límite de VRAM"), ref vram, 100, 2000, "%d MiB"))
            {
                cfg.SyncVramLimitMb = vram;
                changed = true;
            }
            var tris = cfg.SyncTriangleLimit / 1000;
            ImGui.SetNextItemWidth(S(200));
            if (ImGui.SliderInt(T("Triangle limit", "Límite de triángulos"), ref tris, 50, 1000, "%dk"))
            {
                cfg.SyncTriangleLimit = tris * 1000;
                changed = true;
            }
        }

        DrawDiagnostics();

        if (changed)
            plugin.SaveConfig();
        if (rescan)
            plugin.Scanner.Request(300);
    }

    /// <summary>Guided tours and tips: a button for each tour, the tips switch and "show them again".</summary>
    private void DrawTutorialCard(float width)
    {
        var cfg = plugin.Configuration;
        using (Card(width, Green))
        {
            IconText(FontAwesomeIcon.GraduationCap, Green, T("Guided tours and tips", "Visitas guiadas y consejos"));
            Hint(T("Bubbles that point at each part of the window and explain every button. Skip them at any moment.",
                   "Burbujas que señalan cada parte de la ventana y explican cada botón. Puedes saltarlas en cualquier momento."));
            DrawTourButtons();
            if (IconTextButton(FontAwesomeIcon.Gift, T("What's new", "Novedades"), "changelog"))
                plugin.ShowChangelog();
            Tooltip(T("What changed in the latest versions (also /curator changelog).", "Qué ha cambiado en las últimas versiones (también /curator changelog)."));
            ImGui.Spacing();
            var tips = cfg.TipsEnabled;
            if (ImGui.Checkbox(T("Show tips and offer the tour of each section the first time", "Mostrar consejos y ofrecer la visita de cada sección la primera vez"), ref tips))
                plugin.Tutorial.SetTipsEnabled(tips);
            SameLineIfFits(ImGui.CalcTextSize(T("Show every tip again", "Volver a mostrar todos los consejos")).X + ImGui.GetStyle().FramePadding.X * 2, S(14));
            if (ImGui.Button(T("Show every tip again", "Volver a mostrar todos los consejos")))
            {
                plugin.Tutorial.ResetTips();
                SetStatus(T("Tips and tour offers will show again.", "Los consejos y las ofertas de visita se volverán a mostrar."));
            }
            Tooltip(T("Tips already closed and tours already done or skipped are shown again.", "Se vuelven a mostrar los consejos ya cerrados y las visitas ya hechas o saltadas."));
            ImGui.TextColored(Muted, T("From the chat: /curator tour, /curator tour <section>, /curator tips on|off.", "Desde el chat: /curator tour, /curator tour <sección>, /curator tips on|off."));
        }
        plugin.Tutorial.Anchor("settings.tutorial");
    }

    /// <summary>One button per guided tour (a tick on those already done), wrapping to more lines when narrow.</summary>
    private void DrawTourButtons()
    {
        var first = true;
        foreach (var tour in TourContent.Tours)
        {
            var done = plugin.Configuration.CompletedTours.Contains(tour.Id);
            var label = tour.Id == TourContent.MainTourId ? T("Whole window", "Toda la ventana") : tour.Name;
            float iconW;
            using (ImRaii.PushFont(UiBuilder.IconFont))
                iconW = ImGui.CalcTextSize(tour.Icon.ToIconString()).X;
            var w = iconW + S(6) + ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2;
            if (!first)
                SameLineIfFits(w);
            first = false;
            using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(Green, 0.22f), done))
            {
                if (IconTextButton(tour.Icon, label, "tour" + tour.Id))
                    plugin.Tutorial.StartTour(tour.Id);
            }
            Tooltip(done ? TF("Start the tour “{0}” again (already done).", "Volver a empezar la visita “{0}” (ya hecha).", tour.Name)
                         : TF("Start the tour “{0}” ({1} steps).", "Empezar la visita “{0}” ({1} pasos).", tour.Name, tour.Steps.Count));
        }
    }

    /// <summary>What an ignored key means, in words: the issue and its mod or design, or a “never move” mark.</summary>
    private string DescribeIgnored(string key)
    {
        var report = plugin.Scanner.Latest;
        var cut = key.IndexOf('|');
        var rule = cut > 0 ? key[..cut] : key;
        var id = cut > 0 ? key[(cut + 1)..] : string.Empty;
        string ModName(string dir) => report?.Snapshot.Penumbra?.Mods.FirstOrDefault(m => m.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase))?.Name ?? dir;
        string DesignName(string g) => Guid.TryParse(g, out var guid)
            ? report?.Snapshot.Glamourer?.Designs.FirstOrDefault(d => d.Id == guid)?.Name ?? g : g;
        if (rule == "organize")
            return TF("Never move the mod {0}", "No mover nunca el mod {0}", ModName(id));
        if (rule == "dorganize")
            return TF("Never move the design {0}", "No mover nunca el diseño {0}", DesignName(id));
        var finding = report?.Findings.FirstOrDefault(f => f.Key == key);
        return $"{Rules.Describe(rule).Title}: {finding?.Item ?? id}";
    }

    private void DrawHairBackups()
    {
        var list = plugin.Configuration.HairBackups;
        Hint(T("Original textures saved before each “Fix hair”. Restore puts them back (Penumbra reloads the mod); Delete keeps the fix and frees the space.",
               "Texturas originales guardadas antes de cada “Arreglar pelo”. Restaurar las vuelve a poner (Penumbra recarga el mod); Borrar mantiene el arreglo y libera el espacio."));
        if (list.Count == 0)
        {
            ImGui.TextColored(Muted, T("No backups.", "No hay copias."));
            return;
        }
        foreach (var b in list.OrderByDescending(x => x.Time).ToList())
        {
            using var id = ImRaii.PushId(b.Folder);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{b.Time:yyyy-MM-dd HH:mm}  ·  {b.Name}");
            Tooltip(string.Join("\n", b.Files));
            ImGui.SameLine();
            using (ImRaii.Disabled(plugin.Hair.Fixing))
            {
                if (ImGui.SmallButton(T("Restore", "Restaurar")))
                    plugin.Hair.Restore(b);
                ImGui.SameLine();
                if (ImGui.SmallButton(T("Delete", "Borrar")))
                    plugin.Hair.Forget(b);
            }
        }
    }
}
