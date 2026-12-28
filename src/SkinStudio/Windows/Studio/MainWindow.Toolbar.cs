using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

internal sealed partial class MainWindow
{
    private const string ProjectMenu = "##project", PreviewMenu = "##previewOptions", HelpMenu = "##help";

    /// <summary>What concerns the whole project, from reading the body at the left to saving the mod at the right.</summary>
    private void DrawHeader()
    {
        var penumbra = plugin.Penumbra.Available;
        var firstRead = Ws.Scan == null || Ws.OutOfDate != null;
        using (ImRaii.Disabled(Ws.Scanning || !penumbra))
            if (Ui.Button(FontAwesomeIcon.Sync, Ws.Scan == null ? T("Read my body", "Leer mi cuerpo") : T("Read again", "Volver a leer"), firstRead))
                Ws.Rescan();
        Tut.Anchor("header.read");
        Ui.Tooltip((Ws.OutOfDate is { } outOfDate ? outOfDate + "\n\n" : string.Empty) +
                   T("Reads the body your character shows now: take off your gear (or wear your body mod's smallclothes) to get the whole body. Read again after changing body mod or skin textures.",
                     "Lee el cuerpo que tu personaje muestra ahora: quítate el equipo (o ponte la ropa interior de tu mod de cuerpo) para tener el cuerpo entero. Vuelve a leerlo al cambiar de mod de cuerpo o de texturas de piel."));
        ImGui.SameLine();
        if (Ui.MenuButton("projectMenu", FontAwesomeIcon.FolderOpen, T("Project", "Proyecto"),
                          T("Start a new project, open one saved in a mod, recover layers or export the design.",
                            "Empieza un proyecto nuevo, abre uno guardado en un mod, recupera capas o exporta el diseño.")))
            ImGui.OpenPopup(ProjectMenu);
        Tut.Anchor("header.project");
        DrawProjectMenu();

        Ui.Divider();
        DrawUndoRedo();
        Ui.Divider();
        DrawLivePreview();

        var saveText = T("Save as mod", "Guardar como mod");
        var help = Ui.MenuButtonWidth(FontAwesomeIcon.Question, string.Empty);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        Ui.AlignRight(help + Ui.IconButtonWidth(FontAwesomeIcon.Cog) + spacing * 2 + Ui.ButtonWidth(FontAwesomeIcon.Save, saveText));
        if (Ui.MenuButton("helpMenu", FontAwesomeIcon.Question, string.Empty, T("Help: guided tour, shortcuts, what's new and the report for problems.",
                                                                               "Ayuda: visita guiada, atajos, novedades y el informe para problemas.")))
            ImGui.OpenPopup(HelpMenu);
        Tut.Anchor("header.help");
        DrawHelpMenu();
        ImGui.SameLine();
        if (Ui.IconButton("settings", FontAwesomeIcon.Cog, T("Settings", "Ajustes"), panels.Contains(Panel.Settings)))
            Toggle(Panel.Settings);
        Tut.Anchor("header.settings");
        ImGui.SameLine();
        var blocker = plugin.Exporter.Blocker;
        using (ImRaii.Disabled(blocker != null))
            if (Ui.Button(FontAwesomeIcon.Save, saveText, true))
                Open(Panel.Save);
        Tut.Anchor("header.save");
        Ui.Tooltip(blocker ?? T("Save the result as a Penumbra mod (Ctrl+S).", "Guarda el resultado como mod de Penumbra (Ctrl+S)."));

        if (!penumbra)
            Ui.Callout(FontAwesomeIcon.TimesCircle, Ui.Danger, T("Penumbra is not loaded", "Penumbra no está cargado"),
                       T("Body Studio needs it to read your body, for the live preview and to save.", "Body Studio lo necesita para leer tu cuerpo, para la vista previa y para guardar."));
        ImGui.Dummy(Ui.S(0, 1));
    }

    private void Toggle(Panel p)
    {
        if (panels.Contains(p))
            Close(p);
        else
            Open(p);
    }

    private void DrawUndoRedo()
    {
        using (ImRaii.Disabled(!Ed.CanUndo))
            if (Ui.IconButton("undo", FontAwesomeIcon.Undo, T("Undo (Ctrl+Z)", "Deshacer (Ctrl+Z)")))
                Ed.Undo();
        ImGui.SameLine(0, S(3));
        using (ImRaii.Disabled(!Ed.CanRedo))
            if (Ui.IconButton("redo", FontAwesomeIcon.Redo, T("Redo (Ctrl+Y)", "Rehacer (Ctrl+Y)")))
                Ed.Redo();
    }

