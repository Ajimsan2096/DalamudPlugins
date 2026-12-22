using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Body;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Services;

public static class MaterialJob
{
    public static Dictionary<string, byte[]> Plan(IEnumerable<SkinGroup> groups, IReadOnlyList<Layer> layers, List<string>? problems = null)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            var layer = layers.LastOrDefault(l => l.Visible && l.Kind == LayerKind.Material && l.GroupKey == g.Key);
            if (layer == null)
                continue;
            foreach (var m in g.Materials)
            {
                try
                {
                    var own = MtrlEditor.Constants(m.Data).FirstOrDefault(c => c.Id == SkinFinish.TileAlpha);
                    var constants = SkinFinish.Constants(layer, own.Values is { Length: > 0 } v ? v[0] : null, g.SidesSplit);
                    if (constants.Count == 0)
                        continue;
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
