using DalamudPlugins.Shared.Security;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace ModCurator.Fixes;

/// <summary>
/// Results of looking inside hair masks (share of pixels that take the hair colour), keyed by file, size and date,
/// so a texture is only looked at again when it changes. Saved next to the plugin's configuration.
/// </summary>
public static class HairChecks
{
    /// <summary>Stored for textures Penumbra could not read.</summary>
    public const double Failed = -1;

    private static readonly ConcurrentDictionary<string, double> Results = new(StringComparer.OrdinalIgnoreCase);
    private static string file = string.Empty;

    public static void Load(string path)
    {
        file = path;
        try
        {
            if (File.Exists(path) && JsonConvert.DeserializeObject<Dictionary<string, double>>(File.ReadAllText(path)) is { } d)
                foreach (var (k, v) in d)
                    Results[k] = v;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not read hair checks");
        }
    }

    public static void Save()
    {
        if (file.Length == 0)
            return;
        try
        {
            AtomicFile.WriteAllText(file, JsonConvert.SerializeObject(new Dictionary<string, double>(Results)));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not save hair checks");
        }
    }

    private static string? Key(string fullPath)
    {
        try
        {
            var f = new FileInfo(fullPath);
            return f.Exists ? $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}" : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Share of lit pixels of a mask, <see cref="Failed"/>, or null when it was not looked at yet (or the file is missing).</summary>
    public static double? Get(string fullPath) => Key(fullPath) is { } k && Results.TryGetValue(k, out var v) ? v : null;

    public static void Set(string fullPath, double value)
    {
        if (Key(fullPath) is { } k)
            Results[k] = value;
    }

    public static bool Exists(string fullPath) => Key(fullPath) != null;

    private static readonly ConcurrentDictionary<string, string> Errors = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why a texture could not be checked (kept until the texture changes or the game restarts).</summary>
    public static void SetError(string fullPath, string message)
    {
        if (Key(fullPath) is { } k)
            Errors[k] = message;
        Set(fullPath, Failed);
    }

    /// <summary>How many textures could not be checked.</summary>
    public static int FailedCount => Results.Values.Count(v => v == Failed);

    /// <summary>Forgets the failed checks, so the next check tries those textures again.</summary>
    public static void ClearFailed()
    {
        foreach (var (k, v) in Results)
            if (v == Failed)
                Results.TryRemove(k, out _);
        Errors.Clear();
        Save();
    }

    public static string? Error(string fullPath) => Key(fullPath) is { } k && Errors.TryGetValue(k, out var e) ? e : null;
}
