using System;
using System.Collections.Generic;
using System.IO;
using SkinStudio.Body;

namespace SkinStudio.Services;

/// <summary>
/// <see cref="IGameFiles"/> for the game: a snapshot of the files your character uses (taken from Penumbra on the
/// framework thread), Penumbra's resolver for anything else, and disk or game data for the bytes.
/// </summary>
internal sealed class GameFiles : IGameFiles
{
    private readonly Dictionary<string, string> loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string> resolve;

    public GameFiles(Dictionary<string, HashSet<string>>? resources, Func<string, string> resolve)
    {
        this.resolve = resolve;
        if (resources == null)
            return;
        foreach (var (actual, games) in resources)
            foreach (var game in games)
                loaded[game.ToLowerInvariant()] = StripPrefix(actual);
    }

    public IReadOnlyDictionary<string, string> Loaded => loaded;

    public string Resolve(string gamePath)
    {
        try
        {
            var r = resolve(gamePath);
            return string.IsNullOrEmpty(r) ? gamePath : StripPrefix(r);
        }
        catch
        {
            return gamePath;
        }
    }

    public byte[]? Read(string source)
    {
        if (Path.IsPathRooted(source))
            return File.Exists(source) ? File.ReadAllBytes(source) : null;
        try
        {
            return Plugin.Data.GetFile(source)?.Data;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Penumbra marks some paths with "|…|" in front; the file is what follows.</summary>
    private static string StripPrefix(string path)
    {
        if (path.StartsWith('|'))
        {
            var end = path.IndexOf('|', 1);
            if (end > 0)
                return path[(end + 1)..];
        }
        return path;
    }
}
