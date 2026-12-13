using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;

namespace ModCurator;

public sealed partial class Plugin
{
    /// <summary>The Penumbra collection the pictures of a design folder are taken with (see Configuration.FolderCollections).</summary>
    public (string Folder, Guid Id, string Name)? LinkedCollection(string folder)
    {
        if (CollectionLinks.For(folder, Configuration.FolderCollections) is not { } link)
            return null;
        var (linked, id) = link;
        // A collection deleted in Penumbra: the link is kept (it may come back) but not used.
        var collections = Scanner.Latest?.Snapshot.Penumbra?.Collections;
        if (collections == null)
            return (linked, id, string.Empty);
        return collections.FirstOrDefault(c => c.Id == id) is { } c ? (linked, id, c.Name) : null;
    }

    public (string Folder, Guid Id, string Name)? LinkedCollection(DesignEntry design) => LinkedCollection(design.Folder);

    /// <summary>
    /// The collection the pictures of a design are taken with: the one linked to its folder (Linked). With no link,
    /// while the wardrobe has your character on a linked collection, the one it had before, so the picture shows your
    /// own mods and not those of the last design worn. Null: the collection your character uses now.
    /// </summary>
    public (Guid Id, string Name, bool Linked)? PictureCollection(DesignEntry design)
    {
        if (LinkedCollection(design) is { } link)
            return (link.Id, link.Name, true);
        if (!Configuration.CollectionSwitched)
            return null;
        try
        {
            var home = Configuration.CollectionBeforeWear is { } before
                ? ((Guid, string)?)(before, Penumbra.Collections().GetValueOrDefault(before) ?? string.Empty)
                : Penumbra.Assigned(Ipc.PenumbraIpc.CollectionYourself) ?? Penumbra.Assigned(Ipc.PenumbraIpc.CollectionDefault);
            return home is { } h ? (h.Item1, h.Item2, false) : null;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Penumbra did not say which collection is your own");
            return null;
        }
    }

    /// <summary>The link of a folder points to a collection that no longer exists.</summary>
    public bool LinkBroken(string folder) =>
        CollectionLinks.For(folder, Configuration.FolderCollections) is { } link
        && Scanner.Latest?.Snapshot.Penumbra?.Collections is { } collections && collections.All(c => c.Id != link.Collection);

    /// <summary>
    /// The picture was taken with another collection than the one its folder is linked to now (or with a linked one,
    /// and the link is gone). Your own pictures don't count.
    /// </summary>
    public bool PictureCollectionChanged(DesignEntry design)
    {
        if (!Thumbnails.Has(design.Id) || Thumbnails.IsCustom(design.Id))
            return false;
        var now = LinkedCollection(design)?.Id ?? Guid.Empty;
        var taken = Configuration.PictureCollections.GetValueOrDefault(design.Id);
        return now != taken;
    }

    /// <summary>Remembers which collection a picture was taken with (saved with the settings at the end of a run).</summary>
    public void PictureTakenWith(Guid design, Guid? collection)
    {
        if (collection is { } c && c != Guid.Empty)
            Configuration.PictureCollections[design] = c;
        else
            Configuration.PictureCollections.Remove(design);
    }
}
