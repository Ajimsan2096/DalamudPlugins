using System;
using System.Collections.Generic;

namespace SkinStudio.Ipc;

/// <summary>Turns mods off for a moment in a collection. The user's own settings are not touched.</summary>
public interface IModSwitch
{
    /// <summary>The folders of the mods that are on, and whether another plugin has them set for a while.</summary>
    IReadOnlyList<(string Folder, bool Temporary)> EnabledMods(Guid collection);

    int TurnOff(Guid collection, string folder);

    int TurnBack(Guid collection, string folder);
}
