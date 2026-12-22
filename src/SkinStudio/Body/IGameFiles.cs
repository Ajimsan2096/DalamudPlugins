using System.Collections.Generic;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Body;

public interface IGameFiles
{
    IReadOnlyDictionary<string, string> Loaded { get; }

    string Resolve(string gamePath);

    byte[]? Read(string source);

    RgbaImage? Picture(string source) => null;
}
