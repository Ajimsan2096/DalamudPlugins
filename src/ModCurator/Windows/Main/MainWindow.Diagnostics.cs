using DalamudPlugins.Shared.Security;
using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    private string diagFilter = string.Empty;
    private string? diagDir;

    private void DrawDiagnostics()
    {
        ImGui.Spacing();
        if (!ImGui.CollapsingHeader(T("Diagnostics", "Diagnóstico")))
            return;
        var report = plugin.Scanner.Latest;
        if (report?.Snapshot.Penumbra is not { } p)
        {
            Hint(T("Penumbra is not loaded, or there is no analysis yet.", "Penumbra no está cargado, o aún no hay análisis."));
            return;
        }
        var withMeta = p.Mods.Count(m => m.Files.MetaFound);
        var empty = p.Mods.Where(m => m.Files.MetaFound && m.Files.IsEmpty).ToList();
        var noted = p.Mods.Count(m => m.Files.ReadNotes.Count > 0);
        ImGui.TextUnformatted(TF("Mod folder: {0}", "Carpeta de mods: {0}", p.ModDirectory));
        ImGui.TextUnformatted(TF("{0} mods · {1} with meta.json · {2} read as empty · {3} with read problems",
                                 "{0} mods · {1} con meta.json · {2} leídos como vacíos · {3} con problemas de lectura",
                                 p.Mods.Count, withMeta, empty.Count, noted));
        ImGui.TextUnformatted(TF("Last analysis: reading {0:0} ms in the game thread, {1:0} ms in the background.",
                                 "Último análisis: {0:0} ms de lectura en el hilo del juego, {1:0} ms en segundo plano.",
                                 report.Snapshot.GatherTime.TotalMilliseconds, (report.Snapshot.Duration - report.Snapshot.GatherTime).TotalMilliseconds));

        if (ImGui.Button(T("Copy report", "Copiar informe")))
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Mod Curator {plugin.Version} · Penumbra API {p.Version.Item1}.{p.Version.Item2}");
            sb.AppendLine($"Mods {p.Mods.Count}, meta {withMeta}, empty {empty.Count}, notes {noted}");
            foreach (var m in empty.Take(2).Concat(p.Mods.Where(m => m.Files.ReadNotes.Count > 0 && !m.Files.IsEmpty).Take(1)))
            {
                sb.AppendLine();
                sb.AppendLine($"== {m.Name} ({m.Dir}) groups={m.Files.GroupFiles} paths={m.Files.AllPaths.Count}");
                foreach (var n in m.Files.ReadNotes)
                    sb.AppendLine("note: " + n);
                sb.AppendLine(Data.DiskReader.Describe(p.ModDirectory, m.Dir));
            }
            ImGui.SetClipboardText(Redactor.CleanLines(sb.ToString()));
            SetStatus(T("Report copied. It contains folder and file names of a few mods and the start of their json files, nothing else.",
                        "Informe copiado. Contiene nombres de carpetas y archivos de unos pocos mods y el principio de sus json, nada más."));
        }
        Tooltip(T("Copies what Mod Curator sees for a few mods (empty ones first), to find out why they can't be read.",
                  "Copia lo que Mod Curator ve de unos pocos mods (primero los vacíos), para averiguar por qué no se pueden leer."));

        ImGui.SetNextItemWidth(S(240));
        ImGui.InputTextWithHint("##diag", T("look at one mod…", "ver un mod…"), ref diagFilter, 100);
        if (diagFilter.Length > 0)
            foreach (var m in p.Mods.Where(m => m.Name.Contains(diagFilter, StringComparison.OrdinalIgnoreCase)).Take(8))
                if (ImGui.Selectable($"{m.Name}##diag{m.Dir}", diagDir == m.Dir))
                    diagDir = m.Dir;
        if (diagDir != null && p.Mods.FirstOrDefault(m => m.Dir == diagDir) is { } mod)
        {
            var f = mod.Files;
            using (ImRaii.PushIndent())
            {
                ImGui.TextUnformatted($"{mod.Path}  ·  {mod.Dir}");
                ImGui.TextUnformatted(TF("meta.json: {0} · group files: {1} · option groups read: {2} · game files: {3} · metadata: {4}",
                                         "meta.json: {0} · archivos de grupo: {1} · grupos leídos: {2} · archivos del juego: {3} · metadatos: {4}",
                                         f.MetaFound ? "ok" : "—", f.GroupFiles, f.Groups.Count, f.AllPaths.Count, string.Join(", ", f.AllManipulations)));
                ImGui.TextUnformatted(TF("Detected: {0}", "Detectado: {0}", GamePaths.Describe(f)));
                foreach (var n in f.ReadNotes)
                    ImGui.TextColored(Orange, n);
                foreach (var path in f.AllPaths.Take(6))
                    ImGui.TextColored(Muted, path);
            }
        }
    }

    private static string SchemeLabel(string key) => key switch
    {
        "Scaling" => T("Race scaling only (RSP)", "Solo escalado de raza (RSP)"),
        "Outfit" => T("Gear for 3+ slots", "Equipo de 3+ piezas"),
        "Pack" => T("Mixed packs", "Packs mezclados"),
        "FaceAll" => T("Face textures for every race (teeth, skin…)", "Texturas de cara de todas las razas (dientes, piel…)"),
        "FaceSculpt" => T("Face sculpts (face models)", "Esculpidos de cara (modelos de cara)"),
        "GearPack" => T("Gear refits and packs (many items)", "Refits y packs de equipo (muchas piezas)"),
        "Emote" => T("Emotes", "Emotes"),
        "VfxSkill" => T("Job skill effects", "Efectos de skills de un job"),
        "VfxTeleport" => T("Teleport effects", "Efectos de teletransporte"),
        "VfxSwap" => T("Class / job swaps", "Cambios de clase (class swap)"),
        _ => Enum.TryParse<ContentKind>(key, out var k) ? GamePaths.KindName(k) : key,
    };
}
