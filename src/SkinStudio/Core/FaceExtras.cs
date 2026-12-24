using System;
using System.Collections.Generic;

namespace SkinStudio.Core;

/// <summary>
/// The optional pieces of a face model: markings, scars, beards (the facial features of character creation, attributes
/// "atr_fv_a" to "atr_fv_g") and the switches of a sculpt mod ("atrx_…"). A model holds them all; the game draws the
/// ones that are on. Other attributes hide things under hats, so those pieces are always kept.
/// </summary>
public sealed class FaceExtras
{
    private const string Feature = "atr_fv_", Custom = "atrx_";

    /// <summary>The attributes of the face model the character has now, and whether each is on.</summary>
    public IReadOnlyDictionary<string, bool> Live { get; init; } = new Dictionary<string, bool>();
    /// <summary>The facial features chosen in character creation, a bit for each: for the ones the model of now does not have.</summary>
    public byte Features { get; init; }

    public bool Hidden(string attribute)
    {
        var feature = attribute.StartsWith(Feature, StringComparison.OrdinalIgnoreCase);
        if (!feature && !attribute.StartsWith(Custom, StringComparison.OrdinalIgnoreCase))
            return false;
        if (Live.TryGetValue(attribute, out var on))
            return !on;
        return feature && attribute.Length == Feature.Length + 1 && char.ToLowerInvariant(attribute[^1]) - 'a' is >= 0 and < 7 and var bit
               && (Features >> bit & 1) == 0;
    }
}
