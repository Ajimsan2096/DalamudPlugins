using System;
using System.Numerics;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

/// <summary>
/// What one texel of the skin covers of a layer's picture. A picture with more detail than the skin can hold has to be
/// averaged over it: taking a single point leaves its edges jagged, like small letters.
/// </summary>
internal readonly struct Footprint
{
    /// <summary>Points across a texel, at most: each one already mixes the pixels round it. Fewer for the draft, that has to keep up with the mouse.</summary>
    public const int Most = 8, MostInDraft = 3;
    // Nearly one pixel for each texel: a single point says the same.
    private const float Same = 1.15f, SameInDraft = 2.05f;

    private readonly Vector2 right, down;

    public readonly int Columns, Rows;

    public bool Single => Columns * Rows == 1;

    /// <param name="right">What the next texel to the right moves on the picture, that goes from 0 to 1.</param>
    public Footprint(Vector2 right, Vector2 down, RgbaImage image, int most)
    {
        this.right = right;
        this.down = down;
        var size = new Vector2(image.Width, image.Height);
        Columns = Count((right * size).Length(), most);
        Rows = Count((down * size).Length(), most);
    }

    private static int Count(float pixels, int most) => pixels > (most > MostInDraft ? Same : SameInDraft) ? Math.Clamp((int)MathF.Ceiling(pixels - 0.05f), 1, most) : 1;

    public Vector2 At(Vector2 middle, int column, int row) => middle + right * ((column + 0.5f) / Columns - 0.5f) + down * ((row + 0.5f) / Rows - 0.5f);
}

/// <summary>What the next texel to the right and the next one down are, on the texture and on the body.</summary>
internal readonly record struct TexelStep(Vector2 Uv, Vector3 Right, Vector3 Down, int Most);
