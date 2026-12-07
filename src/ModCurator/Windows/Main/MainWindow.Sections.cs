using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;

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
        using var table = ImRaii.Table("collections", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                         | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Collection", "Colección"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Used for", "Se usa para"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("Mods enabled", "Mods activados"), ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn(T("Inherits from", "Hereda de"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableHeadersRow();
        foreach (var c in p.Collections.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(c.Name);
            ImGui.TableNextColumn();
            var roles = new List<string>();
            if (c.Id == p.Yourself)
                roles.Add(T("your character", "tu personaje"));
            if (c.Id == p.PlayerEffective && c.Id != p.Yourself)
                roles.Add(T("your character now", "tu personaje ahora"));
            if (c.Id == p.Default)
                roles.Add(T("base", "base"));
            if (c.Id == p.Interface)
                roles.Add(T("interface", "interfaz"));
            if (c.Id == p.Current)
                roles.Add(T("selected in Penumbra", "seleccionada en Penumbra"));
            if (roles.Count == 0 && c.ReferencedByOthers)
                roles.Add(T("inherited by others", "la heredan otras"));
            if (roles.Count > 0)
                ImGui.TextColored(Green, string.Join(" · ", roles));
            else
                ImGui.TextColored(Muted, "—");
            ImGui.TableNextColumn();
            var own = c.Settings.Values.Count(s => s.Enabled && !s.Inherited);
            var inherited = c.Settings.Values.Count(s => s.Enabled && s.Inherited);
            ImGui.TextUnformatted(inherited > 0 ? TF("{0} (+{1} inherited)", "{0} (+{1} heredados)", own, inherited) : own.ToString());
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, c.Inherits.Count > 0 ? string.Join(", ", c.Inherits.Select(i => p.Collections.FirstOrDefault(x => x.Id.ToString() == i)?.Name ?? i)) : "—");
        }
    }

    private void DrawHairSection(Report? report)
    {
        Header(FontAwesomeIcon.Cut, T("Dawntrail hair", "Pelo Dawntrail"),
               T("Hair mods made before Dawntrail look wrong (flat or too shiny) until their textures are converted. Mod Curator converts them and keeps the originals, so every fix can be restored.",
                 "Los mods de pelo hechos antes de Dawntrail se ven mal (planos o demasiado brillantes) hasta convertir sus texturas. Mod Curator las convierte y guarda los originales, así que todo arreglo se puede restaurar."), Tab.Hair);
        if (Missing(report, true))
            return;
        var backups = plugin.Configuration.HairBackups.Count;
        SubTabs("##hairtabs",
                (IssuesSub, sectionIssues.TryGetValue(Tab.Hair, out var n) && n.Count > 0 ? TF("To convert ({0})", "Por convertir ({0})", n.Count) : T("To convert", "Por convertir"),
                 () => DrawIssueList(report, Tab.Hair)),
                ("backups", backups > 0 ? TF("Backups ({0})", "Copias ({0})", backups) : T("Backups", "Copias"), DrawHairBackups));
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
        if (report != wardrobeReport || wardrobeFilter != wardrobeRowsKey)
        {
            wardrobeReport = report;
            wardrobeRowsKey = wardrobeFilter;
            wardrobeRows = g.Designs.Where(d => Match(wardrobeFilter, d.Name, d.Folder, string.Join(' ', d.Tags), string.Join(' ', d.Mods.Select(m => m.Name)))).ToList();
        }
        ImGui.SetNextItemWidth(S(220));
        ImGui.InputTextWithHint("##wardrobefilter", T("search designs…", "buscar diseños…"), ref wardrobeFilter, 200);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Muted, TF("{0} of {1} designs", "{0} de {1} diseños", wardrobeRows.Count, g.Designs.Count));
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
        var byId = g.Designs.ToDictionary(d => d.Id);
        using var table = ImRaii.Table("automation", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                        | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp);
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn(T("Set", "Set"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn(T("State", "Estado"), ImGuiTableColumnFlags.WidthFixed, S(90));
        ImGui.TableSetupColumn(T("Designs", "Diseños"), ImGuiTableColumnFlags.WidthStretch, 4f);
        ImGui.TableHeadersRow();
        foreach (var set in sets)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(set.Name.Length > 0 ? set.Name : T("(no name)", "(sin nombre)"));
            ImGui.TableNextColumn();
            if (set.Enabled)
                ImGui.TextColored(Green, T("on", "activo"));
            else
                ImGui.TextColored(Muted, T("off", "desactivado"));
            ImGui.TableNextColumn();
            var missing = set.Designs.Count(id => !byId.ContainsKey(id));
            var names = set.Designs.Where(byId.ContainsKey).Select(id => byId[id].Name).Distinct().ToList();
            ImGui.TextUnformatted(names.Count == 0 ? "—" : string.Join(", ", names.Take(6)) + (names.Count > 6 ? " …" : string.Empty));
            if (names.Count > 6 && ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", names));
            if (missing > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Red, TF("({0} deleted)", "({0} borrados)", missing));
            }
        }
    }

    // ================================================================== all issues

    private void DrawAllIssues(Report? report)
    {
        Header(FontAwesomeIcon.ListUl, T("All issues", "Todos los avisos"),
               T("Everything Mod Curator found, from every section, in one list.", "Todo lo que ha encontrado Mod Curator, de todas las secciones, en una lista."));
        if (IconTextButton(FontAwesomeIcon.ArrowLeft, T("Back to Home", "Volver a Inicio"), "backhome"))
            Select(Tab.Home);
        ImGui.Spacing();
        Scroll("##allissues", () => DrawIssueList(report, null));
    }
}
