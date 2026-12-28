using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Body;
using SkinStudio.Core;

namespace SkinStudio.Services;

/// <summary>What the layers put on one texture of a skin, without the skin. <paramref name="Channel"/> is for shine: a picture holds one channel.
/// With <paramref name="Light"/> it is the light the skin gives off, in its colour and as opaque as it is strong.</summary>
internal sealed record DesignPicture(SkinGroup Skin, SkinTexture Texture, LayerKind Kind, MaskChannel? Channel, RgbaImage Image, bool Light = false);

/// <summary>
/// The design on its own: transparent pictures as big as the skin's textures, with every layer in its place. The skin
/// belongs to whoever made the body; this is only what was added, to share it or to put it on the same body again
/// ("Fill", on a layer of its kind).
/// </summary>
internal static class Design
{
    /// <summary>Relief weaker than this is kept as a fainter picture, so in other programs it doesn't cover the skin's own relief.</summary>
    private const float FullTilt = LayerExport.ReliefThreshold * 5;

    /// <summary>Whether it can go in the pictures: materials are not one, the skin a layer brings back is its author's, and the wet patterns may only be shared inside a mod.</summary>
    public static bool Holds(Layer l) => l.Visible && !l.IsGuide && l.Kind != LayerKind.Material && l.Image != null && !l.Restores && WetSkin.Find(l.PatternId) == null;

    /// <summary>Whether it changes with the colour of the skin under it, which the pictures don't have.</summary>
    public static bool NeedsSkin(Layer l) => Holds(l) && l.Kind == LayerKind.Color && l.Blend != BlendMode.Normal;

    /// <summary>One picture at a time: each is as big as a texture, and only the one being written has to be in memory.</summary>
    public static IEnumerable<DesignPicture> Paint(IReadOnlyList<SkinGroup> skins, IEnumerable<Layer> layers, TextureSize size, CancellationToken ct = default)
    {
        foreach (var job in TextureJob.Plan(skins, layers.Where(Holds).ToList()))
        {
            var skin = skins.First(g => g.TextureFor(job.Kind) is { } t && string.Equals(t.GamePath, job.Texture.GamePath, StringComparison.OrdinalIgnoreCase));
            var (w, h) = WorkSize.For(job.Texture.Image.Width, job.Texture.Image.Height, size);
            // Pictures are drawn with the green down, whatever the game's are: it is how layers read them.
            var options = new BakeOptions { GameNormalGreenDown = true, Isolated = true }.With(true, job.Body);
            RgbaImage On(byte rgb, byte blue, byte alpha) => Baker.Bake(Even(w, h, rgb, blue, alpha), job.Kind, job.Surfaces, job.Layers, options, ct);
            if (job.Kind == LayerKind.Color)
            {
                var colour = On(0, 0, 0);
                if (Any(colour))
                    yield return new DesignPicture(skin, job.Texture, job.Kind, null, colour);
            }
            else if (job.Kind == LayerKind.Normal)
            {
                var relief = On(128, 255, 255);
                FadeFlat(relief);
                if (Any(relief))
                    yield return new DesignPicture(skin, job.Texture, job.Kind, null, relief);
                if (job.Glows)
                {
                    var light = Baker.Bake(Even(w, h, 0, 0, 0), job.Kind, job.Surfaces, job.Layers.Where(l => l.Lights).Select(Plain).ToList(), options, ct);
                    if (Any(light))
                        yield return new DesignPicture(skin, job.Texture, LayerKind.Color, null, InColour(light, job.Layers.Last(l => l.Lights).GlowColour), true);
                }
            }
            else
            {
                RgbaImage dark = On(0, 0, 0), light = On(255, 255, 255);
                foreach (var channel in Enum.GetValues<MaskChannel>())
                    if (Between(dark, light, (int)channel) is { } shine)
                        yield return new DesignPicture(skin, job.Texture, job.Kind, channel, shine);
            }
        }
    }

    /// <summary>The light as it was painted: how it fades depends on its brightness, which a picture doesn't have.</summary>
    private static Layer Plain(Layer light)
    {
        var plain = light.Snapshot();
        plain.Dazzle = 0f;
        return plain;
    }

    private static RgbaImage Even(int w, int h, byte rgb, byte blue, byte alpha)
    {
        var px = new byte[w * h * 4];
        for (var o = 0; o < px.Length; o += 4)
            (px[o], px[o + 1], px[o + 2], px[o + 3]) = (rgb, rgb, blue, alpha);
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    private static RgbaImage InColour(RgbaImage img, Vector3 colour)
    {
        var p = img.Pixels;
        var c = Vector3.Clamp(colour, Vector3.Zero, Vector3.One) * 255f;
        for (var o = 0; o < p.Length; o += 4)
            if (p[o + 3] != 0)
                (p[o], p[o + 1], p[o + 2]) = ((byte)MathF.Round(c.X), (byte)MathF.Round(c.Y), (byte)MathF.Round(c.Z));
            else
                (p[o], p[o + 1], p[o + 2]) = (0, 0, 0);
        return img;
    }

    private static bool Any(RgbaImage img)
    {
        for (var o = 3; o < img.Pixels.Length; o += 4)
            if (img.Pixels[o] != 0)
                return true;
        return false;
    }

    /// <summary>Makes what has no relief transparent. Painted again, the picture gives the same relief: weaker parts are less opaque, not flatter.</summary>
    private static void FadeFlat(RgbaImage normal) => Parallel.For(0, normal.Height, Work.Calm(), y =>
    {
        var p = normal.Pixels;
        for (int o = y * normal.Width * 4, end = o + normal.Width * 4; o < end; o += 4)
        {
            var tilt = new Vector2(p[o] - 128, p[o + 1] - 128) / 127.5f;
            var length = tilt.Length();
            if (length <= LayerExport.ReliefThreshold)
            {
                (p[o], p[o + 1], p[o + 2], p[o + 3]) = (128, 128, 255, 0);
                continue;
            }
            if (length < FullTilt)
            {
                p[o + 3] = (byte)MathF.Round(length / FullTilt * 255f);
                tilt *= FullTilt / length;
                p[o] = (byte)MathF.Round(128 + tilt.X * 127.5f);
                p[o + 1] = (byte)MathF.Round(128 + tilt.Y * 127.5f);
            }
            p[o + 2] = (byte)MathF.Round(128 + MathF.Sqrt(MathF.Max(0f, 1 - tilt.LengthSquared())) * 127f);
        }
    });

    /// <summary>
    /// The value and the opacity of one channel, from the same painting over black and over white: the opaque parts are
    /// the same on both. Null when nothing was painted on it.
    /// </summary>
    private static RgbaImage? Between(RgbaImage dark, RgbaImage light, int channel)
    {
        var px = new byte[dark.Pixels.Length];
        var any = false;
        for (var o = 0; o < px.Length; o += 4)
        {
            int low = dark.Pixels[o + channel], alpha = 255 - (light.Pixels[o + channel] - low);
            if (alpha <= 0)
                continue;
            any = true;
            px[o] = px[o + 1] = px[o + 2] = (byte)Math.Min(255, (low * 255 + alpha / 2) / alpha);
            px[o + 3] = (byte)Math.Min(255, alpha);
        }
        return any ? new RgbaImage { Width = dark.Width, Height = dark.Height, Pixels = px } : null;
    }
}
