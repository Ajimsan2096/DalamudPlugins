using System.IO;

namespace DalamudPlugins.Shared.Textures;

/// <summary>An image as RGBA32 bytes (R, G, B, A per pixel).</summary>
public sealed class RgbaImage
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Pixels { get; init; }
}
