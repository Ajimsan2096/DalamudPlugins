using System.Collections.Generic;
using System.Linq;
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
    /// <summary>Changes every time the ignored list changes, so windows know when to refilter.</summary>
    public int IgnoreVersion { get; private set; }

    public void Ignore(string key, bool ignore)
    {
        if (ignore)
            Configuration.Ignored.Add(key);
        else
            Configuration.Ignored.Remove(key);
        IgnoreVersion++;
        SaveConfig();
        Scanner.Request(200);
    }

    public void ClearIgnored()
    {
        Configuration.Ignored.Clear();
        IgnoreVersion++;
        SaveConfig();
        Scanner.Request(200);
    }
}
