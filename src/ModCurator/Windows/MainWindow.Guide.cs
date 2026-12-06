using System;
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
    private string newRace = string.Empty;

    // ================================================================== guide

    private static void Section(string title, params string[] points)
    {
        if (!ImGui.CollapsingHeader(title))
            return;
        using (ImRaii.PushIndent())
            foreach (var p in points)
            {
                ImGui.Bullet();
                ImGui.SameLine();
                ImGui.TextWrapped(p);
            }
        ImGui.Spacing();
    }

    private void DrawGuide()
    {
        Hint(T("Short rules that keep Penumbra and Glamourer easy to maintain when they grow. The Issues tab checks most of them for you.",
               "Reglas cortas para que Penumbra y Glamourer sigan siendo fáciles de mantener cuando crecen. La pestaña Problemas comprueba casi todas por ti."));
        ImGui.Spacing();

        Section(T("1. Penumbra folders", "1. Carpetas de Penumbra"),
            T("Pick one layout and use it everywhere. By type is the easiest: Body, Face, Hair, Gear/Head…Gear/Feet, Accessories, Animations, VFX, UI, Sound, World, Mounts & Minions (names can be changed in Settings).",
              "Elige una sola estructura y úsala siempre. Por tipo es la más fácil: Body, Face, Hair, Gear/Head…Gear/Feet, Accessories, Animations, VFX, UI, Sound, World, Mounts & Minions (los nombres se cambian en Ajustes)."),
            T("The Organize tab does it for you: it learns which of your folders holds each type of content, creates only the folders that are missing, and shows how the list will look before changing anything. Accept, edit or reject each move; everything can be undone.",
              "La pestaña Ordenar lo hace por ti: aprende qué carpeta tuya guarda cada tipo de contenido, crea solo las carpetas que faltan y te enseña cómo quedará la lista antes de cambiar nada. Acepta, edita o rechaza cada movimiento; todo se puede deshacer."),
            T("If you play several races, add the race under the type (Hair/Viera M) instead of a folder per character: hair and faces only work on one race and gender anyway. Turn on “race subfolders” in Settings.",
              "Si juegas varias razas, añade la raza debajo del tipo (Hair/Viera M) en vez de una carpeta por personaje: el pelo y las caras solo funcionan en una raza y género. Activa “subcarpetas por raza” en Ajustes."),
            T("2–3 levels are enough. A folder pays off from about 3 mods; split it when it passes ~60.",
              "Con 2–3 niveles basta. Una carpeta compensa a partir de unos 3 mods; divídela cuando pase de ~60."),
            T("Keep mods you don't use but want to keep in one archive folder (_Archive). Mod Curator doesn't report them.",
              "Guarda los mods que no usas pero quieres conservar en una carpeta de archivo (_Archive). Mod Curator no avisa de ellos."),
            T("In Penumbra you can drag mods onto folders, or rename a mod in the list with slashes (Hair/Karen) to create the folder and move it at once.",
              "En Penumbra puedes arrastrar mods a carpetas, o renombrar un mod en la lista con barras (Hair/Karen) para crear la carpeta y moverlo de una vez."));

        Section(T("2. Mod names", "2. Nombres de los mods"),
            T("What it is + author: “Karen Hair (mayleenmay)”. No versions, “final”, “copy” or file extensions in the name: the version goes in the mod's Version field (Edit Mod tab).",
              "Qué es + autor: “Karen Hair (mayleenmay)”. Sin versiones, “final”, “copy” ni extensiones en el nombre: la versión va en el campo Version del mod (pestaña Edit Mod)."),
            T("Option names in English, like Penumbra and most mods, so everything reads the same.",
              "Nombres de opciones en inglés, como Penumbra y la mayoría de mods, para que todo se lea igual."),
            T("Use Penumbra's local tags and notes for things like “RP”, “NSFW”, “needs body X”.",
              "Usa las etiquetas locales y las notas de Penumbra para cosas como “RP”, “NSFW”, “necesita cuerpo X”."));

        Section(T("3. Collections", "3. Colecciones"),
            T("Base (Default) applies to everybody without a collection of their own, other players and NPCs included. Keep it for mods meant for everyone: UI, sounds, VFX, world.",
              "Base (Default) se aplica a todos los que no tienen colección propia, incluidos otros jugadores y NPC. Déjala para los mods que son para todos: UI, sonidos, VFX, mundo."),
            T("One collection per character, assigned to that character (Collections → Your Character or by name). Shared things (body, UI) in a common collection that the character collections inherit from. 1–2 levels of inheritance.",
              "Una colección por personaje, asignada a ese personaje (Collections → Your Character o por nombre). Lo común (cuerpo, UI) en una colección compartida de la que heredan las de cada personaje. 1–2 niveles de herencia."),
            T("Name collections after their use: “Faith – RP”, “Shared – Body & UI”, “GPose”. Delete test collections when you're done.",
              "Nombra las colecciones por su uso: “Faith – RP”, “Común – Cuerpo y UI”, “GPose”. Borra las colecciones de prueba al terminar."),
            T("Priority: higher wins when two mods change the same file. Use ranges so it stays predictable, e.g. 0 general, 10 body, 20 gear, 50 specific fixes. Never leave two overlapping mods with the same priority.",
              "Prioridad: gana la más alta cuando dos mods cambian el mismo archivo. Usa rangos para que sea predecible, p. ej. 0 general, 10 cuerpo, 20 equipo, 50 arreglos concretos. Nunca dejes dos mods que se pisan con la misma prioridad."));

        Section(T("4. Glamourer designs", "4. Diseños de Glamourer"),
            T("Folders by character first, then by use: Faith/Outfits, Faith/RP, Faith/GPose, Faith/Base. Name: “Character – Use – Detail”.",
              "Carpetas por personaje y después por uso: Faith/Outfits, Faith/RP, Faith/GPose, Faith/Base. Nombre: “Personaje – Uso – Detalle”."),
            T("A base design with only the body and face (customization), and outfit designs with only equipment: change one without touching the others.",
              "Un diseño base solo con cuerpo y cara (customization) y diseños de outfit solo con equipo: así cambias uno sin tocar los demás."),
            T("Use Mod Associations so a design enables the mods it needs, instead of enabling them by hand. After updating a mod, open the designs that use it and press Update from current, because option names can change.",
              "Usa Mod Associations para que un diseño active los mods que necesita, en vez de activarlos a mano. Tras actualizar un mod, abre los diseños que lo usan y pulsa Update from current, porque los nombres de las opciones pueden cambiar."),
            T("Advanced Customization colours win over the normal ones: if the hair doesn't change colour, look there first.",
              "Los colores de Advanced Customization mandan sobre los normales: si el pelo no cambia de color, mira ahí primero."),
            T("Automation: one set per character, with designs by job or gearset. Delete sets you no longer use.",
              "Automatización: un set por personaje, con diseños por trabajo o gearset. Borra los sets que ya no uses."));

        Section(T("5. Before and after installing a mod", "5. Antes y después de instalar un mod"),
            T("Check the race and gender it is for (paths chara/human/cXXXX): c1701 = Viera ♂, c1801 = Viera ♀, c0801 = Miqo'te ♀… Hair and faces don't work on other races without adapting them.",
              "Mira para qué raza y género es (rutas chara/human/cXXXX): c1701 = Viera ♂, c1801 = Viera ♀, c0801 = Miqo'te ♀… El pelo y las caras no funcionan en otras razas sin adaptarlos."),
            T("Gear must be made for the body mod you use, or there will be gaps or clipping.",
              "El equipo tiene que estar hecho para el cuerpo que usas, o habrá huecos o la piel atravesará la ropa."),
            T("Uninstall the old version first. Then look at Advanced Editing → Meta Manipulations: a hair or clothing mod shouldn't change race scaling (RSP).",
              "Desinstala antes la versión vieja. Después mira Advanced Editing → Meta Manipulations: un mod de pelo o ropa no debería cambiar el escalado de raza (RSP)."),
            T("Mods from before Dawntrail (July 2024; textures named _d/_n/_s) may need converting: TexTools → Dawntrail Upgrades.",
              "Los mods de antes de Dawntrail (julio 2024; texturas llamadas _d/_n/_s) pueden necesitar conversión: TexTools → Dawntrail Upgrades."),
            T("Mod Curator tells you where a new mod would go as soon as you install it.",
              "Mod Curator te dice dónde iría un mod nuevo en cuanto lo instalas."));

        Section(T("6. Maintenance", "6. Mantenimiento"),
            T("Now and then: review the Issues tab, archive or delete unused mods, remove duplicates and broken mod associations.",
              "De vez en cuando: revisa la pestaña Problemas, archiva o borra los mods sin usar y quita duplicados y asociaciones rotas."),
            T("Back up the Penumbra mod folder and the pluginConfigs folders of Penumbra and Glamourer (%AppData%\\XIVLauncher\\pluginConfigs) before big clean-ups.",
              "Haz copia de la carpeta de mods de Penumbra y de las carpetas pluginConfigs de Penumbra y Glamourer (%AppData%\\XIVLauncher\\pluginConfigs) antes de limpiezas grandes."),
            T("Use “Ignore” for things you do on purpose, so only real problems stay in the list.",
              "Usa “Ignorar” para lo que haces a propósito, así en la lista solo quedan problemas reales."));
    }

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

        if (changed)
        {
            plugin.SaveConfig();
            plugin.UpdateDtr();
        }
        if (rescan)
            plugin.Scanner.Request(300);
    }

    private static string SchemeLabel(string key) => key switch
    {
        "Scaling" => T("Race scaling only (RSP)", "Solo escalado de raza (RSP)"),
        "Outfit" => T("Gear for 3+ slots", "Equipo de 3+ piezas"),
        "Pack" => T("Mixed packs", "Packs mezclados"),
        _ => Enum.TryParse<ContentKind>(key, out var k) ? GamePaths.KindName(k) : key,
    };
}
