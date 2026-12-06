using System;
using System.Collections.Generic;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Fixes;
using ModCurator.Ipc;
using ModCurator.Windows;
using static ModCurator.Text;

namespace ModCurator;

public sealed partial class Plugin
{
    /// <summary>Shows every change of an action in the preview window before anything happens.</summary>
    public void ShowPreview(PreviewRequest request) => previewWindow.Show(request);

    /// <summary>Last batch of mods disabled by Mod Curator (collection, dir, name), so it can be undone.</summary>
    private List<(Guid Collection, string Dir, string Name)> lastDisabled = new();
    public int LastDisabledCount => lastDisabled.Count;

    /// <summary>Disables mods in collections. Returns how many changed and the first error.</summary>
    public (int Done, string? Error) Disable(IReadOnlyList<(Guid Collection, string Dir, string Name)> items) => SetEnabled(items, false, true);

    public (int Done, string? Error) UndoDisable()
    {
        var items = lastDisabled;
        lastDisabled = new();
        return SetEnabled(items, true, false);
    }

    private (int Done, string? Error) SetEnabled(IReadOnlyList<(Guid Collection, string Dir, string Name)> items, bool enabled, bool remember)
    {
        var done = new List<(Guid, string, string)>();
        string? error = null;
        foreach (var (coll, dir, name) in items)
        {
            try
            {
                var ec = Penumbra.SetEnabled(coll, dir, name, enabled);
                if (ec is 0 or 1)
                    done.Add((coll, dir, name));
                else
                    error ??= TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", name, ec);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "TrySetMod failed");
                error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                break;
            }
        }
        if (remember)
            lastDisabled = done;
        Scanner.Request(300);
        return (done.Count, error);
    }
}
