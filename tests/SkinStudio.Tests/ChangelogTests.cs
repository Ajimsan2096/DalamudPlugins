using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>What's new after an update: which versions are shown, and the changelog file itself.</summary>
public static class ChangelogTests
{
    public static void Run()
    {
        var json = """
        [
          { "Version": "0.9.16", "Changes": { "en": ["old"] } },
          { "Version": "0.10.0", "Changes": { "en": ["ten"], "es": ["diez"] } },
          { "Version": "0.10.1", "Changes": { "en": ["fix"] } },
          { "Version": "0.11.0", "Changes": { "en": ["eleven"] } },
          { "Version": "nonsense", "Changes": { "en": ["?"] } }
        ]
        """;
        var all = Changelog.Parse(json);
        Check(all.Select(e => e.Version).SequenceEqual(new[] { "0.11.0", "0.10.1", "0.10.0", "0.9.16" }), "changelog: newest first, by number (0.10 after 0.9)");
        var skipped = Changelog.Since(all, "0.9.16", "0.11.0");
        Check(skipped.Select(e => e.Version).SequenceEqual(new[] { "0.11.0", "0.10.1", "0.10.0" }), "changelog: several skipped updates are shown together");
        Check(Changelog.Since(all, "0.10.1", "0.10.1").Count == 0 && Changelog.Since(all, "0.11.0", "0.10.0").Count == 0, "changelog: nothing when not updated (or going back)");
        Check(Changelog.Since(all, "0.10.0", "0.10.1").Single().Version == "0.10.1", "changelog: one update, one version");
        Check(Changelog.Since(all, "0.10.0", "0.10.1.0").Count == 1, "changelog: the assembly's four numbers read as three");
        Check(all.First(e => e.Version == "0.10.0").In("es")[0] == "diez" && all.First(e => e.Version == "0.10.1").In("ja")[0] == "fix",
              "changelog: in your language, English when not translated");
        Check(Changelog.LastSeen("", usedBefore: false) == null && Changelog.LastSeen("", true) == Changelog.Before && Changelog.LastSeen("0.10.0", true) == "0.10.0",
              "changelog: a new install sees nothing; someone who used it before sees what came after");

        // The real changelog: readable, and with the plugin's version in every language.
        var root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "src", "SkinStudio", "Changelog.json")))
            root = Path.GetDirectoryName(root);
        Check(root != null, "changelog: the file is found");
        if (root == null)
            return;
        var real = Changelog.Parse(File.ReadAllText(Path.Combine(root, "src", "SkinStudio", "Changelog.json")));
        var csproj = File.ReadAllText(Path.Combine(root, "src", "SkinStudio", "SkinStudio.csproj"));
        var version = Regex.Match(csproj, "<Version>([^<]+)</Version>").Groups[1].Value;
        var current = real.FirstOrDefault(e => Changelog.TryVersion(e.Version) == Changelog.TryVersion(version));
        Check(current != null, $"changelog: the plugin's version {version} has its changes (add them to Changelog.json)");
        Check(real.All(e => new[] { "en", "es", "de", "fr", "ja" }.All(l => e.Changes.TryGetValue(l, out var c) && c.Count == e.Changes["en"].Count && c.All(x => x.Trim().Length > 0))),
              "changelog: every version in the five languages, the same number of changes in each");
        Check(real.Count == real.Select(e => Changelog.TryVersion(e.Version)).Distinct().Count(), "changelog: no version twice");
    }
}
