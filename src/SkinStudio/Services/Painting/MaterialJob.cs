using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

/// <summary>The skin materials changed by material layers (wet or oily skin, <see cref="SkinFinish"/>).</summary>
public static class MaterialJob
{
    /// <summary>
    /// Each skin's materials with the finish of its topmost visible material layer, by game path. Skins with no such
    /// layer are left out (their materials stay as they are). A material that cannot be changed is left out too, and
    /// named in <paramref name="problems"/>.
    /// </summary>
    public static Dictionary<string, byte[]> Plan(IEnumerable<SkinGroup> groups, IReadOnlyList<Layer> layers, List<string>? problems = null)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            var layer = layers.LastOrDefault(l => l.Visible && l.Kind == LayerKind.Material && l.GroupKey == g.Key);
            if (layer == null)
                continue;
            var constants = SkinFinish.Constants(layer);
            foreach (var m in g.Materials)
            {
                try
                {
                    result[m.GamePath] = MtrlEditor.WithConstants(m.Data, constants);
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
