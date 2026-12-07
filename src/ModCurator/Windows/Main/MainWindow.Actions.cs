using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using ModCurator.Analysis;
using ModCurator.Data;
using ModCurator.Fixes;
using static ModCurator.Text;
using static ModCurator.Windows.UiKit;

namespace ModCurator.Windows;

/// <summary>Every change goes through the preview window first: these build the previews and apply what the user keeps.</summary>
public sealed partial class MainWindow
{
    private static string RootName => T("(root)", "(raíz)");

    private HashSet<string> AllPaths() =>
        plugin.Scanner.Latest?.Snapshot.Penumbra?.Mods.Select(m => m.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)
        ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static string CleanFolder(string s) => string.Join('/', s.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>Preview of moves; the target folder of each can be edited. <paramref name="moves"/>: mod, target folder, note, warn.</summary>
    private void PreviewMoves(string title, string intro, IEnumerable<(ModEntry Mod, string Folder, string Note, bool Warn)> moves, Action? applied = null)
    {
        var items = moves.Select(x => new PreviewItem
        {
            Label = x.Mod.Leaf,
            From = x.Mod.Folder.Length == 0 ? RootName : x.Mod.Folder,
            To = x.Folder,
            Note = x.Note,
            Warn = x.Warn,
            Selected = !x.Warn,
            Tag = x.Mod,
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = title,
            Intro = intro + " " + T("You can change the target folder of any row (use / for subfolders; missing folders are created). Nothing changes until you apply, and Undo → “Mod moves” puts them back (only the folder: later renames stay).",
                                    "Puedes cambiar la carpeta de destino de cualquier fila (usa / para subcarpetas; las que no existan se crean). No cambia nada hasta que apliques, y Deshacer → “Movimientos de mods” los devuelve (solo la carpeta: si luego los renombras, eso se queda)."),
            Items = items,
            ToHeader = T("Goes to folder", "Va a la carpeta"),
            Editable = true,
            ApplyLabel = T("Move {0} mods", "Mover {0} mods"),
            Busy = () => plugin.Moving,
            Apply = chosen =>
            {
                Move(chosen.Select(i => ((ModEntry)i.Tag!, CleanFolder(i.To) is { Length: > 0 } f ? $"{f}/{((ModEntry)i.Tag!).Leaf}" : ((ModEntry)i.Tag!).Leaf)).ToList());
                applied?.Invoke();
            },
        });
    }

    private void PreviewFindingMoves(IEnumerable<Finding> findings) =>
        PreviewMoves(T("Move mods", "Mover mods"),
                     T("Each mod goes to the folder suggested by its finding.", "Cada mod va a la carpeta que sugiere su aviso."),
                     findings.Where(f => f.Mod != null && f.MoveTo != null)
                         .Select(f => (f.Mod!, FolderOf(f.MoveTo!), $"{Rules.Describe(f.Rule).Title}: {f.Detail}", false)));

    private void PreviewPlan(IEnumerable<PlannedMove> moves, string title, string intro) =>
        PreviewMoves(title, intro, moves.Select(m => (m.Mod, m.To,
            $"{m.Reason}. {TF("Changes: {0}", "Cambia: {0}", GamePaths.Describe(m.Mod.Files))}"
            + (m.Clash ? "\n" + T("Another mod already has this name there: Penumbra may refuse it.", "Otro mod ya tiene este nombre ahí: Penumbra puede rechazarlo.") : string.Empty),
            m.Clash)));

    private void PreviewSplit(IEnumerable<Finding> findings)
    {
        var list = findings.Where(f => f.Split != null).ToList();
        PreviewPlan(list.SelectMany(f => f.Split!),
                    list.Count == 1 ? TF("Split “{0}”", "Dividir “{0}”", list[0].Item) : T("Split big folders", "Dividir carpetas grandes"),
                    T("Mods go into subfolders by gear slot or type (or by race when they are all the same type). Existing subfolders are reused; mods of an unclear type, or alone in their type, stay where they are.",
                      "Los mods van a subcarpetas por pieza de equipo o tipo (o por raza si todos son del mismo tipo). Se reutilizan las subcarpetas que ya existan; los mods de tipo poco claro, o solos en su tipo, se quedan donde están."));
    }

    private void PreviewRenames(IEnumerable<Finding> findings)
    {
        var paths = AllPaths();
        var items = findings.Where(f => f.Mod != null && f.RenameTo != null).Select(f =>
        {
            var m = f.Mod!;
            var clash = !f.RenameTo!.Equals(m.Path, StringComparison.OrdinalIgnoreCase) && paths.Contains(f.RenameTo);
            return new PreviewItem
            {
                Label = m.Folder.Length == 0 ? RootName : m.Folder,
                From = m.Leaf,
                To = f.RenameTo![(m.Folder.Length > 0 ? m.Folder.Length + 1 : 0)..],
                Note = f.Detail + (clash ? "\n" + T("Another mod in this folder already has that name: Penumbra may refuse it.", "Otro mod de esta carpeta ya tiene ese nombre: Penumbra puede rechazarlo.") : string.Empty),
                Warn = clash,
                Selected = !clash,
                Tag = m,
            };
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Rename mods", "Renombrar mods"),
            Intro = T("New names without versions, file extensions, “copy” or extra spaces. You can edit any of them. It changes the name in Penumbra's mod list (like right click → Rename); the mod's files stay the same. Undo → “Mod renames” reverts it (and only the name: later moves stay).",
                      "Nombres nuevos sin versiones, extensiones, “copy” ni espacios de más. Puedes editar cualquiera. Cambia el nombre en la lista de mods de Penumbra (como clic derecho → Rename); los archivos del mod no cambian. Deshacer → “Renombrados de mods” lo revierte (solo el nombre: si luego lo mueves, eso se queda)."),
            Items = items,
            LabelHeader = T("Folder", "Carpeta"),
            FromHeader = T("Name now", "Nombre ahora"),
            ToHeader = T("New name", "Nombre nuevo"),
            Editable = true,
            ApplyLabel = T("Rename {0} mods", "Renombrar {0} mods"),
            Busy = () => plugin.Moving,
            Apply = chosen => Move(chosen.Where(i => i.To.Trim().Length > 0).Select(i =>
            {
                var m = (ModEntry)i.Tag!;
                var name = i.To.Trim().Replace('/', '-');
                return (m, m.Folder.Length > 0 ? $"{m.Folder}/{name}" : name);
            }).ToList(), ChangeKind.Rename),
        });
    }

    private void PreviewDisable(IEnumerable<Finding> findings)
    {
        var items = findings.Where(f => f.Mod != null && f.Collection != null).Select(f => new PreviewItem
        {
            Label = f.Mod!.Name,
            From = TF("Enabled in {0}", "Activado en {0}", f.Collection!.Name),
            To = T("Disabled", "Desactivado"),
            Note = f.Detail,
            Tag = (f.Collection.Id, f.Mod.Dir, f.Mod.Name),
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Disable mods hidden by others", "Desactivar mods tapados por otros"),
            Intro = T("Every file of these mods is replaced by mods with higher priority in that collection, so disabling them changes nothing in game; it only makes the collection clearer. Only that collection changes; the mods stay installed. It can be undone from the Undo menu (bottom right).",
                      "Todos los archivos de estos mods los pisan mods con más prioridad en esa colección, así que desactivarlos no cambia nada en el juego; solo deja la colección más clara. Solo cambia esa colección; los mods siguen instalados. Se puede deshacer desde el menú Deshacer (abajo a la derecha)."),
            Items = items,
            FromHeader = T("Now", "Ahora"),
            ToHeader = T("After", "Después"),
            ApplyLabel = T("Disable {0}", "Desactivar {0}"),
            Apply = chosen =>
            {
                var (done, error) = plugin.Disable(chosen.Select(i => ((Guid, string, string))i.Tag!).ToList());
                SetStatus(error == null ? TF("{0} mods disabled.", "{0} mods desactivados.", done) : TF("{0} disabled. {1}", "{0} desactivados. {1}", done, error), error != null);
            },
        });
    }

    private static readonly string[] ShineNames = { "Soft (recommended)", "Matte", "Natural" };

    private void PreviewHair(IEnumerable<Finding> findings)
    {
        var pairs = findings.Where(f => f.Hair != null).SelectMany(f => f.Hair!).ToList();
        var items = pairs.Select(x => new PreviewItem
        {
            Label = x.Mod.Name,
            From = x.MaskLocal + (x.NormalLocal != null ? $"\n+ {x.NormalLocal}" : string.Empty),
            To = TF("{0:0}% takes the hair colour → ≥ 35% everywhere", "{0:0}% toma el color de pelo → ≥ 35% en todo", (x.Lit ?? 0) * 100),
            Note = TF("Mask: {0}\nNormal map: {1}\nBefore the change the original files are saved; Tools → Hair backups restores them.",
                      "Máscara: {0}\nMapa de normales: {1}\nAntes del cambio se guardan los archivos originales; Herramientas → Copias del pelo los restaura.",
                      x.MaskLocal, x.NormalLocal ?? "—"),
            Selected = x.NeedsFix,
            Tag = x,
        }).ToList();
        plugin.ShowPreview(new PreviewRequest
        {
            Title = T("Fix pre-Dawntrail hair", "Arreglar pelo pre-Dawntrail"),
            Intro = T("Only masks that were checked and really are Endwalker masks are listed (a Dawntrail mask is mostly white in its alpha). For each one: the mask's alpha becomes the colour mask, red the shine, green the inverted roughness and blue the thickness; the old highlights go to the blue channel of the normal map (guide, part A3). The originals are saved first and Penumbra reloads the mod.",
                      "Solo salen las máscaras comprobadas que de verdad son de Endwalker (una máscara de Dawntrail es casi toda blanca en su alfa). En cada una: el alfa de la máscara pasa a ser la máscara de color, el rojo el brillo, el verde la rugosidad invertida y el azul el grosor; las mechas antiguas van al canal azul del mapa de normales (guía, parte A3). Antes se guardan los originales y Penumbra recarga el mod."),
            Items = items,
            LabelHeader = T("Mod", "Mod"),
            FromHeader = T("Textures", "Texturas"),
            ToHeader = T("Colour mask", "Máscara de color"),
            ApplyLabel = T("Convert {0} textures", "Convertir {0} texturas"),
            Busy = () => plugin.Hair.Fixing || plugin.Hair.Checking,
            Options = () =>
            {
                var shine = Math.Clamp(plugin.Configuration.HairShine, 0, ShineNames.Length - 1);
                ImGui.SetNextItemWidth(S(200));
                if (ImGui.Combo(T("Shine", "Brillo"), ref shine, ShineNames, ShineNames.Length))
                {
                    plugin.Configuration.HairShine = shine;
                    plugin.SaveConfig();
                }
                var (spec, rough) = HairMath.Shine[shine];
                Hint(TF("Specular = red × {0:0.00}, roughness lightened {1:0.00}. Less shine: Matte. Can be redone: restore the backup and convert again.",
                        "Especular = rojo × {0:0.00}, rugosidad aclarada {1:0.00}. Menos brillo: Matte. Se puede rehacer: restaura la copia y vuelve a convertir.", spec, rough));
            },
            Apply = chosen =>
            {
                if (plugin.Hair.Fix(chosen.Select(i => (HairPair)i.Tag!).ToList(), plugin.Configuration.HairShine))
                    SetStatus(T("Converting hair textures…", "Convirtiendo texturas de pelo…"));
                else
                    SetStatus(T("Wait until the current hair task finishes.", "Espera a que termine la tarea de pelo en curso."), true);
            },
        });
    }

    /// <summary>Buttons for a whole group of findings (above the list of a rule).</summary>
    private void DrawGroupActions(string rule, List<Finding> items)
    {
        var ignored = plugin.Configuration.Ignored;
        var open = items.Where(f => !ignored.Contains(f.Key)).ToList();
        var any = false;
        void Button(string label, Action action, string tip)
        {
            if (any)
                ImGui.SameLine();
            any = true;
            if (ImGui.Button(label))
                action();
            Tooltip(tip);
        }

        var designMoves = open.Where(f => f.Design != null && f.DesignFolder != null).ToList();
        if (designMoves.Count > 1 && !plugin.Designs.Busy)
            Button(TF("Move all {0}…", "Mover los {0}…", designMoves.Count), () => PreviewDesignFindingMoves(designMoves),
                   T("Opens the full list to review first.", "Abre la lista completa para revisarla antes."));
        var designRenames = open.Where(f => f.Design != null && f.RenameTo != null).ToList();
        if (designRenames.Count > 1 && !plugin.Designs.Busy)
            Button(TF("Rename all {0}…", "Renombrar los {0}…", designRenames.Count), () => PreviewDesignRenames(designRenames),
                   T("Opens the list of names to review and edit first.", "Abre la lista de nombres para revisarla y editarla antes."));
        var associations = open.Where(f => f.Design != null && f.Association != null).ToList();
        if (associations.Count > 1 && !plugin.Designs.Busy)
            Button(TF("Remove all {0} associations…", "Quitar las {0} asociaciones…", associations.Count), () => PreviewRemoveAssociations(associations),
                   T("Opens the list to review first.", "Abre la lista para revisarla antes."));
        var movable = open.Where(f => f.MoveTo != null && f.Mod != null).ToList();
        if (movable.Count > 1 && !plugin.Moving)
            Button(TF("Move all {0}…", "Mover los {0}…", movable.Count), () => PreviewFindingMoves(movable),
                   T("Opens the full list to review first.", "Abre la lista completa para revisarla antes."));
        var renames = open.Where(f => f.Mod != null && f.RenameTo != null).ToList();
        if (renames.Count > 1 && !plugin.Moving)
            Button(TF("Rename all {0}…", "Renombrar los {0}…", renames.Count), () => PreviewRenames(renames),
                   T("Opens the list of new names to review and edit first.", "Abre la lista de nombres nuevos para revisarla y editarla antes."));
        var splits = open.Where(f => f.Split != null).ToList();
        if (splits.Count > 1 && !plugin.Moving)
            Button(TF("Split all {0} folders…", "Dividir las {0} carpetas…", splits.Count), () => PreviewSplit(splits),
                   T("Opens the full list of moves to review first.", "Abre la lista completa de movimientos para revisarla antes."));
        var disable = rule == "mod.overridden" ? open.Where(f => f.Mod != null && f.Collection != null).ToList() : new List<Finding>();
        if (disable.Count > 1)
            Button(TF("Disable all {0}…", "Desactivar los {0}…", disable.Count), () => PreviewDisable(disable),
                   T("Opens the list to review first.", "Abre la lista para revisarla antes."));
        var hair = open.Where(f => f.Hair != null).ToList();
        if (hair.Count > 1 && !plugin.Hair.Fixing)
            Button(TF("Fix hair of {0} mods…", "Arreglar el pelo de {0} mods…", hair.Count), () => PreviewHair(hair),
                   T("Opens the list of textures to review first.", "Abre la lista de texturas para revisarla antes."));
        if (rule == "mod.legacyhair" && Fixes.HairChecks.FailedCount is var failed and > 0 && !plugin.Hair.Checking && !plugin.Hair.Fixing
            && plugin.Scanner.Latest is { } latest)
            Button(TF("Check again {0} that failed", "Volver a comprobar {0} que fallaron", failed), () => plugin.Hair.RetryFailed(latest),
                   T("Textures that could not be read are tried again (each finding says why it failed). Useful after updating the mod, Penumbra or Mod Curator.",
                     "Se vuelven a intentar las texturas que no se pudieron leer (cada aviso dice por qué falló). Útil tras actualizar el mod, Penumbra o Mod Curator."));
    }

    /// <summary>Buttons for one finding (inside its row).</summary>
    private bool DrawFindingActions(Finding f)
    {
        var any = false;
        if (f.Design != null && !plugin.Designs.Busy)
        {
            if (f.DesignFolder != null)
            {
                if (ImGui.Button(T("Move…", "Mover…") + $"##dm{f.Key}"))
                    PreviewDesignFindingMoves(new[] { f });
                ImGui.SameLine();
                any = true;
            }
            if (f.RenameTo != null)
            {
                if (ImGui.Button(T("Rename…", "Renombrar…") + $"##dr{f.Key}"))
                    PreviewDesignRenames(new[] { f });
                ImGui.SameLine();
                any = true;
            }
            if (f.Association != null)
            {
                if (ImGui.Button(T("Remove association…", "Quitar asociación…") + $"##da{f.Key}"))
                    PreviewRemoveAssociations(new[] { f });
                ImGui.SameLine();
                any = true;
            }
        }
        // Mods only: designs have their own rename button above (this one would open an empty preview).
        if (f.Mod != null && f.RenameTo != null && !plugin.Moving)
        {
            if (ImGui.Button(T("Rename…", "Renombrar…")))
                PreviewRenames(new[] { f });
            ImGui.SameLine();
            any = true;
        }
        if (f.Split != null && !plugin.Moving)
        {
            if (ImGui.Button(T("Split into subfolders…", "Dividir en subcarpetas…")))
                PreviewSplit(new[] { f });
            ImGui.SameLine();
            any = true;
        }
        if (f.Rule == "mod.overridden" && f.Mod != null && f.Collection != null)
        {
            if (ImGui.Button(TF("Disable in {0}…", "Desactivar en {0}…", f.Collection.Name)))
                PreviewDisable(new[] { f });
            ImGui.SameLine();
            any = true;
        }
        if (f.Hair != null && !plugin.Hair.Fixing)
        {
            if (ImGui.Button(T("Fix hair…", "Arreglar pelo…")))
                PreviewHair(new[] { f });
            ImGui.SameLine();
            any = true;
        }
        return any;
    }
}
