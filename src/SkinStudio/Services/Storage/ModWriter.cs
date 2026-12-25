using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkinStudio.Services;

/// <summary>
/// Writes the files of a mod. They are made apart and only take the place of the old ones once all are ready: if
/// something fails before that, the mod saved last time stays as it was.
/// </summary>
internal sealed class ModWriter : IDisposable
{
    private readonly string dir, staging;
    private readonly bool made;
    private readonly List<(string Game, string Relative, string File)> staged = new();
    private int count;
    private bool done;

    public ModWriter(string dir)
    {
        this.dir = Path.GetFullPath(dir);
        staging = Path.Combine(this.dir, ProjectFile.Folder, "new");
        made = !Directory.Exists(this.dir);
        if (Directory.Exists(staging))
            Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
    }

    /// <summary>Where to write the file that will stand for a game path.</summary>
    public string Stage(string gamePath)
    {
        var relative = gamePath.Replace('/', Path.DirectorySeparatorChar);
        if (!Inside(relative))
            throw new InvalidOperationException($"not a game path: {gamePath}");
        var file = Path.Combine(staging, count++ + Path.GetExtension(gamePath));
        staged.RemoveAll(s => string.Equals(s.Relative, relative, StringComparison.OrdinalIgnoreCase));
        staged.Add((gamePath, relative, file));
        return file;
    }

    /// <summary>Puts the new files in place, then the mod's own two, and last removes what the previous save left.</summary>
    public void Commit(JObject meta)
    {
        var before = FilesOf(dir);
        foreach (var (_, relative, file) in staged)
        {
            var target = Path.Combine(dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(file, target, true);
        }
        SafeFile.WriteText(Path.Combine(dir, "default_mod.json"), new JObject
        {
            ["Name"] = string.Empty,
            ["Priority"] = 0,
            ["Files"] = JObject.FromObject(staged.ToDictionary(s => s.Game, s => s.Relative.Replace(Path.DirectorySeparatorChar, '\\'))),
            ["FileSwaps"] = new JObject(),
            ["Manipulations"] = new JArray(),
        }.ToString(Formatting.Indented));
        SafeFile.WriteText(Path.Combine(dir, "meta.json"), meta.ToString(Formatting.Indented));
        done = true;
        var now = staged.Select(s => s.Relative).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in before.Where(f => !now.Contains(f)))
            Remove(old);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            if (made && !done && !File.Exists(Path.Combine(dir, "default_mod.json")))
                Directory.Delete(dir, true);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not remove the unfinished files of a save");
        }
    }

    private static List<string> FilesOf(string dir)
    {
        try
        {
            var file = Path.Combine(dir, "default_mod.json");
            return File.Exists(file) && JObject.Parse(File.ReadAllText(file))["Files"] is JObject files
                ? files.Properties().Select(p => p.Value.ToString().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)).ToList()
                : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            DiagLog.Debug(ex, "Body Studio: could not read the files of the last save");
            return new();
        }
    }

    /// <summary>Whether a path stays in the folder where the game's files go: the mod may come from someone else.</summary>
    private bool Inside(string relative)
    {
        var chara = Path.Combine(dir, "chara") + Path.DirectorySeparatorChar;
        return !Path.IsPathRooted(relative) && Path.GetFullPath(Path.Combine(dir, relative)).StartsWith(chara, StringComparison.OrdinalIgnoreCase);
    }

    private void Remove(string relative)
    {
        try
        {
            if (!Inside(relative))
                return;
            var file = Path.GetFullPath(Path.Combine(dir, relative));
            File.Delete(file);
            for (var folder = Path.GetDirectoryName(file); folder != null && folder.Length > dir.Length && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder))
                Directory.Delete(folder);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, $"Body Studio: could not remove {relative} of the last save");
        }
    }
}
