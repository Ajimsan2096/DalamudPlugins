using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Newtonsoft.Json;

namespace SkinStudio.Core;

/// <summary>
/// Layers read from a file that may come from somebody else or be damaged: every value ends up being one the program can
/// work with. Not-a-number and gigantic values would otherwise reach the painting, where they never end.
/// </summary>
public static class LayerCheck
{
    /// <summary>Over any size (metres), angle (degrees) or percentage of a layer.</summary>
    private const float Max = 10_000f;
    private const int MaxText = 4096;

    private static readonly PropertyInfo[] Properties = typeof(Layer).GetProperties()
        .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() == null).ToArray();
    private static readonly Layer Fresh = new();

    public static void Repair(Layer layer)
    {
        foreach (var p in Properties)
        {
            var value = p.GetValue(layer);
            var normal = p.GetValue(Fresh);
            var good = value switch
            {
                float f => One(f, normal is float n ? n : 0f),
                Vector2 v when normal is Vector2 n => new Vector2(One(v.X, n.X), One(v.Y, n.Y)),
                Vector3 v when normal is Vector3 n => new Vector3(One(v.X, n.X), One(v.Y, n.Y), One(v.Z, n.Z)),
                Vector4 v => new Vector4(One(v.X, 0f), One(v.Y, 0f), One(v.Z, 0f), One(v.W, 0f)),
                Enum e => Enum.IsDefined(e.GetType(), e) ? e : normal,
                string { Length: > MaxText } s => s[..MaxText],
                null when p.PropertyType == typeof(string) => string.Empty,
                _ => value,
            };
            if (!Equals(good, value))
                p.SetValue(layer, good);
        }
        layer.Text = layer.Text?.Repaired();
    }

    private static float One(float value, float normal) => float.IsFinite(value) ? Math.Clamp(value, -Max, Max) : normal;
}
