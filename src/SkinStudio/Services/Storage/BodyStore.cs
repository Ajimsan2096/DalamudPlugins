using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Security;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>A body that was read some time, to choose it or look for a layout in it. Its model is only opened to use it.</summary>
public sealed record KnownBody(string File, string Name, string Model, List<(string Key, List<BodySlot> Slots, UvLayout Layout)> Skins, int Triangles, DateTime Used)
{
    public bool Has(UvLayout layout) => Skins.Any(s => s.Layout.Same(layout));
}

/// <summary>
/// The models of the bodies that were read, in the plugin's own folder. They are other people's work: they never leave it.
/// </summary>
internal sealed class BodyStore
{
    public const int Most = 16;
    private const string Extension = ".body";

    private readonly string folder;
    private readonly object gate = new();
    private Task task;
    private volatile IReadOnlyList<KnownBody> bodies = Array.Empty<KnownBody>();

    public BodyStore(string folder)
    {
        this.folder = folder;
        task = Task.Run(Read);
    }

    /// <summary>Those known so far, the last used first.</summary>
    public IReadOnlyList<KnownBody> Bodies => bodies;

    public Task Done
    {
        get
        {
            lock (gate)
                return task;
        }
    }

    /// <summary>Keeps the body, in the place of an earlier reading of the same one.</summary>
    public Task Keep(BodyShape shape)
    {
        lock (gate)
            return task = task.ContinueWith(_ => Write(shape), TaskScheduler.Default);
    }

    public BodyShape? Load(KnownBody body)
    {
        try
        {
            return BodyShape.FromBytes(File.ReadAllBytes(body.File));
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not open a body that was read before");
            return null;
        }
    }

    /// <summary>The body with that layout, better if it is of that race and gender. With <paramref name="onlyModel"/>, it has to be.</summary>
    public KnownBody? Find(UvLayout layout, string model, bool onlyModel = false) =>
        bodies.Where(b => b.Has(layout) && (!onlyModel || Same(b.Model, model))).OrderByDescending(b => Same(b.Model, model)).FirstOrDefault();

    /// <summary>The body whose skin has that name: for layers of projects that don't say how it was laid out.</summary>
    public KnownBody? Named(string key) => bodies.FirstOrDefault(b => b.Skins.Any(s => s.Key == key));

    /// <summary>The body with exactly that layout: for a layer that came back with an undo, when its body was already forgotten by the project.</summary>
    public (KnownBody Body, string Skin)? Exactly(string layout) =>
        bodies.SelectMany(b => b.Skins.Where(s => s.Layout.Id == layout).Select(s => ((KnownBody, string)?)(b, s.Key))).FirstOrDefault();

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void Read()
    {
        var found = new List<KnownBody>();
        try
        {
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, "*" + Extension))
                    try
                    {
                        found.Add(Known(file, BodyShape.FromBytes(File.ReadAllBytes(file)), File.GetLastWriteTimeUtc(file)));
                    }
                    catch (Exception ex)
                    {
                        DiagLog.Debug(ex, "Body Studio: a body that was read before is damaged");
                        File.Delete(file);
                    }
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not look at the bodies that were read before");
        }
        bodies = found.OrderByDescending(b => b.Used).ToList();
    }

    private static KnownBody Known(string file, BodyShape s, DateTime used) =>
        new(file, s.Name, s.Model, s.Skins.Select(k => (k.Key, k.Slots, k.Layout)).ToList(), s.Triangles, used);

    private void Write(BodyShape shape)
    {
        try
        {
            if (shape.Skins.Count == 0 || shape.Model.Length == 0)
                return;
            var before = bodies.FirstOrDefault(b => Same(b.Model, shape.Model) && Same(b.Name, shape.Name) && shape.Skins.Where(s => s.OfBody).All(s => b.Has(s.Layout)));
            var now = DateTime.UtcNow;
            var file = before?.File ?? Path.Combine(folder, $"{Guid.NewGuid():N}{Extension}");
            // With less of the body to be seen, under some clothes, the one there was is better.
            var known = before != null && shape.Triangles < before.Triangles * 0.9 ? before with { Used = now } : Known(file, shape, now);
            Directory.CreateDirectory(folder);
            if (ReferenceEquals(known.Skins, before?.Skins))
                File.SetLastWriteTimeUtc(file, now);
            else
                AtomicFile.WriteAllBytes(file, shape.ToBytes());
            var all = bodies.Where(b => b.File != file).Prepend(known).ToList();
            foreach (var old in all.Skip(Most))
                File.Delete(old.File);
            bodies = all.Take(Most).ToList();
        }
        catch (Exception ex)
        {
            DiagLog.Warning(ex, "Body Studio: could not keep the shape of the body");
        }
    }
}
