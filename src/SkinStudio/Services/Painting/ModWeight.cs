using System;
using System.Collections.Generic;
using System.Linq;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>A texture of the mod that would be saved. Those that are not painted come with a face whose sides are split.</summary>
internal sealed record WeighedTexture(string GamePath, int Width, int Height, bool Painted)
{
    public long Bytes { get; } = TextureWeight.Bc7(Width, Height);
}

/// <summary>What the mod would weigh with its textures at a size, before saving it.</summary>
internal sealed class ModWeight
{
    public required IReadOnlyList<WeighedTexture> Textures { get; init; }
    public required long Bytes { get; init; }

    public bool Heavy => Bytes > TextureWeight.Heavy;

    public static ModWeight Of(IEnumerable<SkinTexture> painted, IReadOnlyDictionary<string, byte[]> materials, FaceSplit? split, TextureSize size)
    {
        var textures = new List<WeighedTexture>();
        foreach (var t in painted)
        {
            var (w, h) = WorkSize.For(t.Image.Width, t.Image.Height, size);
            textures.Add(new WeighedTexture(t.GamePath, w, h, true));
        }
        long files = materials.Values.Sum(m => (long)m.Length);
        if (split?.Complete(textures.Select(t => t.GamePath), materials.Keys) is { } face)
        {
            textures.AddRange(face.Textures.Select(t => new WeighedTexture(t.Key, t.Value.Width, t.Value.Height, false)));
            files += face.Model.Length + face.Materials.Values.Sum(m => (long)m.Length);
        }
        return new ModWeight { Textures = textures, Bytes = files + textures.Sum(t => t.Bytes) };
    }
}
