using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

public sealed partial class MainWindow
{
    private const int MaxFindingsPerGroup = 300;

    private readonly HashSet<string> selected = new(StringComparer.OrdinalIgnoreCase);
    private string modFilter = string.Empty;
    /// <summary>Only the mods directly in this folder (from Folders › show its mods), or null.</summary>
    private string? modFolder;
    private bool onlyMisplaced;
    private bool hideArchived = true;
    private string designFilter = string.Empty;

    // Filtered lists are rebuilt only when the report or a filter changes, never every frame.
    private Report? issuesReport;
    private string issuesKey = string.Empty;
    private List<(string Rule, Severity Max, List<Finding> Items)> issuesCache = new();
    private Report? modsReport;
    private string modsKey = string.Empty;
    private List<ModEntry> modsCache = new();
    private List<ModEntry>? modsSorted;
    /// <summary>Mods switched on or off from the table since the last analysis (shown at once, before it refreshes).</summary>
    private readonly Dictionary<string, bool> modToggles = new(StringComparer.OrdinalIgnoreCase);
    private Report? designsReport;
    private string designsKey = string.Empty;
    private List<DesignEntry> designsCache = new();
    private Dictionary<Guid, int> designIssues = new();

    private static string KindsOf(ModEntry m) =>
        TF("Changes: {0}", "Cambia: {0}", GamePaths.Describe(m.Files));

    private static string FolderOf(string path) => path.LastIndexOf('/') is var i and > 0 ? path[..i] : path;

    private static bool Match(string filter, params string?[] fields) =>
        filter.Length == 0 || fields.Any(f => f != null && f.Contains(filter, StringComparison.OrdinalIgnoreCase));

    /// <summary>Draws only the rows that are on screen (all rows must be one line high).</summary>
    private static void Clipped(int count, Action<int> row)
    {
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(count);
        while (clipper.Step())
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                row(i);
        clipper.End();
        clipper.Destroy();
    }

    private void Move(IReadOnlyCollection<(ModEntry Mod, string To)> moves, ChangeKind kind = ChangeKind.Move)
    {
        if (!plugin.StartMoves(moves, kind))
            SetStatus(T("Wait until the current moves finish.", "Espera a que terminen los movimientos en curso."), true);
    }
}
