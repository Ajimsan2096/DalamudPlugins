using System;
using System.Collections.Generic;
using SkinStudio.Ipc;

namespace SkinStudio.Services;

/// <summary>Turns mods off while the body is read, and back as they were. Used from the game's thread.</summary>
internal sealed class ModsAside
{
    private readonly IModSwitch mods;
    private readonly object gate = new();
    private readonly List<(Guid Collection, string Folder)> off = new();
    private bool closed;

    public ModsAside(IModSwitch mods) => this.mods = mods;

    public void Take(Guid collection, IEnumerable<(string Folder, bool Temporary)> folders)
    {
        Return();
        if (closed)
            return;
        foreach (var (folder, temporary) in folders)
        {
            // Another plugin's setting could not be put back as it was: the reading says so instead.
            if (temporary)
            {
                DiagLog.Warning($"Body Studio: '{folder}' has temporary settings of another plugin and is left on");
                continue;
            }
            try
            {
                var ec = mods.TurnOff(collection, folder);
                if (ec != 0)
                {
                    DiagLog.Warning($"Body Studio: Penumbra did not turn '{folder}' off for the reading, error {ec}");
                    continue;
                }
                lock (gate)
                    off.Add((collection, folder));
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, $"Body Studio: could not turn '{folder}' off for the reading");
            }
        }
    }

    /// <summary>For when the plugin is unloaded: a reading that is still going turns nothing off any more.</summary>
    public void Close()
    {
        closed = true;
        Return();
    }

    public void Return()
    {
        List<(Guid Collection, string Folder)> back;
        lock (gate)
        {
            back = new(off);
            off.Clear();
        }
        foreach (var (collection, folder) in back)
        {
            try
            {
                mods.TurnBack(collection, folder);
            }
            catch (Exception ex)
            {
                DiagLog.Warning(ex, $"Body Studio: could not turn '{folder}' back on after the reading");
            }
        }
    }
}
