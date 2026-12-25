using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkinStudio.Body;

namespace SkinStudio.Services;

internal sealed class GameFiles : IGameFiles
{
    private readonly Dictionary<string, string> loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, string> resolve;
    private readonly Func<string, bool> ours;
    private readonly IReadOnlyDictionary<string, string> before;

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
                foreach (var game in games.Where(g => g.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) || g.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase)))
                    loaded.TryAdd(game.ToLowerInvariant(), Resolve(game));
                continue;
            }
            foreach (var game in games)
                loaded[game.ToLowerInvariant()] = file;
        }
    }

    public IReadOnlyDictionary<string, string> Loaded => loaded;

    /// <summary>A file of ours that still covers one nobody knows, or null when everything under ours was found.</summary>
    public string? Covering { get; private set; }

    public string Resolve(string gamePath)
    {
        try
        {
            var r = resolve(gamePath);
            var file = string.IsNullOrEmpty(r) ? gamePath : StripPrefix(r);
            if (!ours(file))
                return file;
            if (before.TryGetValue(gamePath.ToLowerInvariant(), out var old) && !ours(old))
                return old;
            Covering ??= file;
            return gamePath;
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
