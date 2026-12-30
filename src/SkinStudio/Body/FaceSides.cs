using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Body;

public static class FaceSides
{
    public static bool Waits(Layer l, IReadOnlyList<SkinGroup> skins, string? mainFace, string? sharedKey) =>
        mainFace != null && l.Mode == PlacementMode.Uv && l.GroupKey != mainFace && skins.All(g => g.Key != l.GroupKey) &&
        (l.GroupKey == sharedKey || FaceSplit.IsSplit(l.GroupKey) ||
         l.GroupKey.Contains("/obj/face/", StringComparison.OrdinalIgnoreCase) && !BodyLoader.IsMouth(l.GroupKey));

    public static bool Convert(List<Layer> layers, IReadOnlyList<SkinGroup> skins, string? mainFace, string? sharedKey)
    {
        var changed = false;
        foreach (var l in layers.Where(l => Waits(l, skins, mainFace, sharedKey)).ToList())
        {
            if (l.NeedsPicture && l.Image == null && l.ImageError == null && l.ImagePath.Length > 0)
                continue;
            var was = FaceSplit.IsSplit(l.GroupKey);
            var now = FaceSplit.IsSplit(mainFace!);
            l.GroupKey = mainFace!;
            changed = true;
            if (was == now || l.Kind == LayerKind.Material)
                continue;
            if (!now && skins.FirstOrDefault(g => g.Key == mainFace) is { } face && MirrorMap.Build(face.Surfaces) is not { SidesShareTexture: true })
                continue;
            if (l.Fixed)
            {
                if (l.Painted && l.Image is { } img)
                    l.Image = now ? TwiceSideBySide(Fit(img, PaintCanvas.MaxSide / 2)) : Together(img, l.Kind == LayerKind.Normal);
                if (l.Mask is { } mask)
                    l.Mask = now ? Twice(mask) : Together(mask);
            }
            else if (now)
            {
                var other = l.IsGuide ? null : l.Clone();
                Halve(l, 0f);
                if (other == null)
                    continue;
                other.GroupId = l.GroupId;
                Halve(other, 0.5f);
                layers.Insert(layers.IndexOf(l) + 1, other);
            }
            else
            {
                l.Center = new Vector2(l.Center.X * 2 - (l.Center.X >= 0.5f ? 1 : 0), l.Center.Y);
                Stretch(l, 2f);
            }
        }
        return changed;
    }

    private static void Halve(Layer l, float at)
    {
        l.Center = new Vector2(l.Center.X / 2 + at, l.Center.Y);
        Stretch(l, 0.5f);
        l.Mask = l.Mask?.Clone();
        var corners = l.Bender.Active ? Projection.BentUvOutline(l) : Projection.UvCorners(l);
        if (l.Image == null || corners.All(c => c.X >= at - 1e-3f && c.X <= at + 0.5f + 1e-3f))
            return;
        var projection = new Projection(l);
        var mask = l.Mask ??= LayerMask.For(l.Image.Width, l.Image.Height);
        for (var y = 0; y < mask.Height; y++)
            for (var x = 0; x < mask.Width; x++)
                if (projection.ToUv(new Vector2((x + 0.5f) / mask.Width, (y + 0.5f) / mask.Height)).X is var tx && (tx < at || tx > at + 0.5f))
                    mask.Alpha[y * mask.Width + x] = 0;
        mask.Revision++;
    }

    private static void Stretch(Layer l, float k)
    {
        float c = MathF.Cos(l.Rotation), s = MathF.Sin(l.Rotation);
        Vector2 right = new(c * k, s), down = new(-s * k, c);
        l.Size = new Vector2(l.Size.X * right.Length(), l.Size.Y * down.Length());
        l.Rotation = MathF.Atan2(-down.X, down.Y);
    }

    public static RgbaImage TwiceSideBySide(RgbaImage src)
    {
        int row = src.Width * 4;
        var px = new byte[src.Pixels.Length * 2];
        for (var y = 0; y < src.Height; y++)
        {
            var line = src.Pixels.AsSpan(y * row, row);
            line.CopyTo(px.AsSpan(y * row * 2));
            line.CopyTo(px.AsSpan(y * row * 2 + row));
        }
        return new RgbaImage { Width = src.Width * 2, Height = src.Height, Pixels = px };
    }

    private static RgbaImage Fit(RgbaImage src, int width) => src.Width <= width ? src : WorkSize.Resize(src, width, src.Height);

    private static RgbaImage Together(RgbaImage src, bool relief)
    {
        int w = Math.Max(1, src.Width / 2);
        var px = new byte[w * src.Height * 4];
        for (var y = 0; y < src.Height; y++)
            for (var x = 0; x < w; x++)
            {
                int a = (y * src.Width + x) * 4, b = (y * src.Width + Math.Min(src.Width - 1, x + w)) * 4;
                var second = relief ? Math.Abs(src.Pixels[b] - PaintCanvas.FlatHeight) > Math.Abs(src.Pixels[a] - PaintCanvas.FlatHeight)
                                    : src.Pixels[b + 3] > src.Pixels[a + 3];
                src.Pixels.AsSpan(second ? b : a, 4).CopyTo(px.AsSpan((y * w + x) * 4));
            }
        return new RgbaImage { Width = w, Height = src.Height, Pixels = px };
    }

    private static LayerMask Twice(LayerMask m)
    {
        var step = m.Width * 2 > LayerMask.MaxSide ? 2 : 1;
        int half = m.Width / step, w = half * 2;
        var a = new byte[w * m.Height];
        for (var y = 0; y < m.Height; y++)
            for (var x = 0; x < half; x++)
                a[y * w + x] = a[y * w + x + half] = m.Alpha[y * m.Width + x * step];
        return new LayerMask { Width = w, Height = m.Height, Alpha = a };
    }

    private static LayerMask Together(LayerMask m)
    {
        int w = Math.Max(1, m.Width / 2);
        var a = new byte[w * m.Height];
        for (var y = 0; y < m.Height; y++)
            for (var x = 0; x < w; x++)
                a[y * w + x] = Math.Max(m.Alpha[y * m.Width + x], m.Alpha[y * m.Width + Math.Min(m.Width - 1, x + w)]);
        return new LayerMask { Width = w, Height = m.Height, Alpha = a };
    }
}
