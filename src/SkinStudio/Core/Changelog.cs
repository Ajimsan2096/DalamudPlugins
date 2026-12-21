using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace SkinStudio.Core;

/// <summary>
/// The changes of each version (<c>Changelog.json</c>, embedded in the plugin; <c>scripts/update_repo.py</c> also puts the
/// newest one in repo.json for the plugin installer). After an update the window shows every version newer than the
/// one last seen, together, newest first. No Dalamud, so it has tests.
/// </summary>
public static class Changelog
{
    /// <summary>One version: its number, date and the changes in each language ("en", "es", "de", "fr", "ja").</summary>
    public sealed class Entry
    {
        public string Version { get; set; } = string.Empty;
        public string Date { get; set; } = string.Empty;
        public Dictionary<string, List<string>> Changes { get; set; } = new();

        /// <summary>The changes in a language, English when it has none in that one.</summary>
        public IReadOnlyList<string> In(string language) =>
            Changes.TryGetValue(language, out var list) && list.Count > 0 ? list
            : Changes.TryGetValue("en", out var en) ? en : (IReadOnlyList<string>)Array.Empty<string>();
    }

    /// <summary>
    /// The last version before the changelog existed. Someone who used the plugin then, and so has no version saved,
    /// is shown everything after it.
    /// </summary>
    public const string Before = "0.12.1";

    /// <summary>The versions in a changelog file, newest first (unreadable versions left out).</summary>
    public static List<Entry> Parse(string json) =>
        (JsonConvert.DeserializeObject<List<Entry>>(json) ?? new List<Entry>())
        .Where(e => TryVersion(e.Version) != null)
        .OrderByDescending(e => TryVersion(e.Version))
        .ToList();

    /// <summary>
    /// What to show after an update: the versions newer than <paramref name="lastSeen"/> and not newer than
    /// <paramref name="current"/>, newest first. Nothing when <paramref name="lastSeen"/> is this version or newer, or
    /// unreadable.
    /// </summary>
    public static List<Entry> Since(IEnumerable<Entry> entries, string lastSeen, string current)
    {
        if (TryVersion(lastSeen) is not { } last || TryVersion(current) is not { } now || last >= now)
            return new List<Entry>();
        return entries.Where(e => TryVersion(e.Version) is { } v && v > last && v <= now)
                      .OrderByDescending(e => TryVersion(e.Version))
                      .ToList();
    }

    /// <summary>
    /// The version to compare with when the plugin starts: the one saved, or <see cref="Before"/> for someone who
    /// already used the plugin before the changelog existed, or null for a new install (nothing to show: the guided
    /// tour welcomes them).
    /// </summary>
    public static string? LastSeen(string saved, bool usedBefore) =>
        saved.Length > 0 ? saved : usedBefore ? Before : null;

    /// <summary>A version as three numbers (major.minor.patch), so 0.10.0 comes after 0.9.16; null when unreadable.</summary>
    public static Version? TryVersion(string text)
    {
        if (!System.Version.TryParse(text.Trim(), out var v))
            return null;
        return new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
    }
}
