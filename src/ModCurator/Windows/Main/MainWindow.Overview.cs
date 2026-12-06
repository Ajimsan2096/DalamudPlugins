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

public sealed partial class MainWindow
{
    // ================================================================== overview

    private void DrawOverview(Report? report)
    {
        if (report == null)
        {
            if (plugin.Scanner.Busy)
                ImGui.TextWrapped(T("Reading Penumbra and Glamourer…", "Leyendo Penumbra y Glamourer…"));
            else
                ImGui.TextWrapped(T("No analysis yet. Press “Analyse again”.", "Aún no hay análisis. Pulsa “Volver a analizar”."));
            return;
        }
        var s = report.Snapshot;

        ImGui.TextUnformatted(T("Plugins", "Plugins"));
        PluginLine("Penumbra", s.Penumbra?.Version);
        PluginLine("Glamourer", s.Glamourer?.Version);
        Hint(T("Mod Curator only reads them by itself. It changes something only when you apply it from a preview: moving or renaming mods in Penumbra's list, disabling mods that do nothing, or converting pre-Dawntrail hair textures (originals saved). All of it can be undone.",
               "Mod Curator por sí solo solo los lee. Solo cambia algo cuando lo aplicas desde una vista previa: mover o renombrar mods en la lista de Penumbra, desactivar mods que no hacen nada o convertir texturas de pelo pre-Dawntrail (con copia de los originales). Todo se puede deshacer."));
        ImGui.Spacing();

        ImGui.TextUnformatted(T("Tidiness", "Orden"));
        foreach (var area in Enum.GetValues<Area>())
        {
            if (area != Area.Designs && s.Penumbra == null || area == Area.Designs && s.Glamourer == null)
                continue;
            var score = report.Scores.GetValueOrDefault(area, 100);
            var color = score >= 85 ? Green : score >= 60 ? Orange : Red;
            using (ImRaii.PushColor(ImGuiCol.PlotHistogram, color))
                ImGui.ProgressBar(score / 100f, new Vector2(S(220), 0), $"{score}%");
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Finding.AreaName(area));
        }
        Hint(T("100% = nothing to fix. Errors weigh most, suggestions little and information nothing; ignored items don't count.",
               "100% = nada que arreglar. Los errores pesan más, las sugerencias poco y la información nada; lo ignorado no cuenta."));
        ImGui.Spacing();

        if (s.Penumbra is { } p)
        {
            var folders = p.Mods.Select(m => m.Folder).Where(f => f.Length > 0).Distinct().Count();
            ImGui.TextUnformatted(TF("{0} mods in {1} folders ({2} in the root) · {3} collections · {4} mods enabled somewhere",
                                     "{0} mods en {1} carpetas ({2} en la raíz) · {3} colecciones · {4} mods activados en alguna",
                                     p.Mods.Count, folders, p.Mods.Count(m => m.Folder.Length == 0), p.Collections.Count, report.EnabledSomewhere.Count));
            if (s.PlayerRace != null)
                ImGui.TextUnformatted(TF("Your character now: {0} ({1}) · collection: {2}", "Tu personaje ahora: {0} ({1}) · colección: {2}",
                                         GamePaths.RaceName(s.PlayerRace), s.PlayerRace,
                                         p.Collections.FirstOrDefault(c => c.Id == p.PlayerEffective)?.Name ?? "—"));
        }
        if (s.Glamourer is { } g)
            ImGui.TextUnformatted(TF("{0} designs ({1} in the root) · {2} automation sets", "{0} diseños ({1} en la raíz) · {2} sets de automatización",
                                     g.Designs.Count, g.Designs.Count(d => d.Folder.Length == 0), g.Automation?.Count.ToString() ?? "?"));
        ImGui.Spacing();
        ImGui.Separator();

        var groups = topGroups;
        if (groups.Count == 0)
        {
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextUnformatted(T("Everything looks tidy.", "Todo parece ordenado."));
            return;
        }
        ImGui.TextUnformatted(T("What to look at first", "Qué mirar primero"));
        foreach (var (rule, sev, count) in groups.Take(10))
        {
            var (icon, color) = Look(sev);
            Icon(icon, color);
            ImGui.SameLine();
            if (ImGui.Selectable($"{Rules.Describe(rule).Title}  ({count})##{rule}"))
            {
                onlyRule = rule;
                search = string.Empty;
                minSeverity = 0;
                areaFilter = 0;
                forceTab = Tab.Issues;
            }
            Tooltip(Rules.Describe(rule).About);
        }
    }

    private static void PluginLine(string name, (int, int)? version)
    {
        if (version is { } v)
        {
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextUnformatted($"{name} (API {v.Item1}.{v.Item2})");
        }
        else
        {
            Icon(FontAwesomeIcon.MinusCircle, Muted);
            ImGui.SameLine();
            ImGui.TextColored(Muted, TF("{0}: not loaded", "{0}: no está cargado", name));
        }
    }
}
