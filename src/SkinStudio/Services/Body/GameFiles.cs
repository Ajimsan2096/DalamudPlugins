using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private readonly Func<string, bool> ours;
    private readonly IReadOnlyDictionary<string, string> before;

    /// <param name="resources">What your character uses now: actual file → the game paths it stands for.</param>
    /// <param name="resolve">Penumbra's resolver for your character.</param>
    /// <param name="ours">
    /// True for files Body Studio wrote itself (the live preview's painted textures): never read as the skin's own,
    /// or every tattoo would be painted into the "original" texture and stay there even after its layer is removed.
    /// </param>
    /// <param name="before">Game path → the file the previous reading used, for when only our own file is known.</param>
    public GameFiles(Dictionary<string, HashSet<string>>? resources, Func<string, string> resolve,
                     Func<string, bool>? ours = null, IReadOnlyDictionary<string, string>? before = null)
    {
        this.resolve = resolve;
        this.ours = ours ?? (_ => false);
        this.before = before ?? new Dictionary<string, string>();
        if (resources == null)
            return;
        foreach (var (actual, games) in resources)
        {
            var file = StripPrefix(actual);
            if (this.ours(file))
            {
                // Our own model or material (the split face): the character still uses that path, with its own file.
                foreach (var game in games.Where(g => g.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) || g.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase)))
                    loaded.TryAdd(game.ToLowerInvariant(), Resolve(game));
                continue;
            }
            foreach (var game in games)
                loaded[game.ToLowerInvariant()] = file;
        }
    }

    public IReadOnlyDictionary<string, string> Loaded => loaded;

    public string Resolve(string gamePath)
    {
        try
        {
            var r = resolve(gamePath);
            var file = string.IsNullOrEmpty(r) ? gamePath : StripPrefix(r);
            if (!ours(file))
                return file;
            return before.TryGetValue(gamePath.ToLowerInvariant(), out var old) && !ours(old) ? old : gamePath;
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
