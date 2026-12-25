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

    /// <summary>The skin already gives off light by itself: what is painted is added to it.</summary>
    public bool OwnLight { get; init; }
    public bool Glows => Layers.Any(l => l.Lights);
    /// <summary>The alpha of this normal map was not light: only what is painted must be.</summary>
    public bool Dark => Glows && !OwnLight;
    /// <summary>The one light the skin can have, as its material holds it.</summary>
    public Vector3 Light => Layers.LastOrDefault(l => l.Lights) is { } top ? Layer.LightOf(top.GlowColour, top.GlowPower) : Vector3.Zero;
    /// <summary>How bright its light is, to compress it with care; null when it has none.</summary>
    public float? Dazzle => Lit || OwnLight ? LightFade.Dazzle(Light) : null;
    /// <summary>Whether the last <see cref="Bake"/> left light on the skin.</summary>
    public bool Lit { get; private set; }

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
                    var users = all.Where(x => string.Equals(x.TextureFor(kind)?.GamePath, tex.GamePath, StringComparison.OrdinalIgnoreCase)).ToList();
                    jobs[tex.GamePath] = job = new TextureJob
                    {
                        Texture = tex, Kind = kind, Surfaces = new(), Layers = new(), Body = body,
                        OwnLight = kind == LayerKind.Normal && users.All(x => SkinGlow.Own(x) != null),
                    };
                    groupsOf[tex.GamePath] = users;
                }
                job.Surfaces.AddRange(g.Surfaces);
            }
        var expanded = WithGlow(WithInkRelief(Symmetry.Expand(layers.Where(l => !l.IsGuide)))).Where(l => l.Visible && l.Image != null).ToList();
        var hasFace = all.Any(g => g.IsFace);
        var onFace = new Dictionary<Layer, bool>(ReferenceEqualityComparer.Instance);
        foreach (var (path, job) in jobs)
            job.Layers.AddRange(expanded.Where(l => l.Kind == job.Kind && (!l.Lights || groupsOf[path].All(g => SkinGlow.Block(g) == GlowBlock.None)) &&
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

    /// <summary>Adds the light of each colour layer that gives it off, as one more layer for the normal map.</summary>
    private static IEnumerable<Layer> WithGlow(IEnumerable<Layer> layers)
    {
        foreach (var l in layers)
        {
            if (l.Kind != LayerKind.Color || l.Glow <= 0)
            {
                yield return l;
                continue;
            }
            if (!l.GlowOnly)
                yield return l;
            var light = l.Snapshot();
            light.Kind = LayerKind.Normal;
            light.Lights = true;
            light.FromHeight = false;
            light.OpenGlNormal = false;
            light.Strength = l.Glow;
            light.Dazzle = LightFade.Dazzle(Layer.LightOf(l.GlowColour, l.GlowPower) * Math.Clamp(l.Glow, 0f, 1f) * Math.Clamp(l.Opacity, 0f, 1f));
            yield return light;
        }
    }

    /// <summary>The layers whose light goes to a skin where this one's also does, itself and hidden ones included: they share one colour.</summary>
    public static HashSet<Guid> SameLight(IEnumerable<SkinGroup> groups, IEnumerable<Layer> layers, Layer layer) =>
        Plan(groups, layers.Where(l => l.Glow > 0).Select(Seen).ToList()).Where(j => j.Layers.Any(l => l.Lights && l.Id == layer.Id))
            .SelectMany(j => j.Layers).Where(l => l.Lights).Select(l => l.Id).Append(layer.Id).ToHashSet();

    private static Layer Seen(Layer l)
    {
        var seen = l.Snapshot();
        seen.Visible = true;
        return seen;
    }

    private static bool IsFacePaint(SkinGroup g) => g.Parts.Count > 0 && g.Parts.All(p => p.Slot == BodySlot.FacePaint);

    public int Dropped => Baker.Dropped(Layers, Kind);

    public RgbaImage Bake(BakeOptions options, CancellationToken ct, ISet<Guid>? reached = null)
    {
        var from = WorkSize.Base(Texture.Image, options.Size);
        reached ??= new HashSet<Guid>();
        var image = Baker.Bake(from, Kind, Surfaces, Layers, reached, options.With(Texture.Overlay || options.PaintAlpha, Body, Dark), ct);
        Lit = Glows && (Dark ? Baker.HasLight(image) : Layers.Any(l => l.Lights && reached.Contains(l.Id)));
        if (Dark && !Lit)
            Baker.CopyAlpha(from, image);
        return image;
    }
}
