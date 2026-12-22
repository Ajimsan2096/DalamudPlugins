using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

public sealed class TextureJob
{
    public required SkinTexture Texture { get; init; }
    public required LayerKind Kind { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    public required List<Layer> Layers { get; init; }
    public List<BakeSurface>? Body { get; init; }

    public static List<TextureJob> Plan(IEnumerable<SkinGroup> groups, IReadOnlyList<Layer> layers)
    {
        var jobs = new Dictionary<string, TextureJob>(StringComparer.OrdinalIgnoreCase);
        var groupsOf = new Dictionary<string, List<SkinGroup>>(StringComparer.OrdinalIgnoreCase);
        var all = groups.ToList();
        var bodySkins = all.Where(g => !IsFacePaint(g)).ToList();
        var body = bodySkins.SelectMany(g => g.Surfaces).ToList();
        foreach (var g in all)
            foreach (var kind in new[] { LayerKind.Color, LayerKind.Normal, LayerKind.Mask })
            {
                var tex = g.TextureFor(kind);
                if (tex == null)
                    continue;
                if (!jobs.TryGetValue(tex.GamePath, out var job))
                {
                    jobs[tex.GamePath] = job = new TextureJob { Texture = tex, Kind = kind, Surfaces = new(), Layers = new(), Body = body };
                    groupsOf[tex.GamePath] = new List<SkinGroup>();
                }
                job.Surfaces.AddRange(g.Surfaces);
                groupsOf[tex.GamePath].Add(g);
            }
        var expanded = WithInkRelief(Symmetry.Expand(layers.Where(l => !l.IsGuide))).Where(l => l.Visible && l.Image != null).ToList();
        var hasFace = all.Any(g => g.IsFace);
        var onFace = new Dictionary<Layer, bool>(ReferenceEqualityComparer.Instance);
        foreach (var (path, job) in jobs)
            job.Layers.AddRange(expanded.Where(l => l.Kind == job.Kind &&
                                                   (l.Mode == PlacementMode.Projected
                                                       ? groupsOf[path].Any(g => Reaches(l, g, hasFace, bodySkins, onFace))
                                                       : groupsOf[path].Any(g => g.Key == l.GroupKey))));
        return jobs.Values.Where(j => j.Layers.Count > 0).ToList();
    }

    private static bool Reaches(Layer l, SkinGroup g, bool hasFace, List<SkinGroup> all, Dictionary<Layer, bool> onFace)
    {
        if (IsFacePaint(g))
            return l.OneSide;
        if (l.OneSide && g.IsFace)
            return false;
        if (!hasFace)
            return true;
        var face = l.Reach switch
        {
            SkinReach.Both => (bool?)null,
            SkinReach.Face => true,
            SkinReach.Body => false,
            _ => onFace.TryGetValue(l, out var known) ? known : onFace[l] = CentreOnFace(l, all),
        };
        return face == null || face == g.IsFace;
    }

    public static bool CentreOnFace(Layer l, IEnumerable<SkinGroup> groups)
    {
        if (l.Wrap)
            return false;
        float face = float.MaxValue, body = float.MaxValue;
        foreach (var g in groups)
        {
            var best = g.IsFace ? face : body;
            foreach (var s in g.Surfaces)
                foreach (var p in s.Positions)
                {
                    var d = Vector3.DistanceSquared(p, l.Origin);
                    if (d < best)
                        best = d;
                }
            if (g.IsFace)
                face = best;
            else
                body = best;
        }
        return face < body;
    }

    public static IEnumerable<Layer> WithInkRelief(IEnumerable<Layer> layers)
    {
        foreach (var l in layers)
        {
            yield return l;
            if (l.Kind != LayerKind.Color || l.InkRelief <= 0)
                continue;
            var relief = l.Snapshot();
            relief.Kind = LayerKind.Normal;
            relief.FromInk = true;
            relief.FromHeight = false;
            relief.OpenGlNormal = false;
            relief.Strength = l.InkRelief;
            yield return relief;
        }
    }

    private static bool IsFacePaint(SkinGroup g) => g.Parts.Count > 0 && g.Parts.All(p => p.Slot == BodySlot.FacePaint);

    public int Dropped => Baker.Dropped(Layers, Kind);

    public RgbaImage Bake(BakeOptions options, CancellationToken ct, ISet<Guid>? reached = null) =>
        Baker.Bake(WorkSize.Base(Texture.Image, options.Sharp), Kind, Surfaces, Layers, reached, options.With(Texture.Overlay || options.PaintAlpha, Body), ct);
}
