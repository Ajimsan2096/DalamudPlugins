using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// The sections of the sidebar. Each one has the common header, and sub-tabs for its content and its issues
/// (the fixes for a section are found in the section itself).
/// </summary>
public sealed partial class MainWindow
{
    // ================================================================== Penumbra

    private void DrawModsSection(Report? report)
    {
        Header(FontAwesomeIcon.Cubes, T("Mods", "Mods"),
               T("Every mod in Penumbra: what it changes, where it is and where it should go. Click a name to open it in Penumbra.",
                 "Todos los mods de Penumbra: qué cambian, dónde están y dónde deberían ir. Clic en un nombre para abrirlo en Penumbra."), Tab.Mods);
        if (Missing(report, true))
            return;
        SubTabs("##modtabs",
                (ListSub, T("List", "Lista"), () => DrawMods(report)),
                (IssuesSub, IssuesLabel(Tab.Mods), () => DrawIssueList(report, Tab.Mods)));
    }

    private void DrawFoldersSection(Report? report)
    {
        Header(FontAwesomeIcon.FolderTree, T("Folders", "Carpetas"),
               T("Put every mod in the folder of its type: see the resulting tree before anything moves, and what each folder holds now.",
                 "Pon cada mod en la carpeta de su tipo: mira el árbol resultante antes de mover nada, y qué tiene ahora cada carpeta."), Tab.Folders);
        if (Missing(report, true))
            return;
        var moves = report!.Plan?.Moves.Count ?? 0;
        SubTabs("##foldertabs",
                (OrganizeSub, moves > 0 ? TF("Organize ({0})", "Ordenar ({0})", moves) : T("Organize", "Ordenar"), () => DrawOrganize(report)),
                (TreeSub, T("Current folders", "Carpetas actuales"), () => DrawFolders(report)),
                (IssuesSub, IssuesLabel(Tab.Folders), () => DrawIssueList(report, Tab.Folders)));
    }

    private void DrawCollectionsSection(Report? report)
    {
        Header(FontAwesomeIcon.LayerGroup, T("Collections", "Colecciones"),
               T("Penumbra's collections: who uses each one, how many mods it enables and what it inherits.",
                 "Las colecciones de Penumbra: quién usa cada una, cuántos mods activa y de cuál hereda."), Tab.Collections);
        if (Missing(report, true))
            return;
        SubTabs("##colltabs",
                (ListSub, T("List", "Lista"), () => DrawCollections(report!.Snapshot.Penumbra!)),
                (IssuesSub, IssuesLabel(Tab.Collections), () => DrawIssueList(report, Tab.Collections)));
    }

    private void DrawCollections(PenumbraState p)
    {
        if (!p.CollectionFilesRead)
            Hint(T("Penumbra's collection files could not be read: inheritance is unknown.", "No se pudieron leer los archivos de colecciones de Penumbra: la herencia es desconocida."));
        ImGui.Spacing();
        var most = Math.Max(1, p.Collections.Select(c => c.Settings.Values.Count(s => s.Enabled)).DefaultIfEmpty(0).Max());
        var (cols, width) = CardGrid(300);
        var i = 0;
        foreach (var c in p.Collections.OrderByDescending(c => c.Id == p.Yourself || c.Id == p.PlayerEffective)
                     .ThenByDescending(c => c.Id == p.Default).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (i++ % cols != 0)
                ImGui.SameLine();
            DrawCollectionCard(p, c, width, most);
        }
    }

