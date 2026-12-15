using DalamudPlugins.Shared.Textures;
using System;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;

namespace SkinStudio.Services;

/// <summary>Opens pictures for layers: PNG, JPG, BMP, DDS... through Dalamud, and game textures (.tex) directly.</summary>
internal static class ImageLoader
{
    private const int DxgiRgba = 28; // DXGI_FORMAT_R8G8B8A8_UNORM

    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".dds", ".tex", ".webp", ".tif", ".tiff" };

    public static async Task<RgbaImage> Load(string file)
    {
        var bytes = await File.ReadAllBytesAsync(file);
        if (file.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
            return TexReader.Read(bytes);
        using var wrap = await Plugin.TextureProvider.CreateFromImageAsync(bytes, "SkinStudio layer");
        var (spec, raw) = await Plugin.TextureReadback.GetRawImageAsync(wrap, new TextureModificationArgs { DxgiFormat = DxgiRgba });
        var px = new byte[spec.Width * spec.Height * 4];
        for (var y = 0; y < spec.Height; y++)
            Buffer.BlockCopy(raw, y * spec.Pitch, px, y * spec.Width * 4, spec.Width * 4);
        return new RgbaImage { Width = spec.Width, Height = spec.Height, Pixels = px };
    }
}
