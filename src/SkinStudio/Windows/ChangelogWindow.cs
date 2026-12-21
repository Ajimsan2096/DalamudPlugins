using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SkinStudio.Core;
using SkinStudio.Services;
using static SkinStudio.Text;

namespace SkinStudio.Windows;

/// <summary>
/// What's new: after an update, the changes of every version since the one last seen, in one window (newest first).
/// Also opened from Settings › Help and <c>/bodystudio changelog</c>.
/// </summary>
internal sealed class ChangelogWindow : Window
{
    /// <summary>How many versions the window shows when opened by hand.</summary>
    private const int RecentVersions = 5;

    private readonly Plugin plugin;
    private readonly List<Changelog.Entry> all;
    private List<Changelog.Entry> shown = new();
    private bool afterUpdate;

    public ChangelogWindow(Plugin plugin) : base("Body Studio###SkinStudioChangelog", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        all = Load();
        Size = new Vector2(560, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 260), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
    }

    /// <summary>The plugin's own version (major.minor.patch).</summary>
    public static string CurrentVersion
    {
        get
        {
            var v = typeof(Plugin).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    /// <summary>
    /// At start: shows the changes since the version last seen, if the plugin was updated (several updates at once
    /// are shown together), and remembers this version so they are shown once.
    /// </summary>
    public void ShowIfUpdated(bool usedBefore)
    {
        var cfg = plugin.Configuration;
        var current = CurrentVersion;
        var last = Changelog.LastSeen(cfg.LastChangelogVersion, usedBefore);
        if (cfg.LastChangelogVersion != current)
        {
            cfg.LastChangelogVersion = current;
            plugin.SaveConfig();
        }
        if (last == null)
            return;
        var news = Changelog.Since(all, last, current);
        if (news.Count == 0)
            return;
        shown = news;
        afterUpdate = true;
        IsOpen = true;
    }

    /// <summary>Opened by hand: the latest versions.</summary>
    public void ShowRecent()
    {
        shown = all.Take(RecentVersions).ToList();
        afterUpdate = false;
        IsOpen = true;
        BringToFront();
    }

    public override void Draw()
    {
        var language = Code(Language);
        Ui.Section(afterUpdate
                       ? TF("Body Studio was updated to {0}", "Body Studio se ha actualizado a la {0}", CurrentVersion)
                       : T("What's new in Body Studio", "Novedades de Body Studio"),
                   FontAwesomeIcon.Gift, true);
        if (afterUpdate && shown.Count > 1)
            Ui.Hint(TF("Everything that changed since you last used it ({0} updates):", "Todo lo que ha cambiado desde la última vez que lo usaste ({0} actualizaciones):", shown.Count));

        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;
        using (var child = ImRaii.Child("##changes", new Vector2(0, -footer), false))
        {
            if (child)
            {
                if (shown.Count == 0)
                    Ui.Hint(T("No changes to show.", "No hay cambios que mostrar."));
                foreach (var entry in shown)
                {
                    ImGui.Dummy(Ui.S(0, 4));
                    Ui.Icon(FontAwesomeIcon.Tag, Ui.Accent);
                    ImGui.SameLine();
                    ImGui.TextColored(Ui.Accent, entry.Version);
                    if (entry.Date.Length > 0)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Ui.Muted, "· " + entry.Date);
                    }
                    ImGui.Separator();
                    foreach (var change in entry.In(language))
                    {
                        ImGui.Bullet();
                        ImGui.SameLine();
                        ImGui.TextWrapped(change);
                    }
                }
            }
        }
        ImGui.Separator();
        if (Ui.Button(FontAwesomeIcon.Check, T("Got it", "Entendido"), true))
            IsOpen = false;
        ImGui.SameLine();
        if (Ui.Button(FontAwesomeIcon.PaintBrush, T("Open Body Studio", "Abrir Body Studio")))
        {
            IsOpen = false;
            plugin.OpenMain();
        }
    }

    /// <summary>The changelog embedded in the plugin (nothing if it can't be read: the window then has nothing to say).</summary>
    private static List<Changelog.Entry> Load()
    {
        try
        {
            using var stream = typeof(ChangelogWindow).Assembly.GetManifestResourceStream("SkinStudio.Changelog.json");
            if (stream == null)
                return new List<Changelog.Entry>();
            using var reader = new StreamReader(stream);
            return Changelog.Parse(reader.ReadToEnd());
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not read the changelog");
            return new List<Changelog.Entry>();
        }
    }
}
