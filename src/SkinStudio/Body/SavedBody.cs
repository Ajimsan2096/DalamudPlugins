using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using SkinStudio.Core;

namespace SkinStudio.Body;

/// <summary>A skin as it is remembered with a project: which parts of the body used it, and how it was laid out.</summary>
public sealed class SavedSkin
{
    public string Key { get; set; } = string.Empty;

    [JsonProperty(ItemConverterType = typeof(StringEnumConverter))]
    public List<BodySlot> Slots { get; set; } = new();

    /// <summary><see cref="UvLayout.Pack"/>. Empty in projects of earlier versions, and for faces.</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string? Layout { get; set; }

    /// <summary>The model of the body it is from, when it is not the project's.</summary>
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public string? Model { get; set; }

    private UvLayout? laidOut;
    private string? unpacked;

    [JsonIgnore]
    public UvLayout? LaidOut
    {
        get
        {
            if (unpacked != Layout)
                (unpacked, laidOut) = (Layout, UvLayout.Unpack(Layout));
            return laidOut;
        }
    }
}

/// <summary>The body a project was made on, to know where its layers go on another one.</summary>
public sealed partial class SavedBody
{
    /// <summary>The race and gender of the body's model ("c0201"): stickers are placed in its space.</summary>
    public string Model { get; set; } = string.Empty;
    /// <summary>Those of the body, and after them those of others that some layer was placed on and not moved since.</summary>
    public List<SavedSkin> Skins { get; set; } = new();

    /// <summary>The body that was read, and from earlier ones the skins that some layer still waits for.</summary>
    public static SavedBody Of(IReadOnlyList<SkinGroup> now, IEnumerable<Layer> layers, SavedBody? before = null)
    {
        var all = layers.ToList();
        var waiting = all.Where(l => l.Mode == PlacementMode.Uv).Select(l => l.GroupKey).Where(k => now.All(g => g.Key != k)).ToHashSet();
        var from = all.Select(l => l.From).Where(f => f.Length > 0).ToHashSet();
        var model = ModelOf(now);
        var skins = now.Select(g => new SavedSkin { Key = g.Key, Slots = g.Slots.ToList(), Layout = g.IsFace || g.Layout.Empty ? null : g.Layout.Pack() }).ToList();
        foreach (var s in before?.Skins ?? new())
            if ((waiting.Contains(s.Key) || s.LaidOut is { } l && from.Contains(l.Id)) && !skins.Any(k => k.Key == s.Key && k.Layout == s.Layout))
                skins.Add(new SavedSkin { Key = s.Key, Slots = s.Slots, Layout = s.Layout, Model = s.Model ?? before!.Model });
        return new SavedBody { Model = model.Length > 0 ? model : before?.Model ?? string.Empty, Skins = skins };
    }

    /// <summary>The skin with that layout, whichever body it is from.</summary>
    public SavedSkin? From(string layout) => layout.Length == 0 ? null : Skins.FirstOrDefault(s => s.LaidOut?.Id == layout);

    public string ModelFor(SavedSkin skin) => skin.Model ?? Model;

    public static string ModelOf(IReadOnlyList<SkinGroup> skins) =>
        skins.SelectMany(g => g.Parts).Where(p => p.Slot == BodySlot.Body).Select(p => RaceCode().Match(Path.GetFileName(p.ModelGamePath)))
             .FirstOrDefault(m => m.Success)?.Value.ToLowerInvariant() ?? string.Empty;

    [GeneratedRegex(@"^c\d{4}", RegexOptions.IgnoreCase)]
    private static partial Regex RaceCode();
}
