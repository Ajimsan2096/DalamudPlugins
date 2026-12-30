using System;
using System.Collections.Generic;

namespace SkinStudio.Body;

/// <summary>A mod saved with Body Studio, and the layers painted on it.</summary>
public sealed record SavedMod(string Folder, IReadOnlySet<Guid> Layers);

/// <summary>The project being edited: its layers, and the folders saving it writes to.</summary>
public sealed record ProjectIdentity(IReadOnlySet<Guid> Layers, IReadOnlySet<string> Folders)
{
    /// <summary>Whether a saved mod is this project as it was: its painting must not be taken for clean skin.</summary>
    public bool Replaces(SavedMod mod) => Folders.Contains(mod.Folder) || mod.Layers.Overlaps(Layers);
}
