using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace DalamudPlugins.Shared.Changelog;

/// <summary>
/// What's new: after an update, the changes of every version since the one last seen, in one window, newest first.
/// The same window for every plugin of this repository: each embeds its own <c>Changelog.json</c> and saves the last
/// version shown in its configuration. Its few texts are here in the five languages the plugins use.
/// </summary>
public sealed class ChangelogWindow : Window
{
    /// <summary>How many versions the window shows when opened by hand.</summary>
    private const int RecentVersions = 5;

    private readonly string pluginName;
    private readonly Func<string> language;
    private readonly Action? openMain;
    private readonly Func<Vector4> accentNow;
    private readonly List<Changelog.Entry> all;
    private List<Changelog.Entry> shown = new();
    private bool afterUpdate;

    /// <param name="pluginName">The plugin's name, as shown to people.</param>
    /// <param name="assembly">The plugin's assembly: its version, and where the changelog is embedded.</param>
    /// <param name="resource">The embedded changelog's name ("Plugin.Changelog.json").</param>
    /// <param name="language">The interface language now ("en", "es", "de", "fr", "ja").</param>
    /// <param name="openMain">Opens the plugin's main window (a button), or null for none.</param>
    /// <param name="accent">The plugin's accent colour now.</param>
    public ChangelogWindow(string pluginName, Assembly assembly, string resource, Func<string> language, Action? openMain, Func<Vector4> accent)
        : base(pluginName + "###" + pluginName.Replace(" ", string.Empty) + "Changelog", ImGuiWindowFlags.NoCollapse)
    {
        this.pluginName = pluginName;
        this.language = language;
        this.openMain = openMain;
        accentNow = accent;
        CurrentVersion = VersionOf(assembly);
        all = Load(assembly, resource);
        Size = new Vector2(560, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 260), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
    }

    /// <summary>The plugin's version (major.minor.patch).</summary>
    public string CurrentVersion { get; }

    /// <summary>
    /// At start: shows the changes since the version last seen, if the plugin was updated (several skipped updates
    /// are shown together), and returns the version to save so they are shown once (null: nothing to save).
    /// </summary>
    /// <param name="saved">The version last shown, as saved (empty: never).</param>
    /// <param name="usedBefore">The plugin had a saved configuration (it was used before).</param>
    /// <param name="before">The plugin's last version without a changelog: someone who used it then sees what came after.</param>
    public string? ShowIfUpdated(string saved, bool usedBefore, string before)
    {
        var last = Changelog.LastSeen(saved, usedBefore, before);
        if (last != null)
        {
            var news = Changelog.Since(all, last, CurrentVersion);
            if (news.Count > 0)
            {
                shown = news;
                afterUpdate = true;
                IsOpen = true;
            }
        }
        return saved == CurrentVersion ? null : CurrentVersion;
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
        var lang = language();
        var accent = accentNow();
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextColored(accent, FontAwesomeIcon.Gift.ToIconString());
        ImGui.SameLine();
        ImGui.TextColored(accent, afterUpdate ? string.Format(Label("updated", lang), pluginName, CurrentVersion) : string.Format(Label("whatsNew", lang), pluginName));
        if (afterUpdate && shown.Count > 1)
            using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
                ImGui.TextWrapped(string.Format(Label("skipped", lang), shown.Count));

        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;
        using (var child = ImRaii.Child("##changes", new Vector2(0, -footer), false))
        {
            if (child)
            {
                if (shown.Count == 0)
                    ImGui.TextDisabled(Label("none", lang));
                foreach (var entry in shown)
                {
                    ImGui.Dummy(new Vector2(0, 4 * ImGuiHelpers.GlobalScale));
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                        ImGui.TextColored(accent, FontAwesomeIcon.Tag.ToIconString());
                    ImGui.SameLine();
                    ImGui.TextColored(accent, entry.Version);
                    if (entry.Date.Length > 0)
                    {
                        ImGui.SameLine();
                        ImGui.TextDisabled("· " + entry.Date);
                    }
                    ImGui.Separator();
                    foreach (var change in entry.In(lang))
                    {
                        ImGui.Bullet();
                        ImGui.SameLine();
                        ImGui.TextWrapped(change);
                    }
                }
            }
        }
        ImGui.Separator();
        using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(accent, 0.55f)).Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(accent, 0.75f)))
            if (ImGui.Button(Label("ok", lang)))
                IsOpen = false;
        if (openMain != null)
        {
            ImGui.SameLine();
            if (ImGui.Button(string.Format(Label("open", lang), pluginName)))
            {
                IsOpen = false;
                openMain();
            }
        }
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Labels = new()
    {
        ["updated"] = new()
        {
            ["en"] = "{0} was updated to {1}", ["es"] = "{0} se ha actualizado a la {1}", ["de"] = "{0} wurde auf {1} aktualisiert",
            ["fr"] = "{0} a été mis à jour en {1}", ["ja"] = "{0} を {1} に更新しました",
        },
        ["whatsNew"] = new()
        {
            ["en"] = "What's new in {0}", ["es"] = "Novedades de {0}", ["de"] = "Neu in {0}", ["fr"] = "Nouveautés de {0}", ["ja"] = "{0} の新機能",
        },
        ["skipped"] = new()
        {
            ["en"] = "Everything that changed since you last used it ({0} updates):",
            ["es"] = "Todo lo que ha cambiado desde la última vez que lo usaste ({0} actualizaciones):",
            ["de"] = "Alles, was sich seit deiner letzten Nutzung geändert hat ({0} Updates):",
            ["fr"] = "Tout ce qui a changé depuis votre dernière utilisation ({0} mises à jour) :",
            ["ja"] = "前回の使用以降の変更点（{0}回分のアップデート）：",
        },
        ["none"] = new()
        {
            ["en"] = "No changes to show.", ["es"] = "No hay cambios que mostrar.", ["de"] = "Keine Änderungen anzuzeigen.",
            ["fr"] = "Aucun changement à afficher.", ["ja"] = "表示する変更点はありません。",
        },
        ["ok"] = new() { ["en"] = "Got it", ["es"] = "Entendido", ["de"] = "Verstanden", ["fr"] = "Compris", ["ja"] = "了解" },
        ["open"] = new() { ["en"] = "Open {0}", ["es"] = "Abrir {0}", ["de"] = "{0} öffnen", ["fr"] = "Ouvrir {0}", ["ja"] = "{0} を開く" },
    };

    private static string Label(string key, string lang) =>
        Labels[key].TryGetValue(lang, out var text) ? text : Labels[key]["en"];

    private static string VersionOf(Assembly assembly)
    {
        var v = assembly.GetName().Version ?? new Version(0, 0, 0);
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    /// <summary>The embedded changelog (nothing if it can't be read: the window then has nothing to say).</summary>
    private static List<Changelog.Entry> Load(Assembly assembly, string resource)
    {
        try
        {
            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream == null)
                return new List<Changelog.Entry>();
            using var reader = new StreamReader(stream);
            return Changelog.Parse(reader.ReadToEnd());
        }
        catch
        {
            return new List<Changelog.Entry>();
        }
    }
}
