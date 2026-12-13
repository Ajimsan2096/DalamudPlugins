using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Geometry painted on one texture: positions, normals, texture coordinates and a triangle list.</summary>
public sealed class BakeSurface
{
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uvs { get; init; }
    public required int[] Indices { get; init; }
}
