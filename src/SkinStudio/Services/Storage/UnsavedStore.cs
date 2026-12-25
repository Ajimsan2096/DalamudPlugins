using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Security;
using Newtonsoft.Json.Linq;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>
/// Keeps a copy of layers that were not saved in a mod when another project takes their place. Each copy is a folder
/// like a saved mod's, without its textures.
/// </summary>
internal sealed class UnsavedStore
{
    public const int Copies = 5;

    private readonly string root;
    private readonly object gate = new();
    private Task task = Task.CompletedTask;

    public UnsavedStore(string root) => this.root = Path.GetFullPath(root);

    public Task Done
    {
        get
        {
            lock (gate)
                return task;
        }
    }

    public string FolderOf(SavedProject copy) => Path.Combine(root, copy.Folder);

    public List<SavedProject> Find() => ProjectFile.Find(root).Where(p => !p.Folder.EndsWith(".tmp", StringComparison.Ordinal)).ToList();

    /// <summary>Writes the copy in the background. The layers are the state to keep: nobody else may change them.</summary>
    public Task<bool> Keep(IReadOnlyList<Layer> layers, SavedBody? body, ProjectName project, string author)
    {
        lock (gate)
        {
            var next = After(task, () => Write(layers, body, project, author));
            task = next;
            return next;
        }
    }

    private static async Task<bool> After(Task before, Func<bool> work)
    {
        await before.ConfigureAwait(false);
        return await Task.Run(work).ConfigureAwait(false);
    }

    private bool Write(IReadOnlyList<Layer> layers, SavedBody? body, ProjectName project, string author)
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var name = stamp;
            for (var n = 2; Directory.Exists(Path.Combine(root, name)); n++)
                name = $"{stamp}-{n}";
            var tmp = Path.Combine(root, name + ".tmp");
            ProjectWriter.Write(tmp, layers, body);
            AtomicFile.WriteAllText(Path.Combine(tmp, "meta.json"), new JObject { ["Name"] = project.Name, ["Author"] = author, ["SavedIn"] = project.Folder }.ToString());
            Directory.Move(tmp, Path.Combine(root, name));
            DiagLog.Info($"Body Studio: {layers.Count} layer(s) that were not saved are kept in {name}");
            return true;
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not keep a copy of the layers that were not saved");
            return false;
        }
    }

    /// <summary>Leaves the latest copies, and any that the open layers take a picture from. For the start, when nothing can be undone.</summary>
    public void Tidy(IEnumerable<Layer> layers)
    {
        try
        {
            if (!Directory.Exists(root))
                return;
            var pictures = layers.Select(l => l.ImagePath).ToList();
            var keep = Find().Take(Copies).Select(p => p.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in Directory.GetDirectories(root))
                if (!keep.Contains(Path.GetFileName(dir)) && !pictures.Any(p => p.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                    Directory.Delete(dir, true);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: could not tidy the copies of layers that were not saved");
        }
    }
}
