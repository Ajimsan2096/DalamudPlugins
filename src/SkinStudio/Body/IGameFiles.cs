using System.Collections.Generic;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Body;

/// <summary>Where the loader gets files from: your character's files in Penumbra and the game's data.</summary>
public interface IGameFiles
{
    /// <summary>Game paths of the files your character uses now, each with the file that is actually used.</summary>
    IReadOnlyDictionary<string, string> Loaded { get; }

    /// <summary>The file your character's collection uses for a game path (itself when nothing replaces it).</summary>
    string Resolve(string gamePath);

    /// <summary>Reads a file: a disk path, or a game path from the game's data. Null when it does not exist.</summary>
    byte[]? Read(string source);

    /// <summary>A texture already in memory, not in a file (the split face's); null for everything else.</summary>
    RgbaImage? Picture(string source) => null;
}
