using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Geometry painted on one texture: positions, normals, texture coordinates and a triangle list.</summary>
public sealed class BakeSurface
{
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uvs { get; init; }
    public required int[] Indices { get; init; }
    /// <summary>How the vertices follow the skeleton, when the model says (read for the face).</summary>
    public VertexSkin? Skin { get; init; }
    /// <summary>Second texture coordinates (the face paint's), when the model has them.</summary>
    public Vector2[]? Uvs2 { get; init; }
}