    private void DrawLivePreview()
    {
        var start = ImGui.GetCursorScreenPos();
        var on = Cfg.LivePreview;
        if (Ui.IconButtonWithState(on ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash, T("Live preview", "Vista previa"), on,
                                   (Ws.Preview.Active ? T("The preview is on your character now.", "La vista previa está ahora en tu personaje.") + "\n\n" : string.Empty) +
                                   T("Shows the result on your character with a temporary Penumbra mod. Nothing is installed; it goes away when you turn this off or close the game. Sync plugins may share it while it is on.",
                                     "Muestra el resultado en tu personaje con un mod temporal de Penumbra. No se instala nada; se quita al desactivar esto o cerrar el juego. Los plugins de sincronización pueden compartirlo mientras está activo.")))
            Ws.SetLivePreview(!on);
        ImGui.SameLine(0, S(1));
        if (Ui.MenuButton("previewMenu", null, string.Empty, T("Size of the preview", "Tamaño de la vista previa"), lit: on))
            ImGui.OpenPopup(PreviewMenu);
        Tut.AnchorRect("header.live", start, ImGui.GetItemRectMax());
        using var popup = Ui.Menu(PreviewMenu);
        if (!popup)
            return;
        Ui.MenuTitle(T("Size of the preview textures", "Tamaño de las texturas de la vista previa"));
        foreach (var (divisor, label, tip) in new[]
                 {
                     (1, T("Full size", "Tamaño completo"), T("As sharp as the saved mod, the slowest to update.", "Tan nítida como el mod guardado; la más lenta en actualizarse.")),
                     (2, T("Half size", "Mitad"), T("A good balance while you work.", "Un buen equilibrio mientras trabajas.")),
                     (4, T("Quarter size", "Un cuarto"), T("The fastest to update.", "La más rápida en actualizarse.")),
                 })
        {
            if (ImGui.RadioButton(label, Cfg.PreviewDivisor == divisor))
            {
                Cfg.PreviewDivisor = divisor;
                plugin.SaveConfig();
                Ws.Painter.MarkDirty();
            }
            Tooltip(tip);
        }
        ImGui.Separator();
        ImGui.TextColored(Muted, T("The saved mod is always full size.", "El mod guardado siempre va a tamaño completo."));
    }

    private void DrawHelpMenu()
    {
        using var popup = Ui.Menu(HelpMenu);
        if (!popup)
            return;
        if (Ui.MenuRow(FontAwesomeIcon.GraduationCap, T("Guided tour", "Visita guiada"), T("Every part of Body Studio, step by step.", "Cada parte de Body Studio, paso a paso."), Ui.Accent))
            Tut.Start();
        if (Ui.MenuRow(FontAwesomeIcon.Keyboard, T("Keyboard shortcuts", "Atajos de teclado"), T("Every key and what it does.", "Todas las teclas y lo que hacen."), Ui.Accent))
            Open(Panel.Shortcuts);
        if (Ui.MenuRow(FontAwesomeIcon.Gift, T("What's new", "Novedades"),
                       T("What changed in the latest versions (also /bodystudio changelog).", "Qué ha cambiado en las últimas versiones (también /bodystudio changelog)."), Ui.Accent))
            plugin.ShowChangelog();
        ImGui.Separator();
        if (Ui.MenuRow(FontAwesomeIcon.TachometerAlt, T("Performance", "Rendimiento"),
                       T("What the game, your computer and Body Studio are using right now: processor, graphics card and memory (also /bodystudio perf).",
                         "Lo que están usando ahora mismo el juego, tu ordenador y Body Studio: procesador, tarjeta gráfica y memoria (también /bodystudio perf)."), Ui.Accent))
            Open(Panel.Performance);
        var problems = DiagLog.Count(DiagLog.Level.Warning);
        if (Ui.MenuRow(FontAwesomeIcon.Clipboard, T("Copy the report for problems", "Copiar el informe para problemas"),
                       T("Copy a full report for problems: versions, your body's files and materials, each layer, the preview and saving, your settings and the latest messages. Paste it when you report a problem. Your Windows user name is left out.",
                         "Copiar un informe completo para problemas: versiones, los archivos y materiales de tu cuerpo, cada capa, la vista previa y el guardado, tus ajustes y los últimos mensajes. Pégalo al informar de un problema. Tu nombre de usuario de Windows no se incluye.") +
                       (problems > 0 ? "\n" + TF("{0} warning(s) or error(s) recorded.", "{0} aviso(s) o error(es) registrados.", problems) : string.Empty),
                       problems > 0 ? Ui.Warning : Ui.Accent))
            CopyReport(plugin);
    }

