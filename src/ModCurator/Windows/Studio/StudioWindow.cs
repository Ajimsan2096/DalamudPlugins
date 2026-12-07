using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using ModCurator.Data;
using static ModCurator.Text;

namespace ModCurator.Windows;

/// <summary>
/// EXPERIMENTAL studio: dresses the game's fitting room with a design (gear, dyes and mods), shows it live and saves
/// it as the card's picture. Shows every step, so it can be copied and reported.
/// </summary>
public sealed class StudioWindow : Window
{
    private readonly Plugin plugin;

    public StudioWindow(Plugin plugin) : base("Mod Curator · Studio (experimental)###ModCuratorStudio")
    {
        this.plugin = plugin;
        Size = new Vector2(720, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private static float S(float px) => px * ImGuiHelpers.GlobalScale;

    /// <summary>Opens the window and starts with this design.</summary>
    public void Start(DesignEntry design, bool save)
    {
        IsOpen = true;
        plugin.Studio.Run(design, save);
    }

    public override void OnClose() => plugin.Studio.Close();

    public override void Draw()
    {
        var studio = plugin.Studio;
        var muted = ImGui.GetStyle().Colors[(int)ImGuiCol.Text] with { W = 0.68f };
        ImGui.TextColored(new Vector4(1f, 0.72f, 0.35f, 1f),
            T("Prototype: dresses the game's fitting room like “Wear this” would dress you (your Glamourer state with the design on top: appearance, gear, dyes, hat and ears, and the design's mods), without touching you. Glamourer's advanced colours are not reproduced yet.",
              "Prototipo: viste el probador del juego como te vestiría “Ponérmelo” (tu estado de Glamourer con el diseño encima: apariencia, ropa, tintes, sombrero y orejas, y los mods del diseño), sin tocarte a ti. Los colores avanzados de Glamourer aún no se reproducen."));
        ImGui.TextUnformatted(studio.Design != null ? TF("Design: {0}", "Diseño: {0}", studio.Design.Name) : T("No design yet: use “Studio picture” in a card's right-click menu.", "Aún no hay diseño: usa “Foto de estudio” en el menú del clic derecho de una tarjeta."));

        using (ImRaii.Disabled(studio.Busy || studio.Design == null))
        {
            if (ImGui.Button(T("Dress again", "Vestir de nuevo")))
                studio.Run(studio.Design!, false);
            ImGui.SameLine();
            if (ImGui.Button(T("Dress and save as its picture", "Vestir y guardar como su foto")))
                studio.Run(studio.Design!, true);
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(studio.Busy || studio.Design == null))
            if (ImGui.Button(T("Test: Glamourer on the fitting room", "Prueba: Glamourer en el probador")))
                studio.TryGlamourer();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(T("Diagnosis: asks Glamourer to apply the design to the fitting room directly (advanced colours included). If it changes you too, your look is put back. Copy the log afterwards.",
                               "Diagnóstico: pide a Glamourer que aplique el diseño directamente al probador (colores avanzados incluidos). Si te cambia a ti también, se te devuelve tu aspecto. Copia el registro después."));
        ImGui.SameLine();
        if (ImGui.Button(T("Close studio", "Cerrar estudio")))
        {
            studio.Close();
            IsOpen = false;
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Copy log", "Copiar registro")))
            ImGui.SetClipboardText($"Mod Curator {plugin.Version} studio\n" + string.Join("\n", studio.Log));
        if (studio.Busy)
        {
            ImGui.SameLine();
            ImGui.TextColored(muted, TF("Working: {0}…", "Trabajando: {0}…", studio.StageName));
        }

        ImGui.Separator();
        using var table = ImRaii.Table("##studio", 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV);
        if (!table)
            return;
        ImGui.TableSetupColumn("##view", ImGuiTableColumnFlags.WidthFixed, S(260));
        ImGui.TableSetupColumn("##log", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        if (Studio.Live() is var (id, size) && size.X > 0 && size.Y > 0)
        {
            var w = ImGui.GetContentRegionAvail().X;
            ImGui.Image(id, new Vector2(w, w * size.Y / size.X));
            ImGui.TextColored(muted, $"{size.X:0}×{size.Y:0}");
        }
        else
        {
            ImGui.TextColored(muted, T("The fitting room is closed.", "El probador está cerrado."));
        }
        if (studio.Design != null && plugin.Thumbnails.Get(studio.Design.Id) is { } pic)
        {
            ImGui.Spacing();
            ImGui.TextColored(muted, T("Card picture:", "Foto de la tarjeta:"));
            ImGui.Image(pic.Handle, new Vector2(S(120), S(160)));
        }
        ImGui.TableNextColumn();
        using var log = ImRaii.Child("##studiolog", ImGui.GetContentRegionAvail(), false);
        if (!log)
            return;
        foreach (var line in studio.Log.ToList())
            ImGui.TextWrapped(line);
        if (studio.Busy)
            ImGui.SetScrollHereY(1f);
    }
}
