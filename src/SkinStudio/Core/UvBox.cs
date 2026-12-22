using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

public enum ScaleMode
{
    Anchored,
    Free,
    Centered,
    CenteredFree,
}

public static class UvBox
{
    public const float MinSize = 0.002f;

    public static readonly Vector2[] HandleSigns =
    {
        new(-1, -1), new(1, -1), new(1, 1), new(-1, 1),
        new(0, -1), new(1, 0), new(0, 1), new(-1, 0),
    };

    public static bool IsCorner(int handle) => handle < 4;

    public static (Vector2 X, Vector2 Y) Axes(float rotation)
    {
        float c = MathF.Cos(rotation), s = MathF.Sin(rotation);
        return (new Vector2(c, s), new Vector2(-s, c));
    }

    public static Vector2[] Handles(Vector2 center, Vector2 size, float rotation)
    {
        var (ax, ay) = Axes(rotation);
        var h = new Vector2[HandleSigns.Length];
        for (var i = 0; i < h.Length; i++)
            h[i] = center + ax * (HandleSigns[i].X * size.X / 2) + ay * (HandleSigns[i].Y * size.Y / 2);
        return h;
    }

    public static bool Inside(Layer l, Vector2 uv)
    {
        if (l.Bender.Active && new Projection(l).Map(uv, default, default, out _, out _))
            return true;
        var (ax, ay) = Axes(l.Rotation);
        var d = uv - l.Center;
        return MathF.Abs(Vector2.Dot(d, ax)) <= l.Size.X / 2 && MathF.Abs(Vector2.Dot(d, ay)) <= l.Size.Y / 2;
    }

    public static Vector2 HalfBox(float rotation, Vector2 size)
    {
        float c = MathF.Abs(MathF.Cos(rotation)), s = MathF.Abs(MathF.Sin(rotation));
        return new Vector2(c * size.X + s * size.Y, s * size.X + c * size.Y) / 2;
    }

    public static bool Upright(float rotation)
    {
        var s = MathF.Abs(MathF.Sin(rotation));
        return s < 1e-3f || s > 1 - 1e-3f;
    }

    public static (Vector2 Center, Vector2 Size) Resize(Vector2 center, Vector2 size, float rotation, int handle, Vector2 mouse, ScaleMode mode)
    {
        var (ax, ay) = Axes(rotation);
        var sign = HandleSigns[handle];
        var centered = mode is ScaleMode.Centered or ScaleMode.CenteredFree;
        var proportional = IsCorner(handle) && mode is ScaleMode.Anchored or ScaleMode.Centered;
        var anchor = centered ? center : center - ax * (sign.X * size.X / 2) - ay * (sign.Y * size.Y / 2);
        var span = centered ? 2f : 1f;
        var d = mouse - anchor;
        var local = new Vector2(Vector2.Dot(d, ax) * sign.X, Vector2.Dot(d, ay) * sign.Y) * span;

        Vector2 next;
        if (proportional)
        {
            var k = Vector2.Dot(local, size) / MathF.Max(size.LengthSquared(), 1e-12f);
            var min = MathF.Max(MinSize / MathF.Max(size.X, 1e-6f), MinSize / MathF.Max(size.Y, 1e-6f));
            next = size * MathF.Max(k, min);
        }
        else
            next = new Vector2(sign.X != 0 ? MathF.Max(local.X, MinSize) : size.X, sign.Y != 0 ? MathF.Max(local.Y, MinSize) : size.Y);

        var newCenter = centered ? center : anchor + ax * (sign.X * next.X / 2) + ay * (sign.Y * next.Y / 2);
        return (newCenter, next);
    }

    public static List<(bool Vertical, float At)> SnapResize(ref Vector2 center, ref Vector2 size, float rotation, int handle, ScaleMode mode,
                                                             Func<bool, IReadOnlyList<float>> lines, Vector2 tolerance)
    {
        var guides = new List<(bool, float)>();
        if (!Upright(rotation))
            return guides;
        var (ax, ay) = Axes(rotation);
        var sign = HandleSigns[handle];
        var dir = ax * sign.X + ay * sign.Y;
        var signX = MathF.Sign(MathF.Round(dir.X));
        var signY = MathF.Sign(MathF.Round(dir.Y));
        var quarter = MathF.Abs(ax.Y) > 0.5f;
        var centered = mode is ScaleMode.Centered or ScaleMode.CenteredFree;
        var proportional = IsCorner(handle) && mode is ScaleMode.Anchored or ScaleMode.Centered;
        var half = HalfBox(rotation, size);
        var mid = center;

        (float Shift, float Line)? Best(bool x)
        {
            var s = x ? signX : signY;
            if (s == 0)
                return null;
            var edge = (x ? mid.X : mid.Y) + s * (x ? half.X : half.Y);
            var tol = x ? tolerance.X : tolerance.Y;
            (float, float)? best = null;
            foreach (var t in lines(x))
                if (MathF.Abs(t - edge) < tol && (best == null || MathF.Abs(t - edge) < MathF.Abs(best.Value.Item1)))
                    best = (t - edge, t);
            return best;
        }

        var bx = Best(true);
        var by = Best(false);
        if (proportional && bx != null && by != null)
        {
            if (MathF.Abs(bx.Value.Shift) / tolerance.X <= MathF.Abs(by.Value.Shift) / tolerance.Y)
                by = null;
            else
                bx = null;
        }

        var box = new Vector2(half.X * 2, half.Y * 2);
        var grow = Vector2.Zero;
        if (bx is { } sx)
        {
            grow.X = sx.Shift * signX * (centered ? 2 : 1);
            guides.Add((true, sx.Line));
        }
        if (by is { } sy)
        {
            grow.Y = sy.Shift * signY * (centered ? 2 : 1);
            guides.Add((false, sy.Line));
        }
        if (grow == Vector2.Zero)
            return guides;

        var newBox = box + grow;
        if (proportional)
        {
            var k = bx != null ? newBox.X / MathF.Max(box.X, 1e-6f) : newBox.Y / MathF.Max(box.Y, 1e-6f);
            newBox = box * k;
        }
        newBox = Vector2.Max(newBox, new Vector2(MinSize));
        var fixedMin = center - half;
        var fixedMax = center + half;
        Vector2 c;
        if (centered)
            c = center;
        else
            c = new Vector2(signX > 0 ? fixedMin.X + newBox.X / 2 : signX < 0 ? fixedMax.X - newBox.X / 2 : center.X,
                            signY > 0 ? fixedMin.Y + newBox.Y / 2 : signY < 0 ? fixedMax.Y - newBox.Y / 2 : center.Y);
        center = c;
        size = quarter ? new Vector2(newBox.Y, newBox.X) : newBox;
        return guides;
    }
}
