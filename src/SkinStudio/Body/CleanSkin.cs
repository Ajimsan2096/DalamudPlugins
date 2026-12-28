using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Security;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;
using SkinStudio.Formats;

namespace SkinStudio.Body;

/// <summary>Another texture for the skin that is worn, to bring back what is under a tattoo that is part of it.</summary>
public sealed class CleanSkin
{
    /// <summary>The mod it comes from; empty for the game's own skin.</summary>
    public required string Mod { get; init; }
    public required string Option { get; init; }
    public required PackFile Colour { get; init; }
    /// <summary>The relief and the shine that go with it, when those that are worn come with the tattoo.</summary>
    public PackFile? Relief { get; init; }
    public PackFile? Shine { get; init; }
    /// <summary>Its mod is on in the collection.</summary>
    public bool On { get; init; }
    /// <summary>How much of the body is the same on the skin that is worn, from 0 to 1. The skin a tattoo was made on is nearly all the same.</summary>
    public required float Same { get; init; }
    public required RgbaImage Thumb { get; init; }
}

/// <summary>
/// Finds the skins that can be under a tattoo. The game doesn't tell a tattoo from the skin it was painted on, but another
/// mod for the same texture, or another option of the same one, has that skin without it. The same texture is nearly always
/// laid out the same, whatever the body; where it isn't, hardly anything is alike (<see cref="CleanSkin.Same"/>).
/// </summary>
public static class CleanSkinFinder
{
    /// <summary>A texture that is compressed twice changes a little everywhere.</summary>
    private const int Tolerance = 12;
    private const int FewPixels = 16;
    private const int ThumbSide = 320;
    private const int MaxPoints = 20_000;

    /// <summary>Faces have make-up instead, which knows their parts, and a face paint has no skin.</summary>
    public static bool Fits(SkinGroup skin) => !skin.IsFace && skin.Diffuse is { Overlay: false };

