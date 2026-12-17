using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SkinStudio.Core;
using SkinStudio.Services;
using SkinStudio.Tutorial;
using static SkinStudio.Text;
namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    // ------------------------------------------------------------------ header

    private void DrawHeader()
    {
        var penumbra = plugin.Penumbra.Available;
        // The primary action until the body is read, and again when the reading is out of date.
        var firstRead = Ws.Scan == null || Ws.OutOfDate != null;
        using (ImRaii.Disabled(Ws.Scanning || !penumbra))
            if (Ui.Button(FontAwesomeIcon.Sync, Ws.Scan == null ? T("Read my body", "Leer mi cuerpo") : T("Read again", "Volver a leer"), firstRead))
                Ws.Rescan();
        Tut.Anchor("header.read");
        Ui.Tooltip(T("Reads the body your character shows now: take off your gear (or wear your body mod's smallclothes) to get the whole body. Read again after changing body mod or skin textures.",
                     "Lee el cuerpo que tu personaje muestra ahora: quítate el equipo (o ponte la ropa interior de tu mod de cuerpo) para tener el cuerpo entero. Vuelve a leerlo al cambiar de mod de cuerpo o de texturas de piel."));
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.FolderOpen, T("Project", "Proyecto")))
            ImGui.OpenPopup("##project");
        Tut.Anchor("header.project");
        Ui.Tooltip(T("Start a new project, or open one saved in a mod to keep working on it.",
                     "Empieza un proyecto nuevo, o abre uno guardado en un mod para seguir con él."));
        DrawProjectPopups();

        ImGui.SameLine();
        ImGui.TextColored(Ui.Muted, "|");
        ImGui.SameLine();
        var liveStart = ImGui.GetCursorScreenPos();
        var live = Cfg.LivePreview;
        if (ImGui.Checkbox(T("Live preview", "Vista previa"), ref live))
        {
            Cfg.LivePreview = live;
            plugin.SaveConfig();
            if (live)
                Ws.Painter.MarkDirty();
            else
                Ws.Preview.Stop();
        }
        Ui.Tooltip(T("Shows the result on your character with a temporary Penumbra mod. Nothing is installed; it goes away when you turn this off or close the game. Sync plugins may share it while it is on.",
                     "Muestra el resultado en tu personaje con un mod temporal de Penumbra. No se instala nada; se quita al desactivar esto o cerrar el juego. Los plugins de sincronización pueden compartirlo mientras está activo."));
        ImGui.SameLine();
        if (Ws.Preview.Active)
        {
            Ui.Chip(T("on", "activa"), Ui.Success, FontAwesomeIcon.Eye, T("The preview is on your character now.", "La vista previa está ahora en tu personaje."));
            ImGui.SameLine();
        }
        using (ImRaii.Disabled(!Cfg.LivePreview))
        {
            var sizes = new[] { T("Full size", "Tamaño completo"), T("Half size", "Mitad"), T("Quarter size", "Un cuarto") };
            ImGui.SetNextItemWidth(sizes.Max(x => ImGui.CalcTextSize(x).X) + ImGui.GetFrameHeight() + ImGui.GetStyle().FramePadding.X * 2);
            var idx = Cfg.PreviewDivisor switch { 1 => 0, 4 => 2, _ => 1 };
            if (ImGui.Combo("##previewSize", ref idx, sizes, sizes.Length))
            {
                Cfg.PreviewDivisor = idx switch { 0 => 1, 2 => 4, _ => 2 };
                plugin.SaveConfig();
                Ws.Painter.MarkDirty();
            }
        }
        Tut.AnchorRect("header.live", liveStart, ImGui.GetItemRectMax());
        Ui.Tooltip(T("Size of the preview textures: smaller ones update faster. The saved mod is always full size.",
                     "Tamaño de las texturas de la vista previa: las pequeñas se actualizan antes. El mod guardado siempre va a tamaño completo."));

        // Right side: tour, settings, save (the primary action).
        var saveText = T("Save as mod", "Guardar como mod");
        var iconW = Ui.IconButtonWidth(FontAwesomeIcon.GraduationCap);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        Ui.AlignRight(iconW * 2 + spacing * 2 + Ui.ButtonWidth(FontAwesomeIcon.Save, saveText));
        if (Ui.IconButton("tour", FontAwesomeIcon.GraduationCap, T("Guided tour: every part of Skin Studio, step by step.", "Visita guiada: cada parte de Skin Studio, paso a paso.")))
            Tut.Start();
        ImGui.SameLine();
        if (Ui.IconButton("settings", FontAwesomeIcon.Cog, T("Settings", "Ajustes")) || openSettings)
        {
            openSettings = false;
            ImGui.OpenPopup("##settings");
        }
        Tut.Anchor("header.settings");
        ImGui.SameLine();
        var canSave = !plugin.Exporter.Saving && Ws.Scan != null && Layers.Any(l => l.Visible);
        using (ImRaii.Disabled(!canSave))
            if (Ui.Button(FontAwesomeIcon.Save, saveText, true))
                ImGui.OpenPopup("##save");
        Tut.Anchor("header.save");
        Ui.Tooltip(canSave
            ? T("Save the result as a Penumbra mod (Ctrl+S).", "Guarda el resultado como mod de Penumbra (Ctrl+S).")
            : plugin.Exporter.Saving ? T("Saving…", "Guardando…")
            : Ws.Scan == null ? T("Read your body first.", "Primero lee tu cuerpo.")
            : T("Add a visible layer first.", "Primero añade una capa visible."));
        DrawSavePopup();
        DrawSettingsPopup();

        DrawStatusLine(penumbra);
        ImGui.Dummy(Ui.S(0, 2));
    }

    /// <summary>The button that copies the diagnostic report (also when the reading failed).</summary>
    private void DrawCopyReport()
    {
        var problems = DiagLog.Count(DiagLog.Level.Warning);
        if (Ui.GhostButton("copyDetails", FontAwesomeIcon.Clipboard,
                           T("Copy a full report for problems: versions, your body's files and materials, each layer, the preview and saving, your settings and the latest messages. Paste it when you report a problem. Your Windows user name is left out.",
                             "Copiar un informe completo para problemas: versiones, los archivos y materiales de tu cuerpo, cada capa, la vista previa y el guardado, tus ajustes y los últimos mensajes. Pégalo al informar de un problema. Tu nombre de usuario de Windows no se incluye.") +
                           (problems > 0 ? "\n" + TF("{0} warning(s) or error(s) recorded.", "{0} aviso(s) o error(es) registrados.", problems) : string.Empty),
                           problems > 0 ? Ui.Warning : null))
            CopyReport(plugin);
    }

    /// <summary>Copies the diagnostic report and also writes it next to the settings (for reports too long to paste).</summary>
    internal static void CopyReport(Plugin plugin)
    {
        var report = DiagnosticReport.Build(plugin);
        ImGui.SetClipboardText(report);
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "skinstudio-report.txt"), report);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Skin Studio: could not write the report file");
        }
        Plugin.Notify(T("Report copied: paste it where you report the problem. It is also saved as skinstudio-report.txt in Skin Studio's settings folder.",
                        "Informe copiado: pégalo donde informes del problema. También se guarda como skinstudio-report.txt en la carpeta de ajustes de Skin Studio."), false);
    }

    /// <summary>One line under the toolbar: what Skin Studio is doing or what went wrong, with an icon.</summary>
    private void DrawStatusLine(bool penumbra)
    {
        if (!penumbra)
        {
            Ui.Status(T("Penumbra is not loaded: Skin Studio needs it to read your body and to preview and save.",
                        "Penumbra no está cargado: Skin Studio lo necesita para leer tu cuerpo, la vista previa y guardar."), StatusKind.Error);
            return;
        }
        if (Ws.Scanning)
            Ui.Status(T("Reading your body…", "Leyendo tu cuerpo…"), StatusKind.Busy);
        else if (Ws.ScanError != null)
        {
            Ui.Status(Ws.ScanError, StatusKind.Error);
            ImGui.SameLine();
            DrawCopyReport();
        }
        else if (Ws.Scan is { } scan)
        {
            var statusStart = ImGui.GetCursorScreenPos();
            Ui.Chip(scan.CollectionName, Ui.Accent, FontAwesomeIcon.LayerGroup, T("The Penumbra collection your character uses: the preview and the saved mod go there.",
                                                                                   "La colección de Penumbra que usa tu personaje: la vista previa y el mod guardado van ahí."));
            ImGui.SameLine();
            Ui.Chip(TF("{0} skin(s)", "{0} piel(es)", scan.Groups.Count), Ui.Accent, FontAwesomeIcon.User);
            if (scan.Notes.Count > 0)
            {
                ImGui.SameLine();
                Ui.Chip(TF("{0} file(s) could not be read", "{0} archivo(s) no se pudieron leer", scan.Notes.Count), Ui.Warning, FontAwesomeIcon.ExclamationTriangle,
                        string.Join("\n", scan.Notes.Take(15)));
            }
            if (Ws.OutOfDate is { } outOfDate)
            {
                ImGui.SameLine();
                Ui.Chip(T("Read again?", "¿Volver a leer?"), Ui.Warning, FontAwesomeIcon.Sync,
                        outOfDate + "\n" + T("If your body, skin or face changed, press “Read again” so the preview and the saved mod use it.",
                                             "Si tu cuerpo, piel o cara cambiaron, pulsa “Volver a leer” para que la vista previa y el mod guardado los usen."));
            }
            if (Ws.Painter.Dropped.Count > 0)
            {
                ImGui.SameLine();
                Ui.Chip(TF("{0} layer(s) left out", "{0} capa(s) sin pintar", Ws.Painter.Dropped.Values.Sum()), Ui.Warning, FontAwesomeIcon.ExclamationTriangle,
                        TF("A texture takes at most {0} layers: the topmost ones past that are not painted. Merge some pictures into one, or hide the layers you don't need.",
                           "Una textura admite como mucho {0} capas: las de más arriba a partir de ahí no se pintan. Une algunas imágenes en una u oculta las capas que no necesites.",
                           Core.Baker.MaxLayers) + "\n\n" +
                        string.Join("\n", Ws.Painter.Dropped.Select(d => $"{System.IO.Path.GetFileName(d.Key)}: {d.Value}")));
            }
            ImGui.SameLine();
            DrawCopyReport();
            Tut.AnchorRect("header.status", statusStart, ImGui.GetItemRectMax());
        }
        else
            Ui.Status(T("Press “Read my body” to start.", "Pulsa “Leer mi cuerpo” para empezar."), StatusKind.Info);

        // What is happening now, on the right of the same line.
        var exporter = plugin.Exporter;
        if (exporter.Saving && exporter.Status != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Ui.Muted, "·");
            ImGui.SameLine();
            ImGui.ProgressBar(exporter.Progress, new Vector2(S(90), ImGui.GetTextLineHeight()), string.Empty);
            ImGui.SameLine();
            Ui.Status(exporter.Status, StatusKind.Busy);
        }
        else if (exporter.Status != null)
        {
            ImGui.SameLine();
            Ui.Status(exporter.Status, exporter.StatusIsError ? StatusKind.Error : StatusKind.Success);
        }
        else if ((Ws.Painter.Error ?? Ws.Preview.Error) is { } problem)
        {
            ImGui.SameLine();
            Ui.Status(problem, StatusKind.Warning);
        }
        else if (Ws.Painter.Baking)
        {
            ImGui.SameLine();
            Ui.Status(T("painting…", "pintando…"), StatusKind.Busy);
        }
    }
}
