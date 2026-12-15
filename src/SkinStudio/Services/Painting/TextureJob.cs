using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>One texture to paint: the texture, every surface drawn with it and the layers that reach it.</summary>
public sealed class TextureJob
{
    public required SkinTexture Texture { get; init; }
    public required LayerKind Kind { get; init; }
    public required List<BakeSurface> Surfaces { get; init; }
    public required List<Layer> Layers { get; init; }

    /// <summary>
    /// The textures of a body with the layers that reach each (a layer placed flat on a skin reaches that skin's
    /// textures; a projected one reaches every texture of its kind). A texture shared by several skins is listed once,
    /// with all their surfaces. Textures no layer reaches are left out. Symmetric layers come with their mirror image.
    /// </summary>
    public static List<TextureJob> Plan(IEnumerable<SkinGroup> groups, IReadOnlyList<Layer> layers)
    {
        var jobs = new Dictionary<string, TextureJob>(StringComparer.OrdinalIgnoreCase);
        var groupsOf = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
            foreach (var kind in new[] { LayerKind.Color, LayerKind.Normal, LayerKind.Mask })
            {
                var tex = g.TextureFor(kind);
                if (tex == null)
                    continue;
                if (!jobs.TryGetValue(tex.GamePath, out var job))
                {
                    jobs[tex.GamePath] = job = new TextureJob { Texture = tex, Kind = kind, Surfaces = new(), Layers = new() };
                    groupsOf[tex.GamePath] = new HashSet<string>();
                }
                job.Surfaces.AddRange(g.Surfaces);
                groupsOf[tex.GamePath].Add(g.Key);
            }
        foreach (var (path, job) in jobs)
            job.Layers.AddRange(WithInkRelief(Symmetry.Expand(layers)).Where(l => l.Visible && l.Kind == job.Kind && l.Image != null &&
                                                  (l.Mode == PlacementMode.Projected || groupsOf[path].Contains(l.GroupKey))));
        return jobs.Values.Where(j => j.Layers.Count > 0).ToList();
    }

    /// <summary>
    /// The layers, each colour layer with <see cref="Layer.InkRelief"/> followed by the relief of its ink: a copy (same
    /// id, placement, mask and settings) painted on the normal map, made from the ink instead of read as a normal map.
    /// </summary>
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

    /// <summary>Layers past <see cref="Baker.MaxLayers"/> that are left out of this texture.</summary>
    public int Dropped => Baker.Dropped(Layers, Kind);

    public RgbaImage Bake(BakeOptions options, CancellationToken ct, ISet<Guid>? reached = null) =>
        Baker.Bake(Texture.Image, Kind, Surfaces, Layers, reached, options, ct);
}