    private void DrawCollectionCard(PenumbraState p, CollectionEntry c, float width, int most)
    {
        using var id = ImRaii.PushId(c.Id.ToString());
        var roles = new List<(string Text, Vector4 Color, FontAwesomeIcon Icon)>();
        if (c.Id == p.Yourself)
            roles.Add((T("Your character", "Tu personaje"), Green, FontAwesomeIcon.User));
        if (c.Id == p.PlayerEffective && c.Id != p.Yourself)
            roles.Add((T("Your character now", "Tu personaje ahora"), Green, FontAwesomeIcon.User));
        if (c.Id == p.Default)
            roles.Add((T("Base", "Base"), Blue, FontAwesomeIcon.Globe));
        if (c.Id == p.Interface)
            roles.Add((T("Interface", "Interfaz"), Teal, FontAwesomeIcon.Desktop));
        if (c.Id == p.Current)
            roles.Add((T("Selected in Penumbra", "Seleccionada en Penumbra"), Muted, FontAwesomeIcon.MousePointer));
        if (c.ReferencedByOthers)
            roles.Add((T("Inherited by others", "La heredan otras"), Purple, FontAwesomeIcon.Sitemap));
        var used = roles.Count > 0 || p.ActiveCollectionsText.Contains(c.Id.ToString(), StringComparison.OrdinalIgnoreCase);
        var own = c.Settings.Values.Count(s => s.Enabled && !s.Inherited);
        var inherited = c.Settings.Values.Count(s => s.Enabled && s.Inherited);

        using (Card(width, used ? Accent : Orange, c.Id == p.PlayerEffective, "collections"))
        {
            IconText(FontAwesomeIcon.LayerGroup, used ? Accent : Orange, c.Name);
            ImGui.Spacing();
            if (roles.Count == 0)
                Chip(used ? T("Assigned to someone", "Asignada a alguien") : T("Not used by anything", "No la usa nada"), used ? Muted : Orange,
                     used ? FontAwesomeIcon.UserFriends : FontAwesomeIcon.ExclamationTriangle);
            var firstRole = true;
            foreach (var (text, color, icon) in roles)
            {
                Chip(text, color, icon, !firstRole);
                firstRole = false;
            }
            ImGui.Spacing();
            ImGui.TextUnformatted(TF("{0} mods enabled", "{0} mods activados", own));
            if (inherited > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Muted, TF("+{0} inherited", "+{0} heredados", inherited));
            }
            ShareBar((float)(own + inherited) / most, Accent, width - CardPad * 2);
            if (c.Inherits.Count > 0)
            {
                Icon(FontAwesomeIcon.LevelUpAlt, Muted);
                ImGui.SameLine(0, S(6));
                ImGui.TextColored(Muted, TF("Inherits from {0}", "Hereda de {0}",
                    string.Join(", ", c.Inherits.Select(x => p.Collections.FirstOrDefault(o => o.Id.ToString() == x)?.Name ?? x))));
            }
        }
    }

    /// <summary>The tools: Dawntrail hair conversion (with its backups), the fitting room and the sync weight.</summary>
    private void DrawToolsSection(Report? report)
    {
        Header(FontAwesomeIcon.Toolbox, T("Tools", "Herramientas"),
               T("Extra tools: the Dawntrail hair converter, the fitting room and how heavy is what you share with sync plugins.",
                 "Herramientas extra: el conversor de pelo Dawntrail, el probador y cuánto pesa lo que compartes con los plugins de sincronización."), Tab.Tools);
        if (Missing(report, true))
            return;
        var backups = plugin.Configuration.HairBackups.Count;
        var toConvert = sectionIssues.TryGetValue(Tab.Tools, out var n) ? n.Count : 0;
        SubTabs("##tooltabs",
                ("overview", T("All tools", "Todas"), () => DrawToolCards(toConvert, backups)),
                (IssuesSub, toConvert > 0 ? TF("Dawntrail hair ({0})", "Pelo Dawntrail ({0})", toConvert) : T("Dawntrail hair", "Pelo Dawntrail"),
                 () => DrawIssueList(report, Tab.Tools)),
                ("backups", backups > 0 ? TF("Hair backups ({0})", "Copias del pelo ({0})", backups) : T("Hair backups", "Copias del pelo"), DrawHairBackups),
                ("share", T("What you share", "Lo que compartes"), DrawSyncWeight));
    }

    private void DrawToolCards(int toConvert, int backups)
    {
        ImGui.Spacing();
        var (cols, width) = CardGrid(320);
        using (Card(width, Purple, false, "tools"))
        {
            IconText(FontAwesomeIcon.Cut, Purple, T("Dawntrail hair converter", "Conversor de pelo Dawntrail"));
            Hint(T("Hair mods made before Dawntrail look flat or too shiny. The converter rewrites their textures for Dawntrail and keeps the originals, so every fix can be restored.",
                   "Los mods de pelo de antes de Dawntrail se ven planos o demasiado brillantes. El conversor reescribe sus texturas para Dawntrail y guarda los originales, así que todo arreglo se puede restaurar."));
            ImGui.Spacing();
            if (toConvert > 0)
                Chip(TF("{0} mods to convert", "{0} mods por convertir", toConvert), Orange, FontAwesomeIcon.ExclamationTriangle);
            else
                Chip(T("All hair is up to date", "Todo el pelo está al día"), Green, FontAwesomeIcon.CheckCircle);
            Chip(TF("{0} backups", "{0} copias", backups), Muted, FontAwesomeIcon.Archive, true);
            ImGui.Spacing();
            if (IconTextButton(FontAwesomeIcon.ArrowRight, T("Review hair mods", "Revisar mods de pelo"), "gohair"))
                forceSub = IssuesSub;
            ImGui.SameLine();
            if (IconTextButton(FontAwesomeIcon.Archive, T("Backups", "Copias"), "gobackups"))
                forceSub = "backups";
        }
        if (cols > 1)
            ImGui.SameLine();
        using (Card(width, Pink, false, "tools"))
        {
            IconText(FontAwesomeIcon.Camera, Pink, T("Fitting room", "Probador"));
            Hint(T("Glamourer dresses the game's fitting room with a design, mods included, without touching your character. The wardrobe uses it for the card pictures; here you can watch it live and see every step.",
                   "Glamourer viste el probador del juego con un diseño, mods incluidos, sin tocar a tu personaje. El vestidor lo usa para las fotos de las tarjetas; aquí puedes verlo en directo y cada paso."));
            ImGui.Spacing();
            Chip(plugin.Studio.Busy ? TF("Working: {0}", "Trabajando: {0}", plugin.Studio.StageName) : T("Ready", "Listo"),
                 plugin.Studio.Busy ? Blue : Green, plugin.Studio.Busy ? FontAwesomeIcon.Sync : FontAwesomeIcon.CheckCircle);
            ImGui.Spacing();
            if (IconTextButton(FontAwesomeIcon.ExternalLinkAlt, T("Open the fitting room", "Abrir el probador"), "openstudio"))
                plugin.OpenStudio(null, false);
        }
        if (cols > 2)
            ImGui.SameLine();
        using (Card(width, Teal, false, "tools"))
        {
            IconText(FontAwesomeIcon.CloudUploadAlt, Teal, T("What you share", "Lo que compartes"));
            Hint(T("Sync plugins (Player Sync, Lightless) send others the modded files your character wears. See how heavy that is and which mods weigh most.",
                   "Los plugins de sincronización (Player Sync, Lightless) envían a otros los archivos con mods que lleva tu personaje. Mira cuánto pesa y qué mods pesan más."));
            ImGui.Spacing();
            if (plugin.Sync.Latest is { Error: null } last)
            {
                var cfg = plugin.Configuration;
                var heavy = last.Vram > (long)cfg.SyncVramLimitMb << 20 || last.Triangles > cfg.SyncTriangleLimit;
                Chip(TF("{0} VRAM · {1} triangles", "{0} VRAM · {1} triángulos", FolderStats.Size(last.Vram), Thousands(last.Triangles)),
                     heavy ? Orange : Green, heavy ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.CheckCircle);
            }
            else
            {
                Chip(T("Not measured yet", "Aún sin medir"), Muted, FontAwesomeIcon.QuestionCircle);
            }
            ImGui.Spacing();
            if (IconTextButton(FontAwesomeIcon.ArrowRight, T("Measure", "Medir"), "gosync"))
            {
                forceSub = "share";
                StartSyncMeasure();
            }
        }
    }

    private static string Thousands(long n) => n >= 1000 ? $"{n / 1000.0:0.#}k" : n.ToString();

    private void StartSyncMeasure()
    {
        if (!plugin.Sync.Start(out var error) && error != null)
            SetStatus(error, true);
    }

    private int syncSort;

    /// <summary>Tools › What you share: totals against the limits, and the mods on your character from heaviest to lightest.</summary>
    private void DrawSyncWeight()
    {
        var cfg = plugin.Configuration;
        var sync = plugin.Sync;
        var full = ImGui.GetContentRegionAvail().X - S(4);
        ImGui.Spacing();
        using (Card(full, Teal))
        {
            IconText(FontAwesomeIcon.CloudUploadAlt, Teal, T("What you share with sync plugins", "Lo que compartes con los plugins de sincronización"));
            var found = SyncWeight.SyncPlugins();
            if (found.Count > 0)
                foreach (var name in found)
                    Chip(name, Green, FontAwesomeIcon.Link, true, "sp" + name);
            else
                Chip(T("No sync plugin loaded (works anyway)", "Ningún plugin de sincronización cargado (funciona igual)"), Muted, FontAwesomeIcon.Unlink, true);
            Hint(T("Player Sync and Lightless (successors of Mare) send the modded files your character uses right now. People with lower limits may see you as a silhouette, or get a warning. This measures what you wear now: change outfit and measure again.",
                   "Player Sync y Lightless (sucesores de Mare) envían los archivos con mods que usa tu personaje ahora mismo. Quien tenga límites más bajos puede verte como una silueta, o recibir un aviso. Esto mide lo que llevas ahora: cámbiate y vuelve a medir."));
            ImGui.Spacing();
            using (ImRaii.Disabled(sync.Busy))
                if (IconTextButton(FontAwesomeIcon.Sync, sync.Busy ? T("Measuring…", "Midiendo…") : T("Measure my character", "Medir mi personaje"), "measure"))
                    StartSyncMeasure();
            if (sync.Latest is { } r)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Muted, TF("Measured at {0:HH:mm}", "Medido a las {0:HH:mm}", r.When));
            }
        }
        if (sync.Latest is not { } res)
            return;
        if (res.Error != null)
        {
            Hint(res.Error);
            return;
        }

        ImGui.Spacing();
        var vramLimit = (long)cfg.SyncVramLimitMb << 20;
        var (cols, tileW) = CardGrid(220);
        void Tile(int i, FontAwesomeIcon icon, string title, string value, float share, bool over, string tip)
        {
            if (i % cols != 0)
                ImGui.SameLine();
            var color = over ? Orange : Teal;
            using (Card(tileW, color, over, "synctiles"))
            {
                IconText(icon, color, title, Muted);
                ImGui.TextColored(color, value);
                if (share >= 0)
                    ShareBar(share, color, tileW - CardPad * 2);
            }
            Tooltip(tip);
        }
        Tile(0, FontAwesomeIcon.Memory, T("Texture memory", "Memoria de texturas"),
             $"{FolderStats.Size(res.Vram)} / {cfg.SyncVramLimitMb} MiB", (float)res.Vram / Math.Max(1, vramLimit), res.Vram > vramLimit,
             T("VRAM the modded textures take on others' graphics card. Limit set in Settings.", "VRAM que ocupan las texturas con mods en la tarjeta gráfica de los demás. El límite se cambia en Ajustes."));
        Tile(1, FontAwesomeIcon.Shapes, T("Triangles", "Triángulos"),
             $"{Thousands(res.Triangles)} / {Thousands(cfg.SyncTriangleLimit)}", (float)res.Triangles / Math.Max(1, cfg.SyncTriangleLimit), res.Triangles > cfg.SyncTriangleLimit,
             T("Triangles of the modded models (most detailed level). Limit set in Settings.", "Triángulos de los modelos con mods (el nivel más detallado). El límite se cambia en Ajustes."));
        Tile(2, FontAwesomeIcon.Download, T("Download size", "Tamaño de descarga"),
             TF("{0} · {1} files", "{0} · {1} archivos", FolderStats.Size(res.Bytes), res.Files), -1, false,
             T("What someone downloads the first time they see you (sync plugins compress it, so a bit less).", "Lo que descarga alguien la primera vez que te ve (los plugins lo comprimen, así que algo menos)."));
        Tile(3, FontAwesomeIcon.Cubes, T("Mods", "Mods"), TF("{0} mods", "{0} mods", res.Mods.Count), -1, false,
             TF("{0} game files without mods are not sent.", "{0} archivos del juego sin mods no se envían.", res.Vanilla));

        ImGui.Spacing();
        if (res.Mods.Count == 0)
        {
            Hint(T("Your character wears no modded files right now.", "Tu personaje no lleva archivos con mods ahora mismo."));
            return;
        }
        ImGui.AlignTextToFramePadding();
        Caption(T("Heaviest mods", "Mods más pesados"));
        ImGui.SameLine();
        Segmented("syncsort", ref syncSort, new[] { T("VRAM", "VRAM"), T("Triangles", "Triángulos"), T("Size", "Tamaño") });
        var rows = syncSort switch
        {
            1 => res.Mods.OrderByDescending(m => m.Triangles).ToList(),
            2 => res.Mods.OrderByDescending(m => m.Bytes).ToList(),
            _ => res.Mods,
        };
        var maxVram = Math.Max(1, res.Mods.Max(m => m.Vram));
        using var table = ImRaii.Table("##syncmods", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Mod", "Mod"), ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn(T("VRAM", "VRAM"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Triangles", "Triángulos"), ImGuiTableColumnFlags.WidthFixed, S(80));
        ImGui.TableSetupColumn(T("Size", "Tamaño"), ImGuiTableColumnFlags.WidthFixed, S(70));
        ImGui.TableSetupColumn(T("Files", "Archivos"), ImGuiTableColumnFlags.WidthFixed, S(60));
        ImGui.TableHeadersRow();
        foreach (var m in rows)
        {
            using var id = ImRaii.PushId(m.Dir);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            // A single mod above a fifth of a limit is worth a look.
            var heavy = m.Vram > vramLimit / 5 || m.Triangles > cfg.SyncTriangleLimit / 5;
            if (heavy)
            {
                Icon(FontAwesomeIcon.ExclamationTriangle, Orange);
                ImGui.SameLine(0, S(6));
            }
            if (ImGui.Selectable(m.Name + "##open"))
                plugin.Penumbra.OpenMod(m.Dir, m.Name);
            if (ImGui.IsItemHovered())
                Tooltip(T("Click to open it in Penumbra.", "Clic para abrirlo en Penumbra.")
                        + (heavy ? "\n" + T("Heavy: lower-resolution textures (or an option without them) would make you lighter to sync.",
                                             "Pesado: texturas de menos resolución (o una opción sin ellas) te harían más ligero de sincronizar.") : string.Empty)
                        + string.Concat(m.BigTextures.Select(t => $"\n· {t.File}: {FolderStats.Size(t.Value)}"))
                        + string.Concat(m.BigModels.Where(x => x.Value > 0).Select(x => $"\n· {x.File}: {Thousands(x.Value)} " + T("triangles", "triángulos"))));
            ImGui.TableNextColumn();
            var x0 = ImGui.GetCursorPosX();
            ImGui.TextColored(m.Vram > vramLimit / 5 ? Orange : Muted, FolderStats.Size(m.Vram));
            ImGui.SameLine(x0 + S(62));
            ShareBar((float)m.Vram / maxVram, Teal, Math.Max(S(20), ImGui.GetContentRegionAvail().X));
            ImGui.TableNextColumn();
            ImGui.TextColored(m.Triangles > cfg.SyncTriangleLimit / 5 ? Orange : Muted, m.Triangles > 0 ? Thousands(m.Triangles) : "—");
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, FolderStats.Size(m.Bytes));
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, m.Files.ToString());
        }
    }

    // ================================================================== Glamourer

    private string wardrobeFilter = string.Empty;
    private List<DesignEntry> wardrobeRows = new();
    private string wardrobeRowsKey = string.Empty;
    private Report? wardrobeReport;

    private void DrawWardrobeSection(Report? report)
    {
        Header(FontAwesomeIcon.Tshirt, T("Wardrobe", "Vestidor"),
               T("Your designs as cards with a picture, by Glamourer folder. Click a picture to try it on; “Wear” keeps it on.",
                 "Tus diseños como tarjetas con foto, por carpetas de Glamourer. Clic en una foto para probártelo; “Ponérmelo” lo deja puesto."));
        if (Missing(report, false))
            return;
        var g = report!.Snapshot.Glamourer!;
        if (report != wardrobeReport)
            RefreshWardrobeFilters(g);
        var key = $"{wardrobeFilter}\n{wardrobeType}\n{wardrobeRace}\n{Text.Language}";
        if (report != wardrobeReport || key != wardrobeRowsKey)
        {
            wardrobeReport = report;
            wardrobeRowsKey = key;
            wardrobeRows = g.Designs.Where(d => PassesWardrobeFilters(d)
                                                && Match(wardrobeFilter, d.Name, d.Folder, string.Join(' ', d.Tags), string.Join(' ', d.Mods.Select(m => m.Name)))).ToList();
        }
        DrawWardrobe(wardrobeRows);
    }

    private void DrawDesignsSection(Report? report)
    {
        Header(FontAwesomeIcon.Swatchbook, T("Designs", "Diseños"),
               T("Glamourer's designs as a list: type, folder, tags and associated mods. Organize them by type and fix names and broken associations.",
                 "Los diseños de Glamourer en lista: tipo, carpeta, etiquetas y mods asociados. Ordénalos por tipo y arregla nombres y asociaciones rotas."), Tab.Designs);
        if (Missing(report, false))
            return;
        var moves = report!.DesignPlan?.Moves.Count ?? 0;
        SubTabs("##designtabs",
                (ListSub, T("List", "Lista"), () => DrawDesigns(report)),
                (OrganizeSub, moves > 0 ? TF("Organize ({0})", "Ordenar ({0})", moves) : T("Organize", "Ordenar"), () => DrawDesignBridge(report, report.Snapshot.Glamourer!)),
                (IssuesSub, IssuesLabel(Tab.Designs), () => DrawIssueList(report, Tab.Designs)));
    }

    private void DrawAutomationSection(Report? report)
    {
        Header(FontAwesomeIcon.Magic, T("Automation", "Automatización"),
               T("Glamourer's automation sets: which are on and which designs they use. Mod Curator only reads them.",
                 "Los sets de automatización de Glamourer: cuáles están activos y qué diseños usan. Mod Curator solo los lee."), Tab.Automation);
        if (Missing(report, false))
            return;
        SubTabs("##autotabs",
                (ListSub, T("Sets", "Sets"), () => DrawAutomation(report!.Snapshot.Glamourer!)),
                (IssuesSub, IssuesLabel(Tab.Automation), () => DrawIssueList(report, Tab.Automation)));
    }

    private void DrawAutomation(GlamourerState g)
    {
        if (g.Automation is not { } sets)
        {
            Hint(T("Glamourer's automation file could not be read.", "No se pudo leer el archivo de automatización de Glamourer."));
            return;
        }
        if (sets.Count == 0)
        {
            Hint(T("No automation sets.", "No hay sets de automatización."));
            return;
        }
        var byId = g.Designs.GroupBy(d => d.Id).ToDictionary(x => x.Key, x => x.First());
        ImGui.Spacing();
        var (cols, width) = CardGrid(380);
        var i = 0;
        foreach (var set in sets)
        {
            if (i++ % cols != 0)
                ImGui.SameLine();
            using var id = ImRaii.PushId(i);
            var missing = set.Designs.Count(x => !byId.ContainsKey(x));
            var on = ShownEnabled(set, i);
            using (Card(width, missing > 0 ? Red : on ? GlamourerColor : Muted, false, "automation"))
            {
                IconText(FontAwesomeIcon.Magic, on ? GlamourerColor : Muted, set.Name.Length > 0 ? set.Name : T("(no name)", "(sin nombre)"));
                ImGui.SameLine();
                if (Chip(on ? T("On", "Activo") : T("Off", "Desactivado"), on ? Green : Muted, on ? FontAwesomeIcon.ToggleOn : FontAwesomeIcon.ToggleOff, false, "toggle"))
                    ToggleAutomation(set, i, on);
                Tooltip(on ? T("Click to turn this set off in Glamourer.", "Clic para desactivar este set en Glamourer.")
                                    : T("Click to turn this set on in Glamourer.", "Clic para activar este set en Glamourer."));
                ImGui.TextColored(Muted, TF("{0} designs", "{0} diseños", set.Designs.Count));
                if (missing > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Red, TF("· {0} deleted", "· {0} borrados", missing));
                }
                ImGui.Spacing();
                var first = true;
                foreach (var d in set.Designs.Where(byId.ContainsKey).Select(x => byId[x]).DistinctBy(d => d.Id))
                {
                    if (Chip(d.Name, Pink, FontAwesomeIcon.Tshirt, !first, d.Id.ToString()))
                        OpenInGlamourer(d);
                    first = false;
                    Tooltip(TF("{0}\nClick to open it in Glamourer.", "{0}\nClic para abrirlo en Glamourer.", d.Path));
                }
                for (var k = 0; k < missing; k++)
                {
                    Chip(T("deleted design", "diseño borrado"), Red, FontAwesomeIcon.Unlink, !first, $"missing{k}");
                    first = false;
                }
            }
        }
    }

    /// <summary>
    /// Turns one automation set on or off. Glamourer's IPC only has a global switch, so this uses its chat command,
    /// which takes the set's 1-based position in the list (the order of its file).
    /// </summary>
    private void ToggleAutomation(AutomationSet set, int index, bool on)
    {
        var shownIndex = index;
        // The position may have changed since the last analysis (a set added, removed or moved in Glamourer): read the
        // file again and use the position the set has now, or refuse if its name doesn't single it out.
        var dir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.Parent?.FullName ?? string.Empty, "Glamourer");
        if (DiskReader.ReadAutomation(dir) is { } now)
        {
            if (index - 1 >= now.Count || now[index - 1].Name != set.Name)
            {
                var same = now.Select((x, k) => (x, k)).Where(t => t.x.Name == set.Name).ToList();
                if (same.Count != 1)
                {
                    SetStatus(T("The automation sets changed in Glamourer: analyse again and retry.",
                                "Los sets de automatización cambiaron en Glamourer: vuelve a analizar y reinténtalo."), true);
                    plugin.Scanner.Request(0);
                    return;
                }
                index = same[0].k + 1;
            }
        }
        var verb = on ? "disable" : "enable";
        bool ok;
        try
        {
            ok = Plugin.CommandManager.ProcessCommand($"/glamour automation {verb} {index}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Mod Curator could not toggle an automation set");
            ok = false;
        }
        if (!ok)
        {
            SetStatus(T("Glamourer did not take the command: is it loaded?", "Glamourer no aceptó el comando: ¿está cargado?"), true);
            return;
        }
        // Glamourer writes its file a few seconds later: until an analysis reads the new state, show the one asked for.
        automationWanted[AutomationKey(set, shownIndex)] = (!on, DateTime.UtcNow.AddSeconds(60), DateTime.UtcNow.AddSeconds(8));
        SetStatus(!on ? TF("Turned on: {0}", "Activado: {0}", set.Name) : TF("Turned off: {0}", "Desactivado: {0}", set.Name));
        plugin.Scanner.Request(4000);
    }

    /// <summary>States asked for with the On/Off chip that Glamourer's file may not show yet.</summary>
    private readonly Dictionary<string, (bool On, DateTime Until, DateTime NextScan)> automationWanted = new();

    private static string AutomationKey(AutomationSet set, int index) => $"{index}\n{set.Name}";

    /// <summary>Whether a set shows as on: the state asked for here until the file catches up (or a minute passes; it analyses again every few seconds meanwhile), else the file's.</summary>
    private bool ShownEnabled(AutomationSet set, int index)
    {
        var key = AutomationKey(set, index);
        if (!automationWanted.TryGetValue(key, out var w))
            return set.Enabled;
        if (w.On == set.Enabled || DateTime.UtcNow > w.Until)
        {
            automationWanted.Remove(key);
            return set.Enabled;
        }
        if (DateTime.UtcNow > w.NextScan && !plugin.Scanner.Busy)
        {
            plugin.Scanner.Request(0);
            automationWanted[key] = w with { NextScan = DateTime.UtcNow.AddSeconds(8) };
        }
        return w.On;
    }

    // ================================================================== all issues

    private void DrawAllIssues(Report? report)
    {
        Header(FontAwesomeIcon.ListUl, T("All issues", "Todos los pendientes"),
               T("Everything Mod Curator found, from every section, in one list.", "Todo lo que ha encontrado Mod Curator, de todas las secciones, en una lista."));
        if (IconTextButton(FontAwesomeIcon.ArrowLeft, T("Back to Home", "Volver a Inicio"), "backhome"))
            Select(Tab.Home);
        ImGui.Spacing();
        Scroll("##allissues", () => DrawIssueList(report, null));
    }
}
