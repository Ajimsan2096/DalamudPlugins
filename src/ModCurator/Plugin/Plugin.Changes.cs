using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ModCurator.Data;
using ModCurator.Ipc;
using ModCurator.Windows;
using static ModCurator.Text;

namespace ModCurator;

public sealed partial class Plugin
{
    // ------------------------------------------------------------------ actions

    /// <summary>Queues moves in Penumbra's list (one undo step). Returns false if another batch is still running.</summary>
    public bool StartMoves(IEnumerable<(ModEntry Mod, string To)> moves)
    {
        if (job != null)
            return false;
        var items = moves.Where(x => !x.To.Equals(x.Mod.Path, StringComparison.Ordinal))
            .Select(x => (x.Mod.Dir, x.Mod.Name, x.Mod.Path, x.To)).ToList();
        if (items.Count == 0)
            return false;
        job = new MoveJob { Items = items, IsUndo = false };
        return true;
    }

    public int UndoSteps => undo.Count;
    public int LastUndoSize => undo.Count > 0 ? undo[^1].Count : 0;

    public bool Undo()
    {
        if (job != null || undo.Count == 0)
            return false;
        var batch = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        job = new MoveJob { Items = batch.Select(b => (b.Dir, b.Name, b.To, b.From)).Reverse().ToList(), IsUndo = true };
        return true;
    }

    private void ProcessMoves(IFramework framework)
    {
        if (job is not { } j)
            return;
        var start = Environment.TickCount64;
        // A few moves per frame and at most ~4 ms, so even hundreds of moves keep the game smooth.
        while (j.Next < j.Items.Count && Environment.TickCount64 - start < 4)
        {
            var (dir, name, from, to) = j.Items[j.Next++];
            int ec;
            try
            {
                ec = Penumbra.SetModPath(dir, name, to);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "SetModPath failed");
                j.Error ??= T("Penumbra is not available.", "Penumbra no está disponible.");
                j.Next = j.Items.Count;
                break;
            }
            if (ec == 0)
            {
                j.Moved++;
                j.Done.Add((dir, name, from, to));
            }
            else
            {
                j.Error ??= ec switch
                {
                    3 => TF("{0}: the mod no longer exists.", "{0}: el mod ya no existe.", name),
                    12 => TF("{0}: Penumbra could not move it to {1} (is there another mod with that name there?).",
                             "{0}: Penumbra no pudo moverlo a {1} (¿hay otro mod con ese nombre ahí?).", name, to),
                    _ => TF("{0}: Penumbra answered error {1}.", "{0}: Penumbra respondió el error {1}.", name, ec),
                };
            }
        }
        if (j.Next < j.Items.Count)
            return;
        job = null;
        if (!j.IsUndo && j.Done.Count > 0)
        {
            undo.Add(j.Done);
            if (undo.Count > MaxUndoSteps)
                undo.RemoveAt(0);
        }
        Scanner.Request(300);
        MovesFinished?.Invoke(j.Moved, j.Error);
    }
}
