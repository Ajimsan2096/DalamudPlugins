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
    private List<int> planRows = new();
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
        if (report.DesignPlan is { Moves.Count: > 0 } dplan)
        {
            ImGui.TextColored(Blue, TF("Glamourer: {0} designs could be organized too.", "Glamourer: también hay {0} diseños para ordenar.", dplan.Moves.Count));
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Go to Designs", "Ir a Diseños")))
                Go(Tab.Designs, OrganizeSub);
            ImGui.Separator();
        }

        // ---------------------------------------------------------------- options
        var scope = Math.Clamp(cfg.OrganizeScope, 0, 2);
        var scopes = new[]
        {
            T("Only mods in the root", "Solo los mods de la raíz"),
            T("Root + mods in a folder of another type", "Raíz + mods en una carpeta de otro tipo"),
            T("Everything, also mixed folders", "Todo, también carpetas mezcladas"),
        };
        ImGui.SetNextItemWidth(S(300));
        if (ImGui.Combo("##scope", ref scope, scopes, scopes.Length))
        {
            cfg.OrganizeScope = scope;
            plugin.SaveConfig();
        }
        ImGui.SameLine();
        var mine = cfg.UseOwnFolders;
        if (ImGui.Checkbox(T("Use my folders", "Usar mis carpetas"), ref mine))
        {
            cfg.UseOwnFolders = mine;
            plugin.SaveConfig();
            plugin.Scanner.Request(200);
        }
        Tooltip(T("On: each type of content goes to the folder where you already keep most mods of that type (learnt from your folders); folders only get created for types you have no folder for. Off: the suggested layout from Settings.",
                  "Activado: cada tipo de contenido va a la carpeta donde ya guardas la mayoría de mods de ese tipo (aprendido de tus carpetas); solo se crean carpetas para los tipos que no tienen ninguna. Desactivado: la estructura sugerida de Ajustes."));
        ImGui.SameLine();
        var race = cfg.RaceSubfolders;
        if (ImGui.Checkbox(T("Race subfolders", "Subcarpetas por raza"), ref race))
        {
            cfg.RaceSubfolders = race;
            plugin.SaveConfig();
            plugin.Scanner.Request(200);
        }

        var key = $"{scope}\n{cfg.UseOwnFolders}\n{cfg.RaceSubfolders}\n{plugin.IgnoreVersion}\n{Text.Spanish}";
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
            Icon(FontAwesomeIcon.CheckCircle, Green);
            ImGui.SameLine();
            ImGui.TextWrapped(T("Nothing to reorganise with these options: every mod with a clear type is in a folder for it.",
                                "Nada que reordenar con estas opciones: todos los mods con un tipo claro están en una carpeta para él."));
            if (pl.Unclear.Count > 0)
                Hint(TF("{0} mods have no clear type and stay where they are.", "{0} mods no tienen un tipo claro y se quedan donde están.", pl.Unclear.Count));
            return;
        }

        if (treeVersion != selectionVersion)
            BuildTree(p, pl);

        var accepted = pl.Moves.Count(Accepted);
        ImGui.TextUnformatted(TF("{0} moves proposed · {1} accepted · {2} new folders · mods in the root: {3} → {4}",
                                 "{0} movimientos propuestos · {1} aceptados · {2} carpetas nuevas · mods en la raíz: {3} → {4}",
                                 pl.Moves.Count, accepted, newFolders, p.Mods.Count(m => m.Folder.Length == 0), rootAfter));
        Hint(TF("Nothing changes until you press Apply. {0} mods stay where they are because they are already in a folder for their type; {1} have no clear type. Archived mods ({2}) and mods you excluded are never moved.",
                "No cambia nada hasta que pulses Aplicar. {0} mods se quedan donde están porque ya están en una carpeta de su tipo; {1} no tienen un tipo claro. Los mods archivados ({2}) y los que excluyas no se mueven nunca.",
                pl.Kept, pl.Unclear.Count, cfg.ArchiveFolder));

        // ---------------------------------------------------------------- body: tree | changes
        var footer = ImGui.GetFrameHeightWithSpacing() * 1.6f;
        var avail = ImGui.GetContentRegionAvail();
        var leftWidth = Math.Max(S(220), avail.X * 0.36f);
        using (var left = ImRaii.Child("##tree", new Vector2(leftWidth, avail.Y - footer), true))
        {
            if (left)
                DrawPreviewTree();
        }
        ImGui.SameLine();
        using (var right = ImRaii.Child("##changes", new Vector2(0, avail.Y - footer), true))
        {
            if (right)
                DrawChanges(pl);
        }

        // ---------------------------------------------------------------- footer
        if (ImGui.Button(T("Accept all", "Aceptar todos")))
        {
            foreach (var m in pl.Moves.Where(m => !m.Clash))
                rejected.Remove(m.Mod.Dir);
            selectionVersion++;
        }
        Tooltip(T("Moves with a name clash stay unticked.", "Los movimientos con nombre repetido se quedan sin marcar."));
        ImGui.SameLine();
        if (ImGui.Button(T("Reject all", "Rechazar todos")))
        {
            foreach (var m in pl.Moves)
                rejected.Add(m.Mod.Dir);
            selectionVersion++;
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(accepted == 0 || plugin.Moving))
        {
            using (ImRaii.PushColor(ImGuiCol.Button, new Vector4(0.20f, 0.45f, 0.25f, 1f), accepted > 0))
            {
                if (ImGui.Button(TF("Apply {0} accepted changes…", "Aplicar {0} cambios aceptados…", accepted)))
                    PreviewMoves(T("Apply the organisation", "Aplicar la organización"),
                                 T("These are all the moves you accepted in Folders › Organize.", "Estos son todos los movimientos que aceptaste en Carpetas › Ordenar."),
                                 pl.Moves.Where(Accepted).Select(m => (m.Mod, TargetOf(m), m.Reason, m.Clash)));
            }
        }
        if (emptied.Count > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, TF("{0} folders will be empty (delete them in Penumbra if you like)", "{0} carpetas quedarán vacías (bórralas en Penumbra si quieres)", emptied.Count));
            Tooltip(string.Join("\n", emptied.Take(20)));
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
        ImGui.TextUnformatted(T("How it will look", "Cómo quedará"));
        ImGui.SameLine();
        ImGui.Checkbox(T("Only what changes", "Solo lo que cambia"), ref onlyChangedFolders);
        if (treeFilter != null)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton(T("Show all moves", "Ver todos")))
                treeFilter = null;
        }
        ImGui.Separator();
        foreach (var c in treeRoot.Children)
            DrawTreeNode(c);
        if (rootAfter > 0)
            ImGui.TextColored(Muted, TF("({0} mods stay in the root)", "({0} mods se quedan en la raíz)", rootAfter));
    }

    private void DrawTreeNode(TreeNode n)
    {
        if (onlyChangedFolders && !n.Changes)
            return;
        using var id = ImRaii.PushId(n.Path);
        var pl = plan!;
        if (n.Incoming.Count > 0)
        {
            var all = n.Incoming.All(i => Accepted(pl.Moves[i]));
            var any = n.Incoming.Any(i => Accepted(pl.Moves[i]));
            var v = all;
            using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.6f, any && !all))
            {
                if (ImGui.Checkbox("##all", ref v))
                {
                    foreach (var i in n.Incoming)
                        SetAccepted(pl.Moves[i], v);
                }
            }
            Tooltip(TF("Accept or reject the {0} moves into this folder.", "Aceptar o rechazar los {0} movimientos a esta carpeta.", n.Incoming.Count));
            ImGui.SameLine();
        }
        var delta = n.After - n.Now;
        var label = $"{n.Name}  ({n.After}{(delta > 0 ? $", +{delta}" : delta < 0 ? $", {delta}" : string.Empty)})";
        var color = n.After == 0 ? Muted : n.New ? Green : delta != 0 ? Blue : ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var flags = ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (n.Children.Count == 0 || onlyChangedFolders && n.Children.All(c => !c.Changes))
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (treeFilter == n.Path)
            flags |= ImGuiTreeNodeFlags.Selected;
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Text, color))
            open = ImGui.TreeNodeEx($"{label}###n", flags);
        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            treeFilter = treeFilter == n.Path ? null : n.Path;
        if (n.New && n.After > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Green, T("new", "nueva"));
        }
        else if (n.After == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, T("empty", "vacía"));
        }
        if (!open)
            return;
        foreach (var c in n.Children)
            DrawTreeNode(c);
        ImGui.TreePop();
    }

    // ================================================================== change list

    private void DrawChanges(OrganizePlan pl)
    {
        ImGui.SetNextItemWidth(S(200));
        ImGui.InputTextWithHint("##planfilter", T("filter moves…", "filtrar movimientos…"), ref planFilter, 200);
        if (treeFilter != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Blue, TF("Into: {0}", "Hacia: {0}", treeFilter));
        }

        var key = $"{planFilter}\n{treeFilter}\n{selectionVersion}\n{pl.GetHashCode()}";
        if (key != planRowsKey)
        {
            planRowsKey = key;
            planRows = Enumerable.Range(0, pl.Moves.Count).Where(i =>
            {
                var m = pl.Moves[i];
                var t = TargetOf(m);
                if (treeFilter != null && !t.Equals(treeFilter, StringComparison.OrdinalIgnoreCase)
                    && !t.StartsWith(treeFilter + "/", StringComparison.OrdinalIgnoreCase))
                    return false;
                return Match(planFilter, m.Mod.Name, m.Mod.Folder, t, m.Reason);
            }).ToList();
        }

        using (var table = ImRaii.Table("plan", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH
                                                   | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp))
        {
            if (table)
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

    private void DrawPlanRows(OrganizePlan pl)
    {
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("##ok", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        ImGui.TableSetupColumn(T("Mod", "Mod"), ImGuiTableColumnFlags.WidthStretch, 2.5f);
        ImGui.TableSetupColumn(T("Now", "Ahora"), ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn(T("Goes to", "Va a"), ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("##act", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight() * 2.4f);
        ImGui.TableHeadersRow();

        Clipped(planRows.Count, r =>
        {
            var i = planRows[r];
            var m = pl.Moves[i];
            using var id = ImRaii.PushId(m.Mod.Dir);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var on = Accepted(m);
            if (ImGui.Checkbox("##on", ref on))
                SetAccepted(m, on);
            ImGui.TableNextColumn();
            if (m.Clash)
            {
                Icon(FontAwesomeIcon.ExclamationTriangle, Orange);
                ImGui.SameLine();
            }
            ImGui.TextUnformatted(m.Mod.Name);
            if (ImGui.IsItemHovered())
                Tooltip($"{m.Reason}. {TF("Changes: {0}", "Cambia: {0}", GamePaths.Describe(m.Mod.Files))}"
                        + (m.Mod.Files.Races.Count > 0 ? " · " + string.Join(", ", m.Mod.Files.Races.Select(GamePaths.RaceName)) : string.Empty)
                        + (m.Clash ? "\n" + T("Another mod already has this name in that folder: Penumbra may refuse it. Rename one first or pick another folder.",
                                             "Otro mod ya tiene este nombre en esa carpeta: Penumbra puede rechazarlo. Renombra uno antes o elige otra carpeta.") : string.Empty));
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, m.Mod.Folder.Length == 0 ? T("(root)", "(raíz)") : m.Mod.Folder);
            ImGui.TableNextColumn();
            var target = TargetOf(m);
            var isNew = !pl.Map.Existing.Contains(target);
            ImGui.TextColored(overrides.ContainsKey(m.Mod.Dir) ? Orange : isNew ? Green : Blue, target + (isNew ? T("  (new)", "  (nueva)") : string.Empty));
            ImGui.TableNextColumn();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                if (ImGui.SmallButton(FontAwesomeIcon.Pen.ToIconString()))
                {
                    editDir = m.Mod.Dir;
                    editTarget = target;
                    openEdit = true;
                }
            }
            Tooltip(T("Choose another folder for this mod.", "Elegir otra carpeta para este mod."));
            ImGui.SameLine();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                if (ImGui.SmallButton(FontAwesomeIcon.Ban.ToIconString()))
                    plugin.Ignore(Organizer.NeverMoveKey(m.Mod.Dir), true);
            }
            Tooltip(T("Never move this mod (Settings → Stop ignoring all undoes it).", "No mover nunca este mod (Ajustes → Dejar de ignorar todo lo deshace)."));
        });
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
