using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;

namespace ModCurator;

/// <summary>
/// Puts the pictures of several designs side by side in one PNG (a "lookbook" of a folder), with the game's own
/// texture tools: each picture is read back as BGRA at the tile size and copied into one big image.
/// </summary>
public static class Collage
{
    private const int DxgiBgra = 87; // DXGI_FORMAT_B8G8R8A8_UNORM
    private static readonly Guid PngFormat = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

    /// <summary>Builds and saves the collage. Returns how many pictures went in.</summary>
    public static async Task<int> Save(IReadOnlyList<string> pictures, string file)
    {
        if (pictures.Count == 0)
            return 0;
        // Tiles keep the cards' 3:4 shape; smaller when there are many, so the image stays a reasonable size.
        var (tileW, tileH) = pictures.Count <= 12 ? (300, 400) : pictures.Count <= 48 ? (180, 240) : (120, 160);
        const int gap = 8;
        var cols = Math.Clamp((int)Math.Ceiling(Math.Sqrt(pictures.Count * 1.5)), 1, 12);
        var rows = (int)Math.Ceiling(pictures.Count / (double)cols);
        var width = cols * tileW + (cols + 1) * gap;
        var height = rows * tileH + (rows + 1) * gap;
        var pixels = new byte[width * height * 4];
        // Dark background (BGRA).
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 0x1e;
            pixels[i + 1] = 0x1a;
            pixels[i + 2] = 0x18;
            pixels[i + 3] = 0xff;
        }

        var placed = 0;
        foreach (var path in pictures)
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(path);
                using var tex = await Plugin.TextureProvider.CreateFromImageAsync(bytes, "ModCurator collage tile");
                var (spec, raw) = await Plugin.TextureReadback.GetRawImageAsync(
                    tex, new TextureModificationArgs { NewWidth = tileW, NewHeight = tileH, DxgiFormat = DxgiBgra, MakeOpaque = true });
                var col = placed % cols;
                var row = placed / cols;
                var x0 = gap + col * (tileW + gap);
                var y0 = gap + row * (tileH + gap);
                var w = Math.Min(tileW, spec.Width);
                var h = Math.Min(tileH, spec.Height);
                for (var y = 0; y < h; y++)
                    Buffer.BlockCopy(raw, y * spec.Pitch, pixels, ((y0 + y) * width + x0) * 4, w * 4);
                placed++;
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Collage: could not read a picture");
            }
        }
        if (placed == 0)
            return 0;
        using var image = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(width, height), pixels, "ModCurator collage");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await Plugin.TextureReadback.SaveToFileAsync(image, PngFormat, file, null, true);
        return placed;
    }
}