    internal static void CopyReport(Plugin plugin)
    {
        var report = DiagnosticReport.Build(plugin);
        ImGui.SetClipboardText(report);
        try
        {
            File.WriteAllText(Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "skinstudio-report.txt"), report);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not write the report file");
        }
        Plugin.Notify(T("Report copied: paste it where you report the problem. It is also saved as skinstudio-report.txt in Body Studio's settings folder.",
                        "Informe copiado: pégalo donde informes del problema. También se guarda como skinstudio-report.txt en la carpeta de ajustes de Body Studio."), false);
    }

    private static float StatusBarHeight => ImGui.GetTextLineHeight() + S(8);

    /// <summary>The line at the bottom: at the left what was read and what is being done, at the right what the mouse does in the view.</summary>
    private void DrawStatusBar()
    {
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + S(1));
        var start = ImGui.GetCursorScreenPos();
        var any = false;
        void Next()
        {
            if (any)
                ImGui.SameLine();
            any = true;
        }

        if (Ws.Scanning)
        {
            Next();
            Ui.Status(T("Reading your body…", "Leyendo tu cuerpo…"), StatusKind.Busy);
        }
        else if (Ws.ScanError != null)
        {
            Next();
            Ui.Status(Ws.ScanError, StatusKind.Error);
        }
        else if (Ws.Scan is { } scan)
        {
            Next();
            Ui.Chip(scan.CollectionName, Ui.Accent, FontAwesomeIcon.LayerGroup, T("The Penumbra collection your character uses: the preview and the saved mod go there.",
                                                                                   "La colección de Penumbra que usa tu personaje: la vista previa y el mod guardado van ahí."));
            if (scan.Notes.Count > 0)
            {
                Next();
                Ui.Chip(TF("{0} file(s) could not be read", "{0} archivo(s) no se pudieron leer", scan.Notes.Count), Ui.Warning, FontAwesomeIcon.ExclamationTriangle,
                        string.Join("\n", scan.Notes.Take(15)));
            }
            if (Ws.OutOfDate is { } outOfDate)
            {
                Next();
                Ui.Chip(T("Read again?", "¿Volver a leer?"), Ui.Warning, FontAwesomeIcon.Sync,
                        outOfDate + "\n" + T("If your body, skin or face changed, press “Read again” so the preview and the saved mod use it.",
                                             "Si tu cuerpo, piel o cara cambiaron, pulsa “Volver a leer” para que la vista previa y el mod guardado los usen."));
            }
            if (Ws.Painter.Dropped.Count > 0)
            {
                Next();
                Ui.Chip(TF("{0} layer(s) left out", "{0} capa(s) sin pintar", Ws.Painter.Dropped.Values.Sum()), Ui.Warning, FontAwesomeIcon.ExclamationTriangle,
                        TF("A texture takes at most {0} layers: the topmost ones past that are not painted. Merge some pictures into one, or hide the layers you don't need.",
                           "Una textura admite como mucho {0} capas: las de más arriba a partir de ahí no se pintan. Une algunas imágenes en una u oculta las capas que no necesites.",
                           Baker.MaxLayers) + "\n\n" +
                        string.Join("\n", Ws.Painter.Dropped.Select(d => $"{Path.GetFileName(d.Key)}: {d.Value}")));
            }
        }
        if (any)
            Tut.AnchorRect("header.status", start, ImGui.GetItemRectMax());

        var exporter = plugin.Exporter;
        if (exporter.Saving && exporter.Status != null)
        {
            Next();
            ImGui.ProgressBar(exporter.Progress, new Vector2(S(90), ImGui.GetTextLineHeight()), string.Empty);
            Next();
            Ui.Status(exporter.Status, StatusKind.Busy);
        }
        else if (exporter.Status != null)
        {
            Next();
            Ui.Status(exporter.Status, exporter.StatusIsError ? StatusKind.Error : StatusKind.Success);
        }
        else if ((Ws.Painter.Error ?? Ws.Preview.Error) is { } problem)
        {
            Next();
            Ui.Status(problem, StatusKind.Warning);
        }
        else if (ExportingDesign)
        {
            Next();
            Ui.Status(T("Exporting the design…", "Exportando el diseño…"), StatusKind.Busy);
        }
        else if (Ws.Painter.Baking)
        {
            Next();
            Ui.Status(T("painting…", "pintando…"), StatusKind.Busy);
        }

        if (viewHelp.Length == 0 || Ws.Scan == null || FaceEditing)
            return;
        // Aligned with the view, unless what is at the left reaches further.
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        var from = Math.Max(viewLeft, (any ? ImGui.GetItemRectMax().X : start.X) + S(16));
        if (right - from < S(120))
            return;
        ImGui.GetWindowDrawList().AddText(new Vector2(from, start.Y + S(1)), ImGui.GetColorU32(Muted), Fit(viewHelp, right - from));
        if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(new Vector2(from, start.Y), new Vector2(right, start.Y + StatusBarHeight)))
            ImGui.SetTooltip(viewHelp.Replace(" · ", "\n"));
    }
}
