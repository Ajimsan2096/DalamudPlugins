using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using SkinStudio.Core;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>What the game, the computer and the plugin are using, as it happens.</summary>
internal sealed partial class MainWindow
{
    private static readonly TimeSpan PerfShown = TimeSpan.FromMinutes(2);

    internal void OpenPerformance()
    {
        IsOpen = true;
        Open(Panel.Performance);
    }

    private static string JobName(Job job) => job switch
    {
        Job.Window => T("Drawing the window", "Dibujar la ventana"),
        Job.Tick => T("Following your changes", "Seguir tus cambios"),
        Job.Draft => T("Painting for the window", "Pintar para la ventana"),
        Job.Final => T("Painting at full size", "Pintar a tamaño completo"),
        Job.Preview => T("Writing the live preview", "Escribir la vista previa"),
        Job.View3D => T("3D view", "Vista 3D"),
        Job.Upload => T("Sending pictures to the graphics card", "Enviar imágenes a la tarjeta gráfica"),
        Job.Text => T("Drawing texts", "Dibujar textos"),
        Job.Strokes => T("Brush strokes", "Trazos del pincel"),
        Job.Save => T("Saving layers to disk", "Guardar capas en el disco"),
        _ => T("Reading your body", "Leer tu cuerpo"),
    };

    private static (string What, string Try) Explain(PerfTrouble trouble) => trouble switch
    {
        PerfTrouble.VideoMemory => (T("The graphics card's memory is full", "La memoria de la tarjeta gráfica está llena"),
                                    T("The game has to move textures in and out all the time. Make the live preview smaller, or turn it off while you work.",
                                      "El juego tiene que meter y sacar texturas todo el rato. Haz más pequeña la vista previa, o apágala mientras trabajas.")),
        PerfTrouble.Memory => (T("The computer is running out of memory", "El ordenador se está quedando sin memoria"),
                               T("Windows uses the disk instead, and everything gets slow. Close other programs, or choose smaller textures in the settings.",
                                 "Windows usa el disco en su lugar y todo va lento. Cierra otros programas o elige texturas más pequeñas en los ajustes.")),
        PerfTrouble.Window => (T("This window is slowing the game down", "Esta ventana está ralentizando el juego"),
                               T("Send the report: it says which part. Meanwhile, close the panels you aren't using.", "Envía el informe: dice qué parte es. Mientras tanto, cierra los paneles que no uses.")),
        PerfTrouble.Gpu => (T("The graphics card can't do more", "La tarjeta gráfica no da más de sí"),
                            T("It may be the game itself: compare with Body Studio closed.", "Puede ser el propio juego: compara con Body Studio cerrado.")),
        PerfTrouble.Cpu => (T("The processor can't do more", "El procesador no da más de sí"),
                            T("Look below at what the plugin is doing, and at the game's part next to everything's.", "Mira abajo qué está haciendo el plugin, y la parte del juego junto a la de todo.")),
        _ => (T("Memory clean-ups are stopping the game", "Las limpiezas de memoria están parando el juego"),
              T("Send the report: it says when.", "Envía el informe: dice cuándo.")),
    };

