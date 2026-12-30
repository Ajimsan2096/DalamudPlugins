using DalamudPlugins.Shared.Theme;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ModCurator.Analysis;
using ModCurator.Data;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>
/// Organize tab: proposes where every mod should go, shows the resulting folder tree before anything changes, and
/// lets the user accept, edit or reject each move.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class TreeNode
    {
        public string Path = string.Empty;
        public string Name = string.Empty;
        public int Now;
        public int After;
        public bool New;
        public bool Changes;
        /// <summary>Moves (indexes into the plan) whose target is this folder or a subfolder.</summary>
        public readonly List<int> Incoming = new();
        public readonly List<TreeNode> Children = new();
    }

    private OrganizePlan? plan;
    private Report? planReport;
    private string planKey = string.Empty;
    /// <summary>Moves the user unticked (by mod directory). Kept across re-analyses.</summary>
    private readonly HashSet<string> rejected = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Moves already shown once, so new clashing moves start unticked but the user's choice stays.</summary>
    private readonly HashSet<string> seenMoves = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Targets the user changed by hand (mod directory → folder).</summary>
    private readonly Dictionary<string, string> overrides = new(StringComparer.OrdinalIgnoreCase);
    private int selectionVersion;
    private int treeVersion = -1;
    private TreeNode treeRoot = new();
    private int rootAfter;
    private int newFolders;
    private List<string> emptied = new();
    private string? treeFilter;
    private string planFilter = string.Empty;
    private bool onlyChangedFolders = true;
    private List<(string Target, int Move)> planRows = new();
    private string planRowsKey = string.Empty;
    private string editTarget = string.Empty;
    private string? editDir;
    private bool openEdit;

    private string TargetOf(PlannedMove m) => overrides.TryGetValue(m.Mod.Dir, out var o) ? o : m.To;
    private bool Accepted(PlannedMove m) => !rejected.Contains(m.Mod.Dir);

    private void SetAccepted(PlannedMove m, bool on)
    {
        if (on)
            rejected.Remove(m.Mod.Dir);
        else
            rejected.Add(m.Mod.Dir);
        selectionVersion++;
    }

    private void DrawOrganize(Report? report)
    {
        if (report?.Snapshot.Penumbra is not { } p)
        {
            ImGui.TextWrapped(T("Penumbra is not loaded.", "Penumbra no está cargado."));
            return;
        }
        var cfg = plugin.Configuration;
        var full = ImGui.GetContentRegionAvail().X;

        // ---------------------------------------------------------------- options
        var scope = Math.Clamp(cfg.OrganizeScope, 0, 2);
        using (Card(full, PenumbraColor))
        {
            IconText(FontAwesomeIcon.SlidersH, PenumbraColor, T("What to organize", "Qué ordenar"));
            var scopes = new[]
            {
                T("Only mods in the root", "Solo los mods de la raíz"),
                T("Root + mods in a folder of another type", "Raíz + mods en una carpeta de otro tipo"),
                T("Everything, also mixed folders", "Todo, también carpetas mezcladas"),
            };
            ImGui.SetNextItemWidth(Math.Min(S(320), full - S(40)));
            if (ImGui.Combo("##scope", ref scope, scopes, scopes.Length))
            {
                cfg.OrganizeScope = scope;
                plugin.SaveConfig();
            }
            SameLineIfFits(CheckboxWidth(T("Use my folders", "Usar mis carpetas")), S(14));
            var mine = cfg.UseOwnFolders;
            if (ImGui.Checkbox(T("Use my folders", "Usar mis carpetas"), ref mine))
            {
                cfg.UseOwnFolders = mine;
                plugin.SaveConfig();
                plugin.Scanner.Request(200);
            }
            Tooltip(T("On: each type of content goes to the folder where you already keep most mods of that type (learnt from your folders); folders only get created for types you have no folder for. Off: the suggested layout from Settings.",
                      "Activado: cada tipo de contenido va a la carpeta donde ya guardas la mayoría de mods de ese tipo (aprendido de tus carpetas); solo se crean carpetas para los tipos que no tienen ninguna. Desactivado: la estructura sugerida de Ajustes."));
            SameLineIfFits(CheckboxWidth(T("Race subfolders", "Subcarpetas por raza")), S(14));
            var race = cfg.RaceSubfolders;
            if (ImGui.Checkbox(T("Race subfolders", "Subcarpetas por raza"), ref race))
            {
                cfg.RaceSubfolders = race;
                plugin.SaveConfig();
                plugin.Scanner.Request(200);
            }
            if (report.DesignPlan is { Moves.Count: > 0 } dplan)
            {
                if (Chip(TF("Glamourer: {0} designs could be organized too  ›", "Glamourer: también hay {0} diseños para ordenar  ›", dplan.Moves.Count),
                         GlamourerColor, FontAwesomeIcon.Tshirt, false, "designs"))
                    Go(Tab.Designs, OrganizeSub);
                Tooltip(T("Go to Designs", "Ir a Diseños"));
            }
        }
        ImGui.Spacing();

        var key = $"{scope}\n{cfg.UseOwnFolders}\n{cfg.RaceSubfolders}\n{plugin.IgnoreVersion}\n{Text.Language}";
        if (report != planReport || key != planKey)
        {
            planReport = report;
            planKey = key;
            // The analysis already planned the default scope with the same settings: reuse it.
            plan = scope == (int)OrganizeScope.Misplaced && report.Plan != null ? report.Plan : Organizer.Plan(p, cfg, (OrganizeScope)scope, cfg.UseOwnFolders);
            foreach (var m in plan.Moves)
                if (seenMoves.Add($"{m.Mod.Dir}\n{m.To}") && m.Clash)
                    rejected.Add(m.Mod.Dir);
            foreach (var dir in overrides.Keys.ToList())
                if (plan.Moves.All(m => !m.Mod.Dir.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                    overrides.Remove(dir);
            selectionVersion++;
            planRowsKey = string.Empty;
        }
        var pl = plan!;

        if (pl.Moves.Count == 0)
        {
            using (Card(full, Green))
            {
                IconText(FontAwesomeIcon.CheckCircle, Green, T("Everything is in place", "Todo está en su sitio"));
                ImGui.TextColored(Muted, T("Nothing to reorganise with these options: every mod with a clear type is in a folder for it.",
                                           "Nada que reordenar con estas opciones: todos los mods con un tipo claro están en una carpeta para él."));
                if (pl.Unclear.Count > 0)
                    ImGui.TextColored(Muted, TF("{0} mods have no clear type and stay where they are.", "{0} mods no tienen un tipo claro y se quedan donde están.", pl.Unclear.Count));
            }
            return;
        }

        if (treeVersion != selectionVersion)
            BuildTree(p, pl);

        // ---------------------------------------------------------------- numbers
        var accepted = pl.Moves.Count(Accepted);
        var rootNow = p.Mods.Count(m => m.Folder.Length == 0);
        var tiles = new (FontAwesomeIcon Icon, Vector4 Color, string Value, string Label)[]
        {
            (FontAwesomeIcon.ExchangeAlt, Blue, pl.Moves.Count.ToString(), T("moves proposed", "movimientos propuestos")),
            (FontAwesomeIcon.CheckCircle, Green, accepted.ToString(), T("accepted", "aceptados")),
            (FontAwesomeIcon.FolderPlus, Teal, newFolders.ToString(), T("new folders", "carpetas nuevas")),
            (FontAwesomeIcon.Inbox, rootAfter < rootNow ? Green : Muted, $"{rootNow} → {rootAfter}", T("mods in the root", "mods en la raíz")),
        };
        var tilesStart = ImGui.GetCursorScreenPos();
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var perRow = full < S(560) ? 2 : 4;
        var tileW = MathF.Floor((full - gap * (perRow - 1)) / perRow);
        for (var t = 0; t < tiles.Length; t++)
        {
            if (t % perRow != 0)
                ImGui.SameLine();
            using (Card(tileW, tiles[t].Color, false, "orgstats"))
            {
                Icon(tiles[t].Icon, tiles[t].Color);
                ImGui.SameLine(0, S(8));
                ImGui.TextColored(tiles[t].Color, tiles[t].Value);
                ImGui.TextColored(Muted, tiles[t].Label);
            }
        }
        plugin.Tutorial.AnchorRect("org.tiles", tilesStart, new Vector2(tilesStart.X + full, ImGui.GetItemRectMax().Y));
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Muted, TF("Nothing changes until you press Apply. {0} mods stay where they are because they are already in a folder for their type; {1} have no clear type. Archived mods ({2}) and mods you excluded are never moved.",
                                    "No cambia nada hasta que pulses Aplicar. {0} mods se quedan donde están porque ya están en una carpeta de su tipo; {1} no tienen un tipo claro. Los mods archivados ({2}) y los que excluyas no se mueven nunca.",
                                    pl.Kept, pl.Unclear.Count, cfg.ArchiveFolder));
        ImGui.PopTextWrapPos();
        ImGui.Spacing();

        // ---------------------------------------------------------------- body: tree | changes
        var footer = ImGui.GetFrameHeight() + S(14);
        var avail = ImGui.GetContentRegionAvail();
        var leftWidth = Math.Clamp(avail.X * 0.34f, S(220), S(380));
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, S(8)))
        using (ImRaii.PushColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg] with { W = 0.25f })
                   .Push(ImGuiCol.Border, PenumbraColor with { W = 0.15f }))
        {
            using (var left = ImRaii.Child("##tree", new Vector2(leftWidth, avail.Y - footer), true))
            {
                if (left)
                {
                    plugin.Tutorial.AnchorWindow("org.tree");
                    DrawPreviewTree();
                }
            }
            ImGui.SameLine();
            using (var right = ImRaii.Child("##changes", new Vector2(0, avail.Y - footer), true))
            {
                if (right)
                {
                    plugin.Tutorial.AnchorWindow("org.changes");
                    DrawChanges(pl);
                }
            }
        }

        // ---------------------------------------------------------------- footer
        ImGui.Dummy(new Vector2(0, S(2)));
        var acceptStart = ImGui.GetCursorScreenPos();
        if (IconTextButton(FontAwesomeIcon.CheckDouble, T("Accept all", "Aceptar todos"), "acceptall"))
        {
            foreach (var m in pl.Moves.Where(m => !m.Clash))
                rejected.Remove(m.Mod.Dir);
            selectionVersion++;
        }
        Tooltip(T("Moves with a name clash stay unticked.", "Los movimientos con nombre repetido se quedan sin marcar."));
        ImGui.SameLine();
        if (IconTextButton(FontAwesomeIcon.Times, T("Reject all", "Rechazar todos"), "rejectall"))
        {
            foreach (var m in pl.Moves)
                rejected.Add(m.Mod.Dir);
            selectionVersion++;
        }
        plugin.Tutorial.AnchorRect("org.accept", acceptStart, ImGui.GetItemRectMax());
        if (emptied.Count > 0)
        {
            ImGui.SameLine(0, S(12));
            ImGui.AlignTextToFramePadding();
            IconText(FontAwesomeIcon.FolderMinus, Muted, TF("{0} folders will be empty", "{0} carpetas quedarán vacías", emptied.Count), Muted);
            Tooltip(T("Delete them in Penumbra if you like:", "Bórralas en Penumbra si quieres:") + "\n" + string.Join("\n", emptied.Take(20)));
        }
        var applyText = TF("Apply {0} accepted changes…", "Aplicar {0} cambios aceptados…", accepted);
        var applyW = ImGui.CalcTextSize(applyText).X + ImGui.GetStyle().FramePadding.X * 2 + S(26);
        SameLineAt(ImGui.GetContentRegionMax().X - applyW);
        using (ImRaii.Disabled(accepted == 0 || plugin.Moving))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, PluginTheme.Fill(new Vector4(0.20f, 0.45f, 0.25f, 1f), 1f), accepted > 0)
                       .Push(ImGuiCol.ButtonHovered, PluginTheme.Fill(new Vector4(0.26f, 0.56f, 0.32f, 1f), 1f), accepted > 0))
            {
                if (IconTextButton(FontAwesomeIcon.Check, applyText, "apply", new Vector2(applyW, 0)))
                    PreviewMoves(T("Apply the organisation", "Aplicar la organización"),
                                 T("These are all the moves you accepted in Folders › Organize.", "Estos son todos los movimientos que aceptaste en Carpetas › Ordenar."),
                                 pl.Moves.Where(Accepted).Select(m => (m.Mod, TargetOf(m), m.Reason, m.Clash)));
                plugin.Tutorial.Anchor("org.apply");
            }
        }
    }

    // ================================================================== preview tree

    private void BuildTree(PenumbraState p, OrganizePlan pl)
    {
        treeVersion = selectionVersion;
        var moved = new Dictionary<string, (string Target, int Index)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < pl.Moves.Count; i++)
            if (Accepted(pl.Moves[i]))
                moved[pl.Moves[i].Mod.Dir] = (TargetOf(pl.Moves[i]), i);

        var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
        var root = new TreeNode { Name = T("All mods", "Todos los mods") };
        TreeNode Node(string path)
        {
            if (nodes.TryGetValue(path, out var n))
                return n;
            var cut = path.LastIndexOf('/');
            var parent = cut > 0 ? Node(path[..cut]) : root;
            n = new TreeNode { Path = path, Name = cut > 0 ? path[(cut + 1)..] : path, New = !pl.Map.Existing.Contains(path) };
            parent.Children.Add(n);
            nodes[path] = n;
            return n;
        }
        void Count(string folder, bool after)
        {
            for (var f = folder; f.Length > 0; f = f.LastIndexOf('/') is var i and > 0 ? f[..i] : string.Empty)
            {
                var n = Node(f);
                if (after)
                    n.After++;
                else
                    n.Now++;
            }
        }

        rootAfter = 0;
        foreach (var m in p.Mods)
        {
            Count(m.Folder, false);
            var after = moved.TryGetValue(m.Dir, out var mv) ? mv.Target : m.Folder;
            Count(after, true);
            if (after.Length == 0)
                rootAfter++;
        }
        for (var i = 0; i < pl.Moves.Count; i++)
        {
            var t = TargetOf(pl.Moves[i]);
            for (var f = t; f.Length > 0; f = f.LastIndexOf('/') is var c and > 0 ? f[..c] : string.Empty)
                Node(f).Incoming.Add(i);
        }

        void Finish(TreeNode n)
        {
            n.Children.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            foreach (var c in n.Children)
                Finish(c);
            n.Changes = n.Now != n.After || n.New && n.After > 0 || n.Children.Any(c => c.Changes);
        }
        Finish(root);
        root.Now = p.Mods.Count;
        root.After = p.Mods.Count;
        treeRoot = root;
        newFolders = nodes.Values.Count(n => n.New && n.After > 0);
        emptied = nodes.Values.Where(n => n.Now > 0 && n.After == 0).Select(n => n.Path).OrderBy(x => x).ToList();
    }

    private void DrawPreviewTree()
    {
        IconText(FontAwesomeIcon.FolderTree, PenumbraColor, T("How it will look", "Cómo quedará"));
        ImGui.Checkbox(T("Only what changes", "Solo lo que cambia"), ref onlyChangedFolders);
        if (treeFilter != null)
        {
            ImGui.SameLine();
            if (Chip(T("Show all moves", "Ver todos"), Blue, FontAwesomeIcon.Times, false, "clearfilter"))
                treeFilter = null;
        }
        ImGui.Spacing();
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, S(2))))
        {
            foreach (var c in treeRoot.Children)
                DrawTreeNode(c);
        }
        if (rootAfter > 0)
        {
            ImGui.Spacing();
            IconText(FontAwesomeIcon.Inbox, Muted, TF("{0} mods stay in the root", "{0} mods se quedan en la raíz", rootAfter), Muted);
        }
        ImGui.Spacing();
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Muted, T("Click a folder to see only the moves into it.", "Haz clic en una carpeta para ver solo lo que entra en ella."));
        ImGui.PopTextWrapPos();
    }

    private void DrawTreeNode(TreeNode n)
    {
        if (onlyChangedFolders && !n.Changes)
            return;
        using var id = ImRaii.PushId(n.Path);
        var delta = n.After - n.Now;
        var color = n.After == 0 ? Muted : n.New ? Green : delta != 0 ? Blue : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var flags = ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.FramePadding;
        var leaf = n.Children.Count == 0 || onlyChangedFolders && n.Children.All(c => !c.Changes);
        if (leaf)
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (treeFilter == n.Path)
            flags |= ImGuiTreeNodeFlags.Selected;
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Header, color with { W = 0.18f }).Push(ImGuiCol.HeaderHovered, color with { W = 0.12f })
                   .Push(ImGuiCol.HeaderActive, color with { W = 0.22f }))
            open = ImGui.TreeNodeEx("###n", flags);
        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            treeFilter = treeFilter == n.Path ? null : n.Path;
        var hovered = ImGui.IsItemHovered();
        var rowMin = ImGui.GetItemRectMin();
        var rowMax = ImGui.GetItemRectMax();
        var dl = ImGui.GetWindowDrawList();
        var y = rowMin.Y + (rowMax.Y - rowMin.Y - ImGui.GetTextLineHeight()) / 2;
        var x = rowMin.X + ImGui.GetTreeNodeToLabelSpacing();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var folderIcon = n.New && n.After > 0 ? FontAwesomeIcon.FolderPlus
                             : n.After == 0 ? FontAwesomeIcon.FolderMinus
                             : open && !leaf ? FontAwesomeIcon.FolderOpen : FontAwesomeIcon.Folder;
            dl.AddText(new Vector2(x, y), ImGui.GetColorU32(color with { W = 0.85f }), folderIcon.ToIconString());
            x += ImGui.CalcTextSize(FontAwesomeIcon.FolderOpen.ToIconString()).X + S(6);
        }
        // Right side: the count, the change in green or orange, and a tag for new or emptied folders.
        var right = rowMax.X - S(4);
        if (delta != 0)
        {
            var d = delta > 0 ? $"+{delta}" : delta.ToString();
            var dw = ImGui.CalcTextSize(d).X + S(12);
            var dc = delta > 0 ? Green : Orange;
            dl.AddRectFilled(new Vector2(right - dw, y - S(1)), new Vector2(right, y + ImGui.GetTextLineHeight() + S(1)), ImGui.GetColorU32(dc with { W = 0.18f }), S(8));
            dl.AddText(new Vector2(right - dw + S(6), y), ImGui.GetColorU32(dc), d);
            right -= dw + S(6);
        }
        var count = n.After.ToString();
        right -= ImGui.CalcTextSize(count).X;
        dl.AddText(new Vector2(right, y), ImGui.GetColorU32(Muted), count);
        right -= S(8);
        var tag = n.New && n.After > 0 ? T("new", "nueva") : n.After == 0 ? T("empty", "vacía") : null;
        if (tag != null)
        {
            var tc = n.After == 0 ? Muted : Green;
            var tw = ImGui.CalcTextSize(tag).X + S(10);
            dl.AddRectFilled(new Vector2(right - tw, y - S(1)), new Vector2(right, y + ImGui.GetTextLineHeight() + S(1)), ImGui.GetColorU32(tc with { W = 0.16f }), S(8));
            dl.AddText(new Vector2(right - tw + S(5), y), ImGui.GetColorU32(tc), tag);
            right -= tw + S(6);
        }
        dl.AddText(new Vector2(x, y), ImGui.GetColorU32(color), Fit(n.Name, right - x));
        if (hovered)
            ImGui.SetTooltip(TF("{0}\nNow {1} mods · after {2}", "{0}\nAhora {1} mods · después {2}", n.Path, n.Now, n.After));
        if (!open)
            return;
        foreach (var c in n.Children)
            DrawTreeNode(c);
        ImGui.TreePop();
    }

    // ================================================================== change list

    /// <summary>Destination folders folded in the change list.</summary>
    private readonly HashSet<string> closedTargets = new(StringComparer.OrdinalIgnoreCase);

    private void DrawChanges(OrganizePlan pl)
    {
        IconText(FontAwesomeIcon.ExchangeAlt, Blue, T("Moves", "Movimientos"));
        ImGui.SameLine(0, S(12));
        ImGui.SetNextItemWidth(Math.Min(S(220), ImGui.GetContentRegionAvail().X * 0.5f));
        ImGui.InputTextWithHint("##planfilter", T("filter moves…", "filtrar movimientos…"), ref planFilter, 200);
        if (treeFilter != null)
        {
            ImGui.SameLine();
            if (Chip(TF("Into: {0}", "Hacia: {0}", treeFilter), Blue, FontAwesomeIcon.Times, false, "into"))
                treeFilter = null;
            Tooltip(T("Click to show every move.", "Clic para ver todos los movimientos."));
        }

        var key = $"{planFilter}\n{treeFilter}\n{selectionVersion}\n{pl.GetHashCode()}\n{string.Join('|', closedTargets)}";
        if (key != planRowsKey)
        {
            planRowsKey = key;
            var moves = Enumerable.Range(0, pl.Moves.Count).Where(i =>
            {
                var m = pl.Moves[i];
                var t = TargetOf(m);
                if (treeFilter != null && !t.Equals(treeFilter, StringComparison.OrdinalIgnoreCase)
                    && !t.StartsWith(treeFilter + "/", StringComparison.OrdinalIgnoreCase))
                    return false;
                return Match(planFilter, m.Mod.Name, m.Mod.Folder, t, m.Reason);
            });
            planRows = new List<(string Target, int Move)>();
            foreach (var g in moves.GroupBy(i => TargetOf(pl.Moves[i]), StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                planRows.Add((g.Key, -1));
                if (!closedTargets.Contains(g.Key))
                    planRows.AddRange(g.OrderBy(i => pl.Moves[i].Mod.Name, StringComparer.OrdinalIgnoreCase).Select(i => (g.Key, i)));
            }
        }
        ImGui.Spacing();
        if (planRows.Count == 0)
        {
            ImGui.TextColored(Muted, T("No move matches the filter.", "Ningún movimiento coincide con el filtro."));
            return;
        }

        using (var list = ImRaii.Child("##planlist", Vector2.Zero, false))
        {
            if (list)
                DrawPlanRows(pl);
        }
        if (openEdit)
        {
            ImGui.OpenPopup("edit");
            openEdit = false;
        }
        if (editDir != null && pl.Moves.FirstOrDefault(x => x.Mod.Dir.Equals(editDir, StringComparison.OrdinalIgnoreCase)) is { } edited)
            DrawEditTarget(pl, edited);
    }

    /// <summary>
    /// The moves, grouped by destination: a header per folder (fold, tick all, new or existing) and a row per mod with
    /// where it is now and why it moves. Every row is one line high so the list can be clipped.
    /// </summary>
    private void DrawPlanRows(OrganizePlan pl)
    {
        var line = ImGui.GetFrameHeight();
        var btn = new Vector2(line);
        Clipped(planRows.Count, r =>
        {
            var (target, i) = planRows[r];
            var width = ImGui.GetContentRegionAvail().X;
            var p = ImGui.GetCursorScreenPos();
            var dl = ImGui.GetWindowDrawList();
            if (i < 0)
            {
                DrawPlanHeader(pl, target, p, width, line, btn, dl);
                return;
            }

            // ---- one mod
            var mv = pl.Moves[i];
            using var id = ImRaii.PushId(mv.Mod.Dir);
            var on = Accepted(mv);
            ImGui.Dummy(new Vector2(S(22), line));
            ImGui.SameLine(0, 0);
            if (ImGui.Checkbox("##on", ref on))
                SetAccepted(mv, on);
            ImGui.SameLine(0, S(6));
            ImGui.AlignTextToFramePadding();
            var buttonsX = p.X + width - (btn.X + S(2)) * 2;
            var room = buttonsX - ImGui.GetCursorScreenPos().X - S(8);
            if (mv.Clash)
            {
                Icon(FontAwesomeIcon.ExclamationTriangle, Orange);
                ImGui.SameLine(0, S(4));
                room -= S(20);
            }
            var tip = $"{mv.Mod.Name}\n{mv.Reason}. {TF("Changes: {0}", "Cambia: {0}", GamePaths.Describe(mv.Mod.Files))}"
                      + (mv.Mod.Files.Races.Count > 0 ? " · " + string.Join(", ", mv.Mod.Files.Races.Select(GamePaths.RaceName)) : string.Empty)
                      + (mv.Clash ? "\n" + T("Another mod already has this name in that folder: Penumbra may refuse it. Rename one first or pick another folder.",
                                            "Otro mod ya tiene este nombre en esa carpeta: Penumbra puede rechazarlo. Renombra uno antes o elige otra carpeta.") : string.Empty);
            var nameW = Math.Min(ImGui.CalcTextSize(mv.Mod.Name).X, room * 0.55f);
            using (ImRaii.PushColor(ImGuiCol.Text, Muted, !on))
                ImGui.TextUnformatted(Fit(mv.Mod.Name, nameW));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(tip);
            // Where it comes from, and why, in muted text.
            var rest = buttonsX - ImGui.GetItemRectMax().X - S(18);
            if (rest > S(40))
            {
                ImGui.SameLine(0, S(10));
                var from = mv.Mod.Folder.Length == 0 ? T("root", "raíz") : mv.Mod.Folder;
                var overridden = overrides.ContainsKey(mv.Mod.Dir);
                var info = overridden ? TF("from {0} · your folder", "desde {0} · tu carpeta", from) : TF("from {0} · {1}", "desde {0} · {1}", from, mv.Reason);
                ImGui.TextColored(overridden ? Orange : Muted, Fit(info, rest));
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(tip);
            }
            ImGui.SameLine();
            ImGui.SetCursorScreenPos(new Vector2(buttonsX, p.Y));
            if (FlatIcon(FontAwesomeIcon.Pen, "edit", Blue, btn))
            {
                editDir = mv.Mod.Dir;
                editTarget = TargetOf(mv);
                openEdit = true;
            }
            Tooltip(T("Choose another folder for this mod.", "Elegir otra carpeta para este mod."));
            ImGui.SameLine(0, S(2));
            if (FlatIcon(FontAwesomeIcon.Ban, "never", Red, btn))
                plugin.Ignore(Organizer.NeverMoveKey(mv.Mod.Dir), true);
            Tooltip(T("Never move this mod (Settings › Ignored brings it back).", "No mover nunca este mod (Ajustes › Ignorados lo recupera)."));
        });
    }

    /// <summary>The header of one destination folder in the change list.</summary>
    private void DrawPlanHeader(OrganizePlan pl, string target, Vector2 p, float width, float line, Vector2 btn, ImDrawListPtr dl)
    {
        using var hid = ImRaii.PushId("h" + target);
        var isNew = !pl.Map.Existing.Contains(target);
        var color = isNew ? Green : Blue;
        var members = pl.Moves.Where(m => TargetOf(m).Equals(target, StringComparison.OrdinalIgnoreCase)).ToList();
        var closed = closedTargets.Contains(target);
        dl.AddRectFilled(p, p + new Vector2(width, line), ImGui.GetColorU32(color with { W = 0.10f }), S(6));
        if (FlatIcon(closed ? FontAwesomeIcon.ChevronRight : FontAwesomeIcon.ChevronDown, "fold", Muted, btn))
        {
            if (!closedTargets.Add(target))
                closedTargets.Remove(target);
        }
        Tooltip(closed ? T("Show the mods", "Ver los mods") : T("Fold", "Plegar"));
        ImGui.SameLine(0, S(2));
        var all = members.All(Accepted);
        var any = members.Any(Accepted);
        var v = all;
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.6f, any && !all))
        {
            if (ImGui.Checkbox("##all", ref v))
                foreach (var m in members)
                    SetAccepted(m, v);
        }
        Tooltip(TF("Accept or reject the {0} moves into this folder.", "Aceptar o rechazar los {0} movimientos a esta carpeta.", members.Count));
        ImGui.SameLine(0, S(8));
        ImGui.AlignTextToFramePadding();
        Icon(isNew ? FontAwesomeIcon.FolderPlus : FontAwesomeIcon.Folder, color);
        ImGui.SameLine(0, S(6));
        var newText = T("new folder", "carpeta nueva");
        var tagW = isNew ? ChipWidth(newText, null) + S(8) : 0;
        var countText = TF("{0} of {1}", "{0} de {1}", members.Count(Accepted), members.Count);
        var countW = ImGui.CalcTextSize(countText).X + S(10);
        ImGui.TextColored(color, Fit(target, p.X + width - ImGui.GetCursorScreenPos().X - tagW - countW - S(8)));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(target);
        var lineH = ImGui.GetTextLineHeight();
        if (isNew)
        {
            var tx = ImGui.GetItemRectMax().X + S(8);
            var tw = ChipWidth(newText, null);
            var ty = p.Y + (line - lineH - S(4)) / 2;
            dl.AddRectFilled(new Vector2(tx, ty), new Vector2(tx + tw, ty + lineH + S(4)), ImGui.GetColorU32(Green with { W = 0.16f }), (lineH + S(4)) / 2);
            dl.AddText(new Vector2(tx + S(7), ty + S(2)), ImGui.GetColorU32(Green), newText);
        }
        dl.AddText(new Vector2(p.X + width - countW + S(2), p.Y + (line - lineH) / 2), ImGui.GetColorU32(Muted), countText);
    }

    private void DrawEditTarget(OrganizePlan pl, PlannedMove m)
    {
        using var popup = ImRaii.Popup("edit");
        if (!popup)
            return;
        ImGui.TextUnformatted(TF("Folder for “{0}”", "Carpeta para “{0}”", m.Mod.Name));
        ImGui.SetNextItemWidth(S(320));
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        var enter = ImGui.InputText("##target", ref editTarget, 200, ImGuiInputTextFlags.EnterReturnsTrue);
        Hint(T("Use / for subfolders. A folder that doesn't exist is created.", "Usa / para subcarpetas. Si la carpeta no existe, se crea."));
        var shown = 0;
        using (var list = ImRaii.Child("##existing", new Vector2(S(320), S(160)), true))
        {
            if (list)
                foreach (var f in pl.Map.Existing.Where(f => f.Contains(editTarget.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(f => f))
                {
                    if (ImGui.Selectable(f))
                        editTarget = f;
                    if (++shown >= 60)
                        break;
                }
        }
        var clean = string.Join('/', editTarget.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        using (ImRaii.Disabled(clean.Length == 0))
        {
            if (ImGui.Button(T("Use this folder", "Usar esta carpeta")) || enter && clean.Length > 0)
            {
                if (clean.Equals(m.To, StringComparison.OrdinalIgnoreCase))
                    overrides.Remove(m.Mod.Dir);
                else
                    overrides[m.Mod.Dir] = clean;
                rejected.Remove(m.Mod.Dir);
                selectionVersion++;
                editDir = null;
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Suggested", "La sugerida")))
        {
            overrides.Remove(m.Mod.Dir);
            selectionVersion++;
            editDir = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button(T("Cancel", "Cancelar")))
        {
            editDir = null;
            ImGui.CloseCurrentPopup();
        }
    }
}
