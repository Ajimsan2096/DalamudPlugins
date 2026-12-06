using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ModCurator.Analysis;
using ModCurator.Fixes;
using ModCurator.Ipc;
using ModCurator.Windows;
using static ModCurator.Text;

namespace ModCurator;

public sealed partial class Plugin
{
    // ------------------------------------------------------------------ live feedback

    private void OnScanCompleted(Report report, IReadOnlyList<string> added)
    {
        UpdateDtr(report);
        Hair.CheckPending(report);
        if (!Configuration.NotifyNewMods || added.Count == 0)
            return;
        foreach (var dir in added.Distinct(StringComparer.OrdinalIgnoreCase).Take(5))
        {
            var items = report.Findings.Where(f => f.Mod?.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase) == true
                                                   && f.Severity >= Severity.Suggestion && !Configuration.Ignored.Contains(f.Key)).ToList();
            if (items.Count == 0)
                continue;
            var mod = items[0].Mod!;
            var lines = items.Select(f => "• " + Rules.Describe(f.Rule).Title + (f.MoveTo != null && f.Rule == "mod.root" ? $" → {f.MoveTo}" : string.Empty));
            var n = Notifications.AddNotification(new Notification
            {
                Title = TF("New mod: {0}", "Mod nuevo: {0}", mod.Name),
                Content = string.Join("\n", lines) + "\n" + T("Click to review it in Mod Curator.", "Haz clic para revisarlo en Mod Curator."),
                Type = items.Any(f => f.Severity >= Severity.Warning) ? NotificationType.Warning : NotificationType.Info,
                InitialDuration = TimeSpan.FromSeconds(12),
            });
            n.Click += _ => mainWindow.ShowMod(dir);
        }
    }

    public void UpdateDtr(Report? report = null)
    {
        report ??= Scanner.Latest;
        if (!Configuration.ShowDtr || report == null)
        {
            dtr?.Remove();
            dtr = null;
            return;
        }
        var open = report.Findings.Where(f => !Configuration.Ignored.Contains(f.Key)).ToList();
        var problems = open.Count(f => f.Severity >= Severity.Warning);
        var score = report.Scores.Count > 0 ? (int)report.Scores.Values.Average() : 100;
        dtr ??= DtrBar.Get("Mod Curator");
        dtr.Text = new SeStringBuilder().AddText(problems > 0 ? $"Curator {score}% · {problems}" : $"Curator {score}%").Build();
        dtr.Tooltip = new SeStringBuilder().AddText(TF("Mod Curator: tidiness {0}%, {1} warnings/problems, {2} suggestions. Click to open.",
                                                       "Mod Curator: orden {0}%, {1} avisos/problemas, {2} sugerencias. Clic para abrir.",
                                                       score, problems, open.Count(f => f.Severity == Severity.Suggestion))).Build();
        dtr.OnClick = _ => mainWindow.Toggle();
        dtr.Shown = true;
    }
}
