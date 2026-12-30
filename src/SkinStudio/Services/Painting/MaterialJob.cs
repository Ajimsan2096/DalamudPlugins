using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

public static class MaterialJob
{
    /// <param name="lights">The light of each normal map that has some painted (<see cref="TextureJob.Lit"/>), by its game path.</param>
    public static Dictionary<string, byte[]> Plan(IEnumerable<SkinGroup> groups, IReadOnlyList<Layer> layers, List<string>? problems = null,
                                                  IReadOnlyDictionary<string, Vector3>? lights = null)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            var layer = layers.LastOrDefault(l => l.Visible && l.Kind == LayerKind.Material && l.GroupKey == g.Key);
            var light = g.Normal is { } n && lights != null && lights.TryGetValue(n.GamePath, out var painted) ? painted : (Vector3?)null;
            if (layer == null && light == null)
                continue;
            foreach (var m in g.Materials)
            {
                try
                {
                    var own = MtrlEditor.Constants(m.Data).FirstOrDefault(c => c.Id == SkinFinish.TileAlpha);
                    var constants = new Dictionary<uint, float[]?>();
                    if (layer != null)
                        foreach (var (id, values) in SkinFinish.Constants(layer, own.Values is { Length: > 0 } v ? v[0] : null, g.SidesSplit))
                            constants[id] = values;
                    if (light is { } c)
                        constants[SkinGlow.ColourId] = new[] { c.X, c.Y, c.Z };
                    if (constants.Count == 0)
                        continue;
                    var data = MtrlEditor.WithConstants(m.Data, constants);
                    result[m.GamePath] = light == null ? data : MtrlEditor.WithKey(data, MtrlEditor.SkinTypeKey, MtrlEditor.EmissiveSkin);
                }
                catch (Exception ex)
                {
                    problems?.Add($"{m.GamePath}: {ex.Message}");
                }
            }
        }
        return result;
    }
}
