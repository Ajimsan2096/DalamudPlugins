using System.Numerics;

namespace SkinStudio.Core;

public sealed class BakeSurface
{
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uvs { get; init; }
    public required int[] Indices { get; init; }
    public VertexSkin? Skin { get; init; }
    public Vector2[]? Uvs2 { get; init; }
}
