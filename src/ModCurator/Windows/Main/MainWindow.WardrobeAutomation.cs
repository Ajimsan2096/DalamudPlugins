using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Data;
using ModCurator.Fixes;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// “Wear it automatically”: a design becomes the one of your Glamourer automation set, so it is put on when you log
/// in (with the collection of its folder, which stays). Glamourer has no IPC for automation, so the bridge closes it a
/// moment to change automation.json.
/// </summary>
public sealed partial class MainWindow
{
    private List<AutomationTarget>? automationTargets;
    private DateTime automationTargetsRead;

    /// <summary>Your character's automation sets, read again at most every two seconds (the menu is drawn every frame).</summary>
    private List<AutomationTarget> MyAutomationSets()
    {
        if (automationTargets != null && (DateTime.UtcNow - automationTargetsRead).TotalSeconds < 2)
            return automationTargets;
        automationTargetsRead = DateTime.UtcNow;
        automationTargets = new List<AutomationTarget>();
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
            return automationTargets;
        var dir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.Parent?.FullName ?? string.Empty, "Glamourer");
        automationTargets = AutomationFile.SetsFor(dir, me.Name.TextValue, me.HomeWorld.RowId);
        return automationTargets;
    }

    private void DrawAutomationMenu(DesignEntry d)
    {
        var sets = MyAutomationSets();
        var busy = PicturesBusy || plugin.Designs.Busy;
        var rows = sets.SelectMany(s => s.Rows.Select(r => (Set: s, Row: r))).ToList();
        if (rows.Count == 0)
        {
            using (ImRaii.Disabled())
                ImGui.MenuItem(T("Wear it automatically", "Ponérmelo automáticamente"));
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                Tooltip(T("Your character has no Glamourer automation set with a design. Create one in Glamourer › Automation (choose any design), then use this.",
                          "Tu personaje no tiene un set de automatización de Glamourer con un diseño. Crea uno en Glamourer › Automatización (elige cualquier diseño) y usa esto después."));
            return;
        }
        if (rows.Count == 1)
        {
            using (ImRaii.Disabled(busy))
                if (ImGui.MenuItem(T("Wear it automatically", "Ponérmelo automáticamente")))
                    MakeAutomatic(d, rows[0].Set, rows[0].Row);
            if (ImGui.IsItemHovered())
                Tooltip(AutomaticTooltip(rows[0].Set, rows[0].Row));
            return;
        }
        using (ImRaii.Disabled(busy))
        {
            if (!ImGui.BeginMenu(T("Wear it automatically", "Ponérmelo automáticamente")))
                return;
            foreach (var set in sets)
            {
                ImGui.TextColored(Muted, set.Enabled ? set.Name : TF("{0} (disabled)", "{0} (desactivado)", set.Name));
                foreach (var row in set.Rows)
                {
                    if (ImGui.MenuItem($"#{row.Index + 1}  {RowDesignName(row)}##{set.SetIndex}-{row.Index}"))
                        MakeAutomatic(d, set, row);
                    if (ImGui.IsItemHovered())
                        Tooltip(AutomaticTooltip(set, row));
                }
            }
            ImGui.EndMenu();
        }
    }

    private string RowDesignName(AutomationRow row) =>
        Guid.TryParse(row.Design, out var id)
            ? plugin.Scanner.Latest?.Snapshot.Glamourer?.Designs.FirstOrDefault(x => x.Id == id)?.Name ?? T("(unknown design)", "(diseño desconocido)")
            : row.Design.Length == 0 ? T("(revert)", "(revertir)") : row.Design;

    private string AutomaticTooltip(AutomationTarget set, AutomationRow row) =>
        TF("Replaces “{0}” in the automation set “{1}” with this design, so it is put on when you log in. Its folder's collection stays as your character's. Glamourer closes for a moment; a copy of the automation is kept in glamourer-backups.",
           "Cambia “{0}” del set de automatización “{1}” por este diseño, para que te lo pongas al entrar. La colección de su carpeta se queda como la de tu personaje. Glamourer se cierra un momento; se guarda una copia de la automatización en glamourer-backups.",
           RowDesignName(row), set.Name)
        + (set.Enabled ? string.Empty : T(" This set is disabled: enable it in Automation.", " Este set está desactivado: actívalo en Automatización."));

    private void MakeAutomatic(DesignEntry d, AutomationTarget set, AutomationRow row)
    {
        // Put it on now, with its folder's collection, and keep that collection as your character's own.
        var wear = plugin.Wardrobe.Wear(d.Id);
        plugin.Wardrobe.KeepCollection();
        automationTargets = null;
        if (!plugin.Designs.StartAutomation(set.SetIndex, set.Name, row.Index, d.Id))
        {
            SetStatus(T("Glamourer is busy with another change: try again in a moment.", "Glamourer está ocupado con otro cambio: inténtalo en un momento."), true);
            return;
        }
        SetStatus((wear ?? string.Empty) + TF(" Setting “{0}” in your automation…", " Poniendo “{0}” en tu automatización…", d.Name), wear != null);
    }

    private void OnAutomationFinished(Guid design, string? error)
    {
        automationTargets = null;
        if (error != null)
        {
            SetStatus(TF("The automation did not change: {0}", "La automatización no cambió: {0}", error), true);
            return;
        }
        // Glamourer is back: put the design on again (closing Glamourer took its look off).
        var wear = plugin.Wardrobe.Wear(design);
        var name = plugin.Scanner.Latest?.Snapshot.Glamourer?.Designs.FirstOrDefault(x => x.Id == design)?.Name ?? string.Empty;
        SetStatus(TF("“{0}” is now your automation: you get it when you log in.", "“{0}” es ahora tu automatización: te lo pones al entrar.", name)
                  + (wear != null ? " " + wear : plugin.Wardrobe.CollectionNote), false);
    }
}