    private void DrawPerformance()
    {
        var monitor = Ws.Monitor;
        monitor.Watch();
        var all = monitor.Last(PerfShown);
        if (all.Count == 0)
        {
            Ui.Status(T("Measuring…", "Midiendo…"), StatusKind.Busy);
            return;
        }
        var now = all[^1];
        var found = PerfVerdict.Of(all.TakeLast(5).ToList());
        if (found.Count == 0)
            Ui.Status(T("Nothing is at its limit now.", "Ahora mismo nada está al límite."), StatusKind.Success);
        foreach (var trouble in found.Take(2))
        {
            var (what, advice) = Explain(trouble);
            Ui.Callout(FontAwesomeIcon.ExclamationTriangle, Ui.Warning, what, advice);
        }

        Ui.Section(T("Game and computer", "Juego y ordenador"), FontAwesomeIcon.TachometerAlt, true);
        Graph(T("Frames per second", "Fotogramas por segundo"), $"{now.Fps:F0}", TF("longest frame {0} ms", "el más largo {0} ms", $"{now.Worst:F0}"), all, s => s.Fps, null, Ui.Accent, null);
        Graph(T("Processor", "Procesador"), Percent(now.CpuGame), TF("everything {0}", "todo {0}", Percent(now.CpuAll)), all, s => s.CpuGame, s => s.CpuAll, Ui.Ink, 100);
        Graph(T("Graphics card", "Tarjeta gráfica"), Percent(now.GpuGame), TF("everything {0}", "todo {0}", Percent(now.GpuAll)), all, s => s.GpuGame, s => s.GpuAll, Ui.Relief, 100, monitor.Card);
        Graph(T("Graphics memory", "Memoria gráfica"), Amount(now.Vram), TF("of {0}", "de {0}", Amount(now.VramBudget)), all, s => s.Vram, null, Ui.Shine, now.VramBudget);
        Graph(T("Memory", "Memoria"), Amount(now.Ram), TF("free in the computer {0}", "libre en el ordenador {0}", Amount(now.RamFree)), all, s => s.Ram, null, Ui.Success, now.RamTotal);

        Ui.Section("Body Studio", FontAwesomeIcon.PaintBrush);
        Pair(T("Of each frame", "De cada fotograma"), $"{now.PerFrame:F2} ms",
             T("What the game waits for the plugin in each frame. At 60 frames per second each one has 16.7 ms.", "Lo que el juego espera al plugin en cada fotograma. A 60 por segundo, cada uno tiene 16,7 ms."));
        Pair(T("Memory of all plugins", "Memoria de todos los plugins"), $"{Amount(now.Net)} / {Amount(now.NetKept)}",
             T("In use, and taken from the computer. All of Dalamud's plugins share it.", "En uso, y tomada del ordenador. La comparten todos los plugins de Dalamud."));
        Pair(T("Of it, Body Studio's pictures", "De ella, imágenes de Body Studio"), Amount(now.Ours),
             TF("Layers {0}, painting {1}, your body {2} and undo history {3}. The rest is other plugins, and what .NET hasn't cleaned up yet.",
                "Capas {0}, pintado {1}, tu cuerpo {2} e historial de deshacer {3}. El resto es de otros plugins, y lo que .NET aún no ha limpiado.",
                Amount(now.Pictures.Layers), Amount(now.Pictures.Painting), Amount(now.Pictures.Body), Amount(now.History)));
        Pair(T("Undo history", "Historial de deshacer"), Amount(now.History), null);
        Pair(T("Written to disk", "Escrito en el disco"), Amount(now.Written), TF("Since the game was started. Of it, {0} is the live preview's, whose files are deleted at the next change.",
             "Desde que se abrió el juego. De ello, {0} es de la vista previa, cuyos archivos se borran con el siguiente cambio.", Amount(Perf.BriefBytes)));
        Pair(T("Times your character was redrawn", "Veces que se redibujó tu personaje"), now.Redraws.ToString(),
             T("Each change of the live preview makes the game load your character again.", "Cada cambio de la vista previa hace que el juego vuelva a cargar tu personaje."));
        if (monitor.First is { } first && now.Utc - first.Utc > TimeSpan.FromMinutes(2))
            Pair(TF("Memory since {0}", "Memoria desde las {0}", first.Utc.ToLocalTime().ToString("HH:mm")), (now.Ram >= first.Ram ? "+" : "−") + Amount(Math.Abs(now.Ram - first.Ram)), null);

        Ui.Section(T("What the plugin is doing", "Qué está haciendo el plugin"), FontAwesomeIcon.Cogs, false, T("% of the last 10 seconds", "% de los últimos 10 segundos"));
        var recent = monitor.Last(TimeSpan.FromSeconds(10));
        var any = false;
        foreach (var (job, share) in Perf.Jobs.Select(j => (Job: j, Share: recent.Count == 0 ? 0 : recent.Average(s => s.Busy[(int)j]))).Where(j => j.Share >= 0.5).OrderByDescending(j => j.Share))
        {
            any = true;
            Pair(JobName(job), $"{share:F0}%", null);
        }
        if (!any)
            ImGui.TextColored(Muted, T("Nothing", "Nada"));

        var stalls = monitor.Stalls;
        if (stalls.Count > 0)
        {
            var last = stalls[^1];
            Ui.Hint(TF("{0} stall(s) so far. The last, at {1}, took {2} ms, {3} of them the plugin's.", "{0} parón(es) hasta ahora. El último, a las {1}, duró {2} ms, {3} de ellos del plugin.",
                       stalls.Count, last.Utc.ToLocalTime().ToString("HH:mm:ss"), $"{last.Took:F0}", $"{last.Ours:F0}"));
        }
        ImGui.Dummy(Ui.S(0, 2));
        if (Ui.Button(FontAwesomeIcon.Clipboard, T("Copy the report for problems", "Copiar el informe para problemas"), true,
                      T("It has all of this, minute by minute since the window was opened. Copy it when the game is already slow.",
                        "Lleva todo esto, minuto a minuto desde que se abrió la ventana. Cópialo cuando el juego ya vaya lento.")))
            CopyReport(plugin);
    }

