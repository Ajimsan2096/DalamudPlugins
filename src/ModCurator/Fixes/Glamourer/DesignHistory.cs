using System;
using System.Collections.Generic;
using System.Linq;
using ModCurator.Data;
using Newtonsoft.Json.Linq;

namespace ModCurator.Fixes;

/// <summary>What the undo history keeps of design changes, and the edits that undo them.</summary>
public static class DesignHistory
{
    /// <summary>What to remember of a batch so it can be undone.</summary>
    public static List<ChangeItem> Items(List<DesignEdit> edits, ChangeKind kind) => kind switch
    {
        ChangeKind.DesignMods => edits.SelectMany(e => e.Removed.Select(m => new ChangeItem { Dir = e.Id.ToString(), From = m.ToString(Newtonsoft.Json.Formatting.None) })).ToList(),
        ChangeKind.DesignRename => edits.Select(e => new ChangeItem { Dir = e.Id.ToString(), Name = e.OldName, From = e.OldName, To = e.Name ?? string.Empty }).ToList(),
        _ => edits.Select(e => new ChangeItem { Dir = e.Id.ToString(), Name = e.OldName, From = e.OldFolder, To = e.Folder ?? string.Empty }).ToList(),
    };

    /// <summary>Edits that undo a step, given where each design is now.</summary>
    public static List<DesignEdit> UndoEdits(ChangeStep step, Func<Guid, DesignEntry?> find)
    {
        var edits = new List<DesignEdit>();
        foreach (var it in step.Items)
        {
            if (!Guid.TryParse(it.Dir, out var id) || find(id) is not { } d)
                continue;
            switch (step.Kind)
            {
                case ChangeKind.DesignMove:
                    edits.Add(new DesignEdit { Id = id, Leaf = d.Leaf, Folder = it.From });
                    break;
                case ChangeKind.DesignRename:
                    edits.Add(new DesignEdit { Id = id, Leaf = d.Leaf, Name = it.From });
                    break;
                case ChangeKind.DesignMods:
                    var edit = edits.FirstOrDefault(e => e.Id == id) ?? new DesignEdit { Id = id, Leaf = d.Leaf };
                    if (!edits.Contains(edit))
                        edits.Add(edit);
                    edit.AddMods.Add(JObject.Parse(it.From));
                    break;
            }
        }
        return edits;
    }
}