    /// <summary>Whether the text of a mod's list of files mentions a texture.</summary>
    public static bool Mentions(string json, string gamePath) =>
        json.Replace(@"\/", "/").Replace(@"\\", "/").Contains(gamePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder of the mod a file belongs to, or empty.</summary>
    public static string OwnerOf(string root, string source) =>
        root.Length > 0 && SafePath.IsInside(root, source) ? Path.GetRelativePath(root, source).Split('/', '\\')[0] : string.Empty;

    /// <summary>The skins of a mod for the same texture. Each picture once, however many options use it.</summary>
    /// <param name="root">Penumbra's folder: a relief or a shine of another mod than the tattoo's has nothing to do with it.</param>
    /// <param name="loose">Also pictures that don't say which texture they are for.</param>
    public static List<(PackFile Colour, PackFile? Relief, PackFile? Shine)> In(ModPack pack, SkinGroup skin, string root, bool loose = false)
    {
        var colour = skin.Diffuse!;
        var owner = OwnerOf(root, colour.Source);
        PackFile? With(PackFile of, SkinTexture? worn)
        {
            if (worn == null || owner.Length == 0 || !string.Equals(OwnerOf(root, worn.Source), owner, StringComparison.OrdinalIgnoreCase))
                return null;
            var all = pack.Files.Where(f => f.Pack == of.Pack && Is(f, worn)).ToList();
            return all.FirstOrDefault(f => f.Option == of.Option) ?? all.FirstOrDefault(f => f.Option.Length == 0)
                ?? (all.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? all[0] : null);
        }
        var found = pack.Files.Where(f => Is(f, colour)).DistinctBy(f => (f.Pack, f.Name.ToLowerInvariant())).Select(f => (f, With(f, skin.Normal), With(f, skin.Mask))).ToList();
        if (found.Count == 0 && loose)
            found.AddRange(pack.Files.Where(f => f.GamePath.Length == 0).Select(f => (f, (PackFile?)null, (PackFile?)null)));
        return found;
    }

    private static bool Is(PackFile file, SkinTexture texture) => string.Equals(file.GamePath, texture.GamePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>The game's own skin, when the body is the game's too: a body mod can use the same texture laid out in another way.</summary>
    public static (PackFile Colour, PackFile? Relief, PackFile? Shine)? OfGame(SkinGroup skin, string root, Func<string, byte[]?> read)
    {
        if (skin.Parts.Count == 0 || skin.Parts.Any(p => Path.IsPathRooted(p.ModelSource)) || !Path.IsPathRooted(skin.Diffuse!.Source) || read(skin.Diffuse.GamePath) == null)
            return null;
        var owner = OwnerOf(root, skin.Diffuse.Source);
        PackFile File(SkinTexture t) => new(string.Empty, t.GamePath, t.FileName, () => read(t.GamePath));
        PackFile? With(SkinTexture? t) =>
            t != null && owner.Length > 0 && string.Equals(OwnerOf(root, t.Source), owner, StringComparison.OrdinalIgnoreCase) && read(t.GamePath) != null ? File(t) : null;
        return (File(skin.Diffuse), With(skin.Normal), With(skin.Mask));
    }

    /// <summary>What a picture has to offer as clean skin, or null when it is the one that is worn or can't be laid out like it.</summary>
    public static CleanSkin? Compare(SkinGroup skin, (PackFile Colour, PackFile? Relief, PackFile? Shine) files, RgbaImage picture, string mod, bool on)
    {
        var worn = skin.Diffuse!.Image;
        if (!SameShape(worn, picture) || !Differ(worn, picture, 3))
            return null;
        var k = Math.Min(1f, ThumbSide / (float)Math.Max(picture.Width, picture.Height));
        var thumb = WorkSize.Resize(picture, Math.Max(1, (int)(picture.Width * k)), Math.Max(1, (int)(picture.Height * k)));
        for (var o = 3; o < thumb.Pixels.Length; o += 4)
            thumb.Pixels[o] = 255;
        return new CleanSkin
        {
            Mod = mod, Option = files.Colour.Option, Colour = files.Colour, Relief = files.Relief, Shine = files.Shine, On = on, Same = Same(worn, picture, skin.Surfaces), Thumb = thumb,
        };
    }

    public static bool SameShape(RgbaImage a, RgbaImage b) => Math.Abs(a.Width / (float)a.Height - b.Width / (float)b.Height) < 0.01f;

    /// <summary>Whether two pictures are not the same, beyond what compressing them again changes.</summary>
    public static bool Differ(RgbaImage a, RgbaImage b, int channels = 4)
    {
        if (a.Width != b.Width || a.Height != b.Height)
            return true;
        var count = 0;
        for (var o = 0; o < a.Pixels.Length; o += 4)
            if (Apart(a, o, b, o, channels) && ++count > FewPixels)
                return true;
        return false;
    }

    /// <summary>Only where there is a body: what is around it is the same in many.</summary>
    private static float Same(RgbaImage a, RgbaImage b, IEnumerable<BakeSurface> surfaces)
    {
        var list = surfaces.ToList();
        var step = Math.Max(1, list.Sum(s => s.Indices.Length / 3) / MaxPoints);
        int all = 0, same = 0;
        foreach (var s in list)
            for (var t = 0; t * 3 + 2 < s.Indices.Length; t += step)
            {
                var uv = (s.Uvs[s.Indices[t * 3]] + s.Uvs[s.Indices[t * 3 + 1]] + s.Uvs[s.Indices[t * 3 + 2]]) / 3f;
                uv -= new Vector2(MathF.Floor(uv.X), MathF.Floor(uv.Y));
                all++;
                if (!Apart(a, At(a, uv), b, At(b, uv), 3))
                    same++;
            }
        return all == 0 ? 0f : same / (float)all;
    }

    private static int At(RgbaImage img, Vector2 uv) =>
        (Math.Min(img.Height - 1, (int)(uv.Y * img.Height)) * img.Width + Math.Min(img.Width - 1, (int)(uv.X * img.Width))) * 4;

    private static bool Apart(RgbaImage a, int at, RgbaImage b, int bt, int channels)
    {
        for (var c = 0; c < channels; c++)
            if (Math.Abs(a.Pixels[at + c] - b.Pixels[bt + c]) > Tolerance)
                return true;
        return false;
    }

    /// <summary>A layer over the whole texture that shows nothing yet: the brush brings the clean skin out.</summary>
    public static Layer LayerOf(SkinGroup skin, LayerKind kind, string name, string file, int width, int height)
    {
        var layer = new Layer
        {
            Name = name, Kind = kind, ImagePath = file, Restores = true, Blend = BlendMode.Normal, Mode = PlacementMode.Uv,
            GroupKey = skin.Key, Center = new Vector2(0.5f), Size = Vector2.One, Mask = LayerMask.For(width, height),
        };
        Hide(layer);
        return layer;
    }

    /// <summary>Hides all of it again, in a new mask: the old one belongs to the steps that can be undone.</summary>
    public static void Hide(Layer layer)
    {
        var (w, h) = layer.Mask is { } m ? (m.Width, m.Height) : layer.Image is { } i ? LayerMask.SizeFor(i.Width, i.Height) : (LayerMask.MaxSide, LayerMask.MaxSide);
        layer.Mask = new LayerMask { Width = w, Height = h, Alpha = new byte[w * h] };
    }
}
