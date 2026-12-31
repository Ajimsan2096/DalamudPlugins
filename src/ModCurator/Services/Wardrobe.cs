using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModCurator.Data;
using ModCurator.Ipc;
using Newtonsoft.Json;
using static ModCurator.Text;

namespace ModCurator;

/// <summary>
/// Puts Glamourer designs on your character: wear one, or try it on and go back to what you had (the state is saved
/// with Glamourer's GetStateBase64 and applied again). Designs carry their mod associations, which Glamourer applies in
/// Penumbra. A design in a folder linked to a collection also puts your character on that collection (its individual
/// assignment in Penumbra), so the mods of that collection show; a design from an unlinked folder, “Back to game gear”
/// and the end of a try put back the assignment it had. Also deletes designs, keeping a copy so the delete can be undone.
/// </summary>
public sealed class Wardrobe
{
    /// <summary>Object index of the GPose copy of your character.</summary>
    private const int GPoseIndex = 201;

    private readonly Plugin plugin;
    private readonly string glamourerDir;
    private readonly string deletedDir;
    private string? savedState;
    private int savedIndex;
    /// <summary>The linked collection your character was on when the look was saved (null: its own).</summary>
    private (Guid Id, string Name)? savedCollection;

    public Wardrobe(Plugin plugin)
    {
        this.plugin = plugin;
        var configs = Plugin.PluginInterface.ConfigDirectory.Parent?.FullName ?? string.Empty;
        glamourerDir = Path.Combine(configs, "Glamourer");
        deletedDir = Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "glamourer-backups", "deleted");
    }

    /// <summary>Your character: the GPose copy while in GPose, else the one in the world.</summary>
    public static int TargetIndex => Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseIndex] != null ? GPoseIndex : 0;

    public static bool HasCharacter => Plugin.ObjectTable[TargetIndex] != null;

    /// <summary>The design being tried on (your previous look is saved), or null.</summary>
    public Guid? Trying { get; private set; }

    /// <summary>The design last worn or tried from here, to mark its card.</summary>
    public Guid? Current { get; private set; }

    /// <summary>
    /// What happened to your character's collection in the last wear, try, “back to my look” or “back to game gear”:
    /// a sentence that starts with a space, or empty.
    /// </summary>
    public string CollectionNote { get; private set; } = string.Empty;

    /// <summary>The design file in Glamourer's folder, used to tell when a thumbnail is older than its design.</summary>
    public string DesignFile(Guid id) => DiskReader.DesignFile(glamourerDir, id);

    /// <summary>Wears a design for good (your previous look is not kept). Returns an error, or null.</summary>
    public string? Wear(Guid id)
    {
        UseCollection(LinkFor(id));
        var error = Apply(id);
        if (error == null)
        {
            savedState = null;
            Trying = null;
            Current = id;
        }
        return error;
    }

    /// <summary>Tries a design on. The look you had before the first try is saved; <see cref="EndTry"/> puts it back.</summary>
    public string? Try(Guid id)
    {
        if (savedState == null || savedIndex != TargetIndex)
        {
            if (!SaveState())
                return T("Glamourer could not read your current look, so it could not be restored afterwards.",
                         "Glamourer no pudo leer tu aspecto actual, así que no se podría devolver después.");
        }
        UseCollection(LinkFor(id));
        var error = Apply(id);
        if (error == null)
        {
            Trying = id;
            Current = id;
        }
        return error;
    }

    /// <summary>Saves the current look of your character (to restore it after trying designs on). False if Glamourer can't.</summary>
    public bool SaveState()
    {
        try
        {
            savedIndex = TargetIndex;
            savedState = plugin.Glamourer.StateBase64(savedIndex);
            savedCollection = plugin.Configuration.CollectionSwitched ? plugin.Penumbra.ForObject(0) : null;
            return savedState != null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer.GetStateBase64 failed");
            savedState = null;
            return false;
        }
    }

    public bool HasSavedState => savedState != null;

    /// <summary>Your character's current look as Glamourer's base64 (nothing is kept), or null.</summary>
    public string? SaveStateCopy()
    {
        try
        {
            return plugin.Glamourer.StateBase64(0);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer.GetStateBase64 failed");
            return null;
        }
    }

    /// <summary>Puts back the look saved before trying designs on. Returns an error, or null.</summary>
    public string? EndTry()
    {
        if (savedState is not { } state)
        {
            Trying = null;
            return null;
        }
        try
        {
            var ec = plugin.Glamourer.ApplyState(state, savedIndex);
            UseCollection(savedCollection);
            savedState = null;
            savedCollection = null;
            Trying = null;
            Current = null;
            return ec is 0 or 1 ? null : GlamourerIpc.ErrorText(ec);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer.ApplyState failed");
            return T("Glamourer is not available.", "Glamourer no está disponible.");
        }
    }

    /// <summary>
    /// Puts the look saved before trying designs on back for a moment, keeping it saved: designs tried one after
    /// another all start from it, not from the previous one. Returns an error, or null.
    /// </summary>
    public string? BackToSaved()
    {
        if (savedState is not { } state || savedIndex != TargetIndex)
            return null;
        try
        {
            var ec = plugin.Glamourer.ApplyState(state, savedIndex);
            return ec is 0 or 1 ? null : GlamourerIpc.ErrorText(ec);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer.ApplyState failed");
            return T("Glamourer is not available.", "Glamourer no está disponible.");
        }
    }

    /// <summary>Back to the game's own look (plus Glamourer automation).</summary>
    public string? Revert()
    {
        try
        {
            var ec = plugin.Glamourer.RevertToAutomation(TargetIndex);
            UseCollection(null);
            savedState = null;
            savedCollection = null;
            Trying = null;
            Current = null;
            return ec is 0 or 1 ? null : GlamourerIpc.ErrorText(ec);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer.RevertToAutomation failed");
            return T("Glamourer is not available.", "Glamourer no está disponible.");
        }
    }

    /// <summary>Applies a design to your character, mod associations included. Returns an error, or null.</summary>
    public string? Apply(Guid id)
    {
        if (!HasCharacter)
            return T("Your character is not loaded.", "Tu personaje no está cargado.");
        try
        {
            var ec = plugin.Glamourer.ApplyDesign(id, TargetIndex);
            return ec is 0 or 1 ? null : GlamourerIpc.ErrorText(ec);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer.ApplyDesign failed");
            return T("Glamourer is not available (or too old to apply designs from other plugins).",
                     "Glamourer no está disponible (o es demasiado antiguo para aplicar diseños desde otros plugins).");
        }
    }

    /// <summary>
    /// Keeps the collection your character is on now as its own: “Back to game gear” no longer changes it (when a
    /// design becomes the one of your automation). Also forgets the look saved before trying designs on.
    /// </summary>
    public void KeepCollection()
    {
        savedState = null;
        savedCollection = null;
        Trying = null;
        var cfg = plugin.Configuration;
        if (!cfg.CollectionSwitched)
            return;
        cfg.CollectionSwitched = false;
        cfg.CollectionBeforeWear = null;
        plugin.SaveConfig();
    }

    /// <summary>The collection linked to the folder of a design (null: none, or the link is broken or unknown yet).</summary>
    private (Guid Id, string Name)? LinkFor(Guid design)
    {
        if (plugin.Scanner.Latest?.Snapshot.Glamourer?.Designs.FirstOrDefault(d => d.Id == design) is not { } d)
            return null;
        return plugin.LinkedCollection(d) is { Name.Length: > 0 } link ? (link.Id, link.Name) : null;
    }

    /// <summary>
    /// Puts your character on <paramref name="target"/> (its individual assignment in Penumbra), remembering the one it
    /// had; null puts that one back. Switching needs the setting on; putting back always happens. Sets <see cref="CollectionNote"/>.
    /// </summary>
    private void UseCollection((Guid Id, string Name)? target)
    {
        CollectionNote = string.Empty;
        var cfg = plugin.Configuration;
        try
        {
            if (target is not { } t)
            {
                if (!cfg.CollectionSwitched)
                    return;
                var (back, _) = plugin.Penumbra.SetCollectionForObject(0, cfg.CollectionBeforeWear);
                if (back is not (0 or 1))
                {
                    CollectionNote = TF(" Penumbra could not put your character's collection back (error {0}).",
                                        " Penumbra no pudo devolver la colección de tu personaje (error {0}).", back);
                    return;
                }
                cfg.CollectionSwitched = false;
                cfg.CollectionBeforeWear = null;
                plugin.SaveConfig();
                plugin.Penumbra.RedrawObject(0);
                CollectionNote = T(" Your character is back on its own collection.", " Tu personaje vuelve a su propia colección.");
                return;
            }
            if (!cfg.WearLinkedCollection || plugin.Penumbra.ForObject(0)?.Id == t.Id)
                return;
            var (ec, old) = plugin.Penumbra.SetCollectionForObject(0, t.Id);
            if (ec is not (0 or 1))
            {
                CollectionNote = TF(" Penumbra could not put your character on the collection “{0}” (error {1}), so its mods may not show.",
                                    " Penumbra no pudo poner a tu personaje en la colección “{0}” (error {1}), así que sus mods pueden no verse.", t.Name, ec);
                return;
            }
            if (!cfg.CollectionSwitched)
            {
                cfg.CollectionSwitched = true;
                cfg.CollectionBeforeWear = old?.Id;
            }
            plugin.SaveConfig();
            plugin.Penumbra.RedrawObject(0);
            CollectionNote = TF(" Your character now uses the collection “{0}”, linked to its folder.",
                                " Tu personaje usa ahora la colección “{0}”, vinculada a su carpeta.", t.Name);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra.SetCollectionForObject failed");
            CollectionNote = T(" Penumbra is not available (or too old), so your character's collection did not change.",
                               " Penumbra no está disponible (o es antiguo), así que la colección de tu personaje no cambió.");
        }
    }

    /// <summary>
    /// Deletes designs in Glamourer. A copy of each (its full JSON) is kept in glamourer-backups/deleted and the step
    /// goes to the undo history. Returns how many were deleted and the first error.
    /// </summary>
    public (int Done, string? Error) Delete(IEnumerable<DesignEntry> designs)
    {
        var items = new List<ChangeItem>();
        string? error = null;
        foreach (var d in designs)
        {
            try
            {
                var json = plugin.Glamourer.Design(d.Id) ?? DiskReader.ReadDesignFile(glamourerDir, d.Id);
                if (json == null)
                {
                    error ??= T("A design no longer exists.", "Un diseño ya no existe.");
                    continue;
                }
                Directory.CreateDirectory(deletedDir);
                var copy = Path.Combine(deletedDir, $"{d.Id}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                AtomicFile.WriteAllText(copy, json.ToString(Formatting.Indented));
                var ec = plugin.Glamourer.Delete(d.Id);
                if (ec != 0)
                {
                    error ??= GlamourerIpc.ErrorText(ec);
                    continue;
                }
                items.Add(new ChangeItem { Dir = d.Id.ToString(), Name = d.Path, From = copy });
                if (Trying == d.Id)
                    Trying = null;
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Mod Curator could not delete a design");
                error ??= T("Glamourer is not available (or too old to delete designs from other plugins).",
                            "Glamourer no está disponible (o es demasiado antiguo para borrar diseños desde otros plugins).");
            }
        }
        plugin.History.Push(ChangeKind.DesignDelete, items);
        if (items.Count > 0)
            plugin.Scanner.Request(500);
        return (items.Count, error);
    }

    /// <summary>
    /// Undoes a delete: creates each design again from its copy, in the same folder and with the same name. Glamourer
    /// gives it a new id, so its thumbnail and favourite mark move to the new one.
    /// </summary>
    public (int Done, string? Error) Restore(ChangeStep step, out List<ChangeItem> failed)
    {
        failed = new List<ChangeItem>();
        var done = 0;
        string? error = null;
        foreach (var it in step.Items)
        {
            try
            {
                // Only the copies Mod Curator made: the path comes from a file on disk (undo-history.json).
                if (!SafePath.IsInside(deletedDir, it.From) || !File.Exists(it.From))
                {
                    error ??= T("The copy of a deleted design is missing.", "Falta la copia de un diseño borrado.");
                    continue;
                }
                var (ec, id) = plugin.Glamourer.Add(File.ReadAllText(it.From), it.Name);
                if (ec != 0)
                {
                    error ??= GlamourerIpc.ErrorText(ec);
                    failed.Add(it);
                    continue;
                }
                done++;
                if (Guid.TryParse(it.Dir, out var old))
                {
                    plugin.Thumbnails.Rename(old, id);
                    if (plugin.Configuration.FavoriteDesigns.Remove(old))
                        plugin.Configuration.FavoriteDesigns.Add(id);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Mod Curator could not restore a design");
                failed.Add(it);
                error ??= T("Glamourer is not available.", "Glamourer no está disponible.");
            }
        }
        plugin.SaveConfig();
        plugin.Scanner.Request(500);
        return (done, error);
    }
}
