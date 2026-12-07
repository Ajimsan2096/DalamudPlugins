using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    // ================================================================== settings

    private void DrawSettings()
    {
        var cfg = plugin.Configuration;
        var changed = false;
        var rescan = false;

        var lang = cfg.Spanish ? 1 : 0;
        var langs = new[] { "English", "Español" };
        ImGui.SetNextItemWidth(S(160));
        if (ImGui.Combo("Language / Idioma", ref lang, langs, langs.Length))
        {
            cfg.Spanish = lang == 1;
            changed = rescan = true;
        }

        ImGui.Spacing();
        ImGui.TextUnformatted(T("Live help", "Ayuda en directo"));
        var autoAnalyze = cfg.AutoAnalyze;
        if (ImGui.Checkbox(T("Analyse automatically when Penumbra or Glamourer change", "Analizar automáticamente cuando cambian Penumbra o Glamourer"), ref autoAnalyze))
        {
            cfg.AutoAnalyze = autoAnalyze;
            changed = true;
        }
        Tooltip(T("Off: only when you press “Analyse again” or type /curator scan. New-mod notices need it on.",
                  "Desactivado: solo cuando pulsas “Volver a analizar” o escribes /curator scan. Los avisos de mods nuevos necesitan que esté activado."));
        var notify = cfg.NotifyNewMods;
        if (ImGui.Checkbox(T("Notify me when a new mod is installed (where it goes, duplicates, problems)", "Avisarme al instalar un mod nuevo (dónde va, duplicados, problemas)"), ref notify))
        {
            cfg.NotifyNewMods = notify;
            changed = true;
        }
        var dtr = cfg.ShowDtr;
        if (ImGui.Checkbox(T("Show the tidiness score in the server info bar", "Mostrar la nota de orden en la barra de información del servidor"), ref dtr))
        {
            cfg.ShowDtr = dtr;
            changed = true;
        }
        var info = cfg.ShowInfo;
        if (ImGui.Checkbox(T("Show information items (not only problems and suggestions)", "Mostrar los avisos informativos (no solo problemas y sugerencias)"), ref info))
        {
            cfg.ShowInfo = info;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextUnformatted(T("Suggested folders", "Carpetas sugeridas"));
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

        ImGui.Spacing();
        ImGui.TextUnformatted(T("Races you play", "Razas que juegas"));
        Hint(T("Used to tell you about hair, face and body mods that can't show on your characters. Filled in by itself when you log in.",
               "Sirve para avisarte de mods de pelo, cara y cuerpo que no pueden verse en tus personajes. Se rellena solo al entrar con cada personaje."));
        var track = cfg.TrackPlayedRaces;
        if (ImGui.Checkbox(T("Add the race of each character I log in with", "Añadir la raza de cada personaje con el que entro"), ref track))
        {
            cfg.TrackPlayedRaces = track;
            changed = true;
        }
        foreach (var (code, names) in cfg.PlayedRaces.ToList())
        {
            using var id = ImRaii.PushId(code);
            if (ImGui.SmallButton("×"))
            {
                cfg.PlayedRaces.Remove(code);
                changed = rescan = true;
            }
            ImGui.SameLine();
            ImGui.TextUnformatted($"{GamePaths.RaceName(code)} ({code})");
            if (names.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Muted, names);
            }
        }
        ImGui.SetNextItemWidth(S(100));
        ImGui.InputTextWithHint("##newrace", "c1701", ref newRace, 5);
        ImGui.SameLine();
        var valid = System.Text.RegularExpressions.Regex.IsMatch(newRace.Trim().ToLowerInvariant(), @"^c\d{4}$");
        using (ImRaii.Disabled(!valid))
        {
            if (ImGui.Button(T("Add race", "Añadir raza")))
            {
                cfg.PlayedRaces.TryAdd(newRace.Trim().ToLowerInvariant(), string.Empty);
                newRace = string.Empty;
                changed = rescan = true;
            }
        }

        ImGui.Spacing();
        using (ImRaii.Disabled(cfg.Ignored.Count == 0))
        {
            if (ImGui.Button(TF("Stop ignoring all ({0})", "Dejar de ignorar todo ({0})", cfg.Ignored.Count)))
            {
                plugin.ClearIgnored();
            }
        }

        DrawHairBackups();
        DrawDiagnostics();

        if (changed)
        {
            plugin.SaveConfig();
            plugin.UpdateDtr();
        }
        if (rescan)
            plugin.Scanner.Request(300);
    }

    private void DrawHairBackups()
    {
        ImGui.Spacing();
        var list = plugin.Configuration.HairBackups;
        if (!ImGui.CollapsingHeader(TF("Hair backups ({0})###hairbackups", "Copias del pelo ({0})###hairbackups", list.Count)))
            return;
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
