using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

public static class Placement
{
    public const float MaxStickerSize = 0.5f;

    public static bool FromUv(IEnumerable<BakeSurface> surfaces, Vector2 uv, out Vector3 position, out Vector3 normal, out float metresPerUv)
    {
        uv -= new Vector2(MathF.Floor(uv.X), MathF.Floor(uv.Y));
        foreach (var s in surfaces)
            for (var k = 0; k + 2 < s.Indices.Length; k += 3)
            {
                int i0 = s.Indices[k], i1 = s.Indices[k + 1], i2 = s.Indices[k + 2];
                Vector2 a = s.Uvs[i0], b = s.Uvs[i1], c = s.Uvs[i2];
                var shift = new Vector2(MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                a -= shift; b -= shift; c -= shift;
                var area = Cross(b - a, c - a);
                if (MathF.Abs(area) < 1e-12f)
                    continue;
                float w0 = Cross(b - uv, c - uv) / area, w1 = Cross(c - uv, a - uv) / area, w2 = 1 - w0 - w1;
                if (w0 < -1e-5f || w1 < -1e-5f || w2 < -1e-5f)
                    continue;
                position = s.Positions[i0] * w0 + s.Positions[i1] * w1 + s.Positions[i2] * w2;
                normal = s.Normals[i0] * w0 + s.Normals[i1] * w1 + s.Normals[i2] * w2;
                var world = Vector3.Cross(s.Positions[i1] - s.Positions[i0], s.Positions[i2] - s.Positions[i0]).Length();
                if (normal.LengthSquared() < 1e-12f)
                    normal = Vector3.Normalize(Vector3.Cross(s.Positions[i1] - s.Positions[i0], s.Positions[i2] - s.Positions[i0]));
                normal = Vector3.Normalize(normal);
                metresPerUv = MathF.Sqrt(world / MathF.Abs(area));
                return true;
            }
        position = normal = default;
        metresPerUv = 0;
        return false;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    public static Vector2? NearestUv(IEnumerable<BakeSurface> surfaces, Vector2 uv)
    {
        uv -= new Vector2(MathF.Floor(uv.X), MathF.Floor(uv.Y));
        Vector2? best = null;
        var bestD = float.MaxValue;
        foreach (var s in surfaces)
            foreach (var raw in s.Uvs)
            {
                var v = raw - new Vector2(MathF.Floor(raw.X), MathF.Floor(raw.Y));
                var d = Vector2.DistanceSquared(v, uv);
                if (d < bestD)
                {
                    bestD = d;
                    best = v;
                }
            }
        return best;
    }

    public static bool ToUv(IEnumerable<BakeSurface> surfaces, Vector3 position, out Vector2 uv, out float metresPerUv)
    {
        var best = float.MaxValue;
        uv = default;
        metresPerUv = 0;
        BakeSurface? bs = null;
        var bi = -1;
        foreach (var s in surfaces)
            for (var i = 0; i < s.Positions.Length; i++)
            {
                var d = Vector3.DistanceSquared(s.Positions[i], position);
                if (d < best)
                {
                    best = d;
                    bs = s;
                    bi = i;
                }
            }
        if (bs == null)
            return false;
        uv = bs.Uvs[bi];
        uv -= new Vector2(MathF.Floor(uv.X), MathF.Floor(uv.Y));
        for (var k = 0; k + 2 < bs.Indices.Length; k += 3)
        {
            if (bs.Indices[k] != bi && bs.Indices[k + 1] != bi && bs.Indices[k + 2] != bi)
                continue;
            int i0 = bs.Indices[k], i1 = bs.Indices[k + 1], i2 = bs.Indices[k + 2];
            var areaUv = MathF.Abs(Cross(bs.Uvs[i1] - bs.Uvs[i0], bs.Uvs[i2] - bs.Uvs[i0]));
            var world = Vector3.Cross(bs.Positions[i1] - bs.Positions[i0], bs.Positions[i2] - bs.Positions[i0]).Length();
            if (areaUv > 1e-12f)
            {
                metresPerUv = MathF.Sqrt(world / areaUv);
                break;
            }
        }
        return true;
    }

    public static void Aim(Layer layer, Vector3 position, Vector3 normal, Vector3 viewUp)
    {
        layer.Origin = position;
        if (normal.LengthSquared() > 1e-12f)
            layer.Direction = -Vector3.Normalize(normal);
        layer.Up = viewUp;
    }

    public static void Slide(Layer layer, float right, float up)
    {
        var f = Projection.Frame(layer);
        layer.Origin += f.Right * right + f.Up * up;
    }

    public static void Push(Layer layer, float outward) => layer.Origin += Projection.Frame(layer).Toward * outward;

    public static void Tilt(Layer layer, float lean, float swing)
    {
        var f = Projection.Frame(layer);
        var q = Quaternion.CreateFromAxisAngle(f.Up, swing) * Quaternion.CreateFromAxisAngle(f.Right, lean);
        layer.Direction = Vector3.Normalize(Vector3.Transform(-f.Toward, q));
        layer.Up = Vector3.Normalize(Vector3.Transform(f.Up, q));
    }

    public static float DefaultDepth(Vector2 worldSize) => Math.Clamp(MathF.Max(worldSize.X, worldSize.Y) * 0.5f, 0.02f, 0.25f);

    public static bool ToProjected(Layer layer, IEnumerable<BakeSurface> surfaces, Vector3 viewUp)
    {
        if (!FromUv(surfaces, layer.Center, out var p, out var n, out var scale)
            && !(NearestUv(surfaces, layer.Center) is { } near && FromUv(surfaces, near, out p, out n, out scale)))
            return false;
        Aim(layer, p, n, viewUp);
        var size = layer.Size * scale;
        var largest = MathF.Max(size.X, size.Y);
        layer.WorldSize = largest > MaxStickerSize ? size * (MaxStickerSize / largest) : size;
        layer.Depth = DefaultDepth(layer.WorldSize);
        layer.Mode = PlacementMode.Projected;
        (layer.From, layer.CheckPlace) = (string.Empty, false);
        return true;
    }

    public static bool ToUv(Layer layer, IEnumerable<BakeSurface> surfaces, string groupKey)
    {
        if (!ToUv(surfaces, layer.Origin, out var uv, out var scale) || scale <= 0)
            return false;
        layer.Center = uv;
        layer.Size = Vector2.Max(layer.WorldSize / scale, new Vector2(0.002f));
        layer.GroupKey = groupKey;
        layer.Mode = PlacementMode.Uv;
        (layer.From, layer.CheckPlace) = (string.Empty, false);
        return true;
    }
}
