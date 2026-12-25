using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>A skin as it is remembered with a project: which parts of the body used it.</summary>
public sealed class SavedSkin
{
    public string Key { get; set; } = string.Empty;

    [JsonProperty(ItemConverterType = typeof(StringEnumConverter))]
    public List<BodySlot> Slots { get; set; } = new();
}

/// <summary>The body a project was made on, to know where its layers go on another one.</summary>
public sealed partial class SavedBody
{
    /// <summary>The race and gender of the body's model ("c0201"): stickers are placed in its space.</summary>
    public string Model { get; set; } = string.Empty;
    public List<SavedSkin> Skins { get; set; } = new();

    /// <summary>The body that was read, and from an earlier one the skins that some layer still waits for.</summary>
    public static SavedBody Of(IReadOnlyList<SkinGroup> now, IEnumerable<Layer> layers, SavedBody? before = null)
    {
        var waiting = layers.Where(l => l.Mode == PlacementMode.Uv).Select(l => l.GroupKey).Where(k => now.All(g => g.Key != k)).ToHashSet();
        var model = ModelOf(now);
        return new SavedBody
        {
            Model = model.Length > 0 ? model : before?.Model ?? string.Empty,
            Skins = now.Select(g => new SavedSkin { Key = g.Key, Slots = g.Slots.ToList() })
                       .Concat(before?.Skins.Where(s => waiting.Contains(s.Key)) ?? Enumerable.Empty<SavedSkin>()).ToList(),
        };
    }

    public static string ModelOf(IReadOnlyList<SkinGroup> skins) =>
        skins.SelectMany(g => g.Parts).Where(p => p.Slot == BodySlot.Body).Select(p => RaceCode().Match(Path.GetFileName(p.ModelGamePath)))
             .FirstOrDefault(m => m.Success)?.Value.ToLowerInvariant() ?? string.Empty;

    [GeneratedRegex(@"^c\d{4}", RegexOptions.IgnoreCase)]
    private static partial Regex RaceCode();
}
