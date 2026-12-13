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
        var label = T("Wear it automatically", "Ponérmelo automáticamente");
        var id = d.Id.ToString();

        // A set that already has this design (one set per look): turning it on is enough, Glamourer stays open.
        var own = sets.Where(s => s.Rows.Any(r => string.Equals(r.Design, id, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => s.Enabled).ThenBy(s => s.Rows.Count).FirstOrDefault();
        if (own != null)
        {
            if (own.Enabled)
            {
                using (ImRaii.Disabled())
                    ImGui.MenuItem(label, string.Empty, true);
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    Tooltip(TF("Already automatic: your automation set “{0}” is on and puts it on when you log in.",
                               "Ya es automático: tu set de automatización “{0}” está activado y te lo pone al entrar.", own.Name));
                return;
            }
            using (ImRaii.Disabled(busy))
                if (ImGui.MenuItem(label))
                    TurnOnSet(d, own, sets.FirstOrDefault(s => s.Enabled));
            if (ImGui.IsItemHovered())
            {
                var on = sets.FirstOrDefault(s => s.Enabled);
                Tooltip(TF("Turns on your automation set “{0}”, which has this design, so you get it when you log in. Its folder's collection stays as your character's.",
                           "Activa tu set de automatización “{0}”, que tiene este diseño, para que te lo pongas al entrar. La colección de su carpeta se queda como la de tu personaje.", own.Name)
                        + (on != null ? TF(" Glamourer turns off “{0}”.", " Glamourer desactiva “{0}”.", on.Name) : string.Empty));
            }
            return;
        }

        // No set has it: change the design of the enabled set (Glamourer closes a moment to change its file).
        var enabled = sets.FirstOrDefault(s => s.Enabled);
        if (enabled == null || enabled.Rows.Count == 0)
        {
            using (ImRaii.Disabled())
                ImGui.MenuItem(label);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                Tooltip(sets.Count == 0
                    ? T("Your character has no Glamourer automation set with a design. Create one in Glamourer › Automation (choose any design), then use this.",
                        "Tu personaje no tiene un set de automatización de Glamourer con un diseño. Crea uno en Glamourer › Automatización (elige cualquier diseño) y usa esto después.")
                    : T("None of your character's automation sets is on, and none has this design. Turn one on in Glamourer › Automation, or create a set with this design.",
                        "Ninguno de los sets de automatización de tu personaje está activado y ninguno tiene este diseño. Activa uno en Glamourer › Automatización, o crea un set con este diseño."));
            return;
        }
        if (enabled.Rows.Count == 1)
        {
            using (ImRaii.Disabled(busy))
                if (ImGui.MenuItem(label))
                    MakeAutomatic(d, enabled, enabled.Rows[0]);
            if (ImGui.IsItemHovered())
                Tooltip(AutomaticTooltip(enabled, enabled.Rows[0]));
            return;
        }
        using (ImRaii.Disabled(busy))
        {
            if (!ImGui.BeginMenu(label))
                return;
            ImGui.TextColored(Muted, enabled.Name);
            foreach (var row in enabled.Rows)
            {
                if (ImGui.MenuItem($"#{row.Index + 1}  {RowDesignName(row)}##{enabled.SetIndex}-{row.Index}"))
                    MakeAutomatic(d, enabled, row);
                if (ImGui.IsItemHovered())
                    Tooltip(AutomaticTooltip(enabled, row));
            }
            ImGui.EndMenu();
        }
    }

    /// <summary>Turns on the automation set that has the design (Glamourer's command; it turns off the one that was on).</summary>
    private void TurnOnSet(DesignEntry d, AutomationTarget set, AutomationTarget? wasOn)
    {
        bool ok;
        try
        {
            ok = Plugin.CommandManager.ProcessCommand($"/glamour automation enable {set.SetIndex + 1}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Mod Curator could not turn on an automation set");
            ok = false;
        }
        if (!ok)
        {
            SetStatus(T("Glamourer did not take the command: is it loaded?", "Glamourer no aceptó el comando: ¿está cargado?"), true);
            return;
        }
        automationTargets = null;
        var wear = plugin.Wardrobe.Wear(d.Id);
        plugin.Wardrobe.KeepCollection();
        // Until an analysis reads Glamourer's file again, the Automation section shows the new state.
        automationWanted[AutomationKey(new AutomationSet { Name = set.Name }, set.SetIndex + 1)] = (true, DateTime.UtcNow.AddSeconds(60), DateTime.UtcNow.AddSeconds(8));
        if (wasOn != null)
            automationWanted[AutomationKey(new AutomationSet { Name = wasOn.Name }, wasOn.SetIndex + 1)] = (false, DateTime.UtcNow.AddSeconds(60), DateTime.UtcNow.AddSeconds(8));
        plugin.Scanner.Request(4000);
        SetStatus(TF("“{0}” is now your automation: you get it when you log in.", "“{0}” es ahora tu automatización: te lo pones al entrar.", d.Name)
                  + (wear != null ? " " + wear : plugin.Wardrobe.CollectionNote), wear != null);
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