    private static string Percent(double? value) => value is { } v ? $"{v:F0}%" : "—";

    private static string Amount(long? bytes) => bytes is not { } b ? "—" : b >= 1L << 30 ? $"{b / (double)(1L << 30):F1} GB" : $"{b >> 20} MB";

    private static void Pair(string name, string value, string? tip)
    {
        ImGui.TextColored(Muted, name);
        if (tip != null)
            Tooltip(tip);
        ImGui.SameLine(MathF.Max(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(value).X, ImGui.CalcTextSize(name).X + S(12)));
        ImGui.TextUnformatted(value);
        if (tip != null)
            Tooltip(tip);
    }

    /// <summary>A number with its last two minutes; <paramref name="back"/> is drawn behind, dimmer.</summary>
    private static void Graph(string name, string value, string more, IReadOnlyList<PerfSample> all, Func<PerfSample, double?> front, Func<PerfSample, double?>? back, Vector4 colour, double? top, string? tip = null)
    {
        var from = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var (text, row) = (width * 0.5f, ImGui.GetTextLineHeight() * 2 + S(4));
        var dl = ImGui.GetWindowDrawList();
        dl.AddText(from, ImGui.GetColorU32(Muted), Fit(name, text - S(6)));
        dl.AddText(from + new Vector2(0, ImGui.GetTextLineHeight() + S(1)), ImGui.GetColorU32(ImGuiCol.Text), value);
        var used = ImGui.CalcTextSize(value).X + S(8);
        dl.AddText(from + new Vector2(used, ImGui.GetTextLineHeight() + S(1)), ImGui.GetColorU32(Muted), Fit(more, text - used - S(6)));
        Vector2 a = from + new Vector2(text, 0), b = from + new Vector2(width, row);
        dl.AddRectFilled(a, b, ImGui.GetColorU32(ImGuiCol.FrameBg), S(4));
        var most = top ?? Math.Max(1, all.Max(s => front(s) ?? 0) * 1.15);
        var end = all[^1].Utc;
        if (back != null)
            Line(back, colour with { W = 0.4f });
        Line(front, colour);
        ImGui.Dummy(new Vector2(width, row));
        if (tip != null)
            Tooltip(tip);

        void Line(Func<PerfSample, double?> of, Vector4 with)
        {
            var points = all.Where(s => of(s) != null).Select(s => new Vector2(
                b.X - S(2) - (float)((end - s.Utc) / PerfShown) * (b.X - a.X - S(4)),
                b.Y - S(2) - (float)Math.Clamp(of(s)!.Value / most, 0, 1) * (b.Y - a.Y - S(4)))).ToArray();
            if (points.Length > 1)
                dl.AddPolyline(ref points[0], points.Length, ImGui.GetColorU32(with), ImDrawFlags.None, S(1.5f));
        }
    }
}
