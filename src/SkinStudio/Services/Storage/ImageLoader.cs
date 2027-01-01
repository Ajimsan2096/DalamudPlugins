using System;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Services;

internal static class ImageLoader
{
    private const int DxgiRgba = 28;

    public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".dds", ".tex", ".webp", ".tif", ".tiff" };

    public static async Task<RgbaImage> Load(string file)
    {
        var bytes = await File.ReadAllBytesAsync(file);
        if (file.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
            return TexReader.Read(bytes);
        return await Decode(bytes, "SkinStudio layer");
    }

    public static async Task<RgbaImage> Decode(byte[] bytes, string name)
    {
        using var wrap = await Plugin.TextureProvider.CreateFromImageAsync(bytes, name);
        return await Read(wrap);
    }

    public static async Task<RgbaImage> Read(IDalamudTextureWrap wrap)
    {
        var (spec, raw) = await Plugin.TextureReadback.GetRawImageAsync(wrap, new TextureModificationArgs { DxgiFormat = DxgiRgba });
        var px = new byte[spec.Width * spec.Height * 4];
        for (var y = 0; y < spec.Height; y++)
            Buffer.BlockCopy(raw, y * spec.Pitch, px, y * spec.Width * 4, spec.Width * 4);
        return new RgbaImage { Width = spec.Width, Height = spec.Height, Pixels = px };
    }
}
