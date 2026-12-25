using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DalamudPlugins.Shared.Security;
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
    private readonly List<(string Game, string Target, string File)> staged = new();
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
        var target = TargetOf(gamePath);
        var file = Path.Combine(staging, count++ + Path.GetExtension(gamePath));
        staged.RemoveAll(s => string.Equals(s.Target, target, StringComparison.OrdinalIgnoreCase));
        staged.Add((gamePath, target, file));
        return file;
    }

    /// <summary>Puts the new files in place, then the mod's own two, and last removes what the previous save left.</summary>
    public void Commit(JObject meta)
    {
        var before = FilesOf(dir);
        foreach (var (_, target, file) in staged)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(file, target, true);
        }
        AtomicFile.WriteAllText(Path.Combine(dir, "default_mod.json"), new JObject
        {
            ["Name"] = string.Empty,
            ["Priority"] = 0,
            ["Files"] = JObject.FromObject(staged.ToDictionary(s => s.Game, s => s.Game.Replace('/', '\\'))),
            ["FileSwaps"] = new JObject(),
            ["Manipulations"] = new JArray(),
        }.ToString(Formatting.Indented));
        AtomicFile.WriteAllText(Path.Combine(dir, "meta.json"), meta.ToString(Formatting.Indented));
        done = true;
        foreach (var old in before)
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
                ? files.Properties().Select(p => p.Value.ToString()).ToList()
                : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            DiagLog.Debug(ex, "Body Studio: could not read the files of the last save");
            return new();
        }
    }

    /// <summary>A file's place in the mod. The project's folder is not one: nothing of the game goes there.</summary>
    private string TargetOf(string path)
    {
        var file = ModFolder.FileFor(dir, path);
        return SafePath.IsInside(Path.Combine(dir, ProjectFile.Folder), file) ? throw new InvalidDataException($"not a file of the game: {path}") : file;
    }

    /// <summary>Removes a file of the previous save that this one doesn't have. The list may come from someone else's mod.</summary>
    private void Remove(string relative)
    {
        try
        {
            var file = TargetOf(relative);
            if (staged.Any(s => string.Equals(s.Target, file, StringComparison.OrdinalIgnoreCase)))
                return;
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
