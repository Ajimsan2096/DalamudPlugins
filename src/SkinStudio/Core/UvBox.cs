using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>How a handle of a flat layer is dragged.</summary>
public enum ScaleMode
{
    /// <summary>The opposite corner (or edge) stays put; corners keep the proportions.</summary>
    Anchored,
    /// <summary>The opposite corner stays put; width and height change on their own (Shift).</summary>
    Free,
    /// <summary>The centre stays put, both sides grow alike (Ctrl).</summary>
    Centered,
    /// <summary>The centre stays put; width and height change on their own (Ctrl+Shift).</summary>
    CenteredFree,
}

/// <summary>A flat layer's box on the texture: hit tests, handles and resizing, in texture coordinates (0–1).</summary>
public static class UvBox
{
    /// <summary>Smallest width or height a layer can be resized to.</summary>
    public const float MinSize = 0.002f;

    /// <summary>
    /// Where each handle sits in the layer's own frame: corners 0–3 clockwise from top-left (as
    /// <see cref="Projection.UvCorners"/>), then the middles of the top, right, bottom and left edges (4–7).
    /// </summary>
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

    /// <summary>The eight handles of a box.</summary>
    public static Vector2[] Handles(Vector2 center, Vector2 size, float rotation)
    {
        var (ax, ay) = Axes(rotation);
        var h = new Vector2[HandleSigns.Length];
        for (var i = 0; i < h.Length; i++)
            h[i] = center + ax * (HandleSigns[i].X * size.X / 2) + ay * (HandleSigns[i].Y * size.Y / 2);
        return h;
    }

    /// <summary>In the layer's box, or on its picture where a bend takes it out of the box.</summary>
    public static bool Inside(Layer l, Vector2 uv)
    {
        if (l.Bender.Active && new Projection(l).Map(uv, default, default, out _, out _))
            return true;
        var (ax, ay) = Axes(l.Rotation);
        var d = uv - l.Center;
        return MathF.Abs(Vector2.Dot(d, ax)) <= l.Size.X / 2 && MathF.Abs(Vector2.Dot(d, ay)) <= l.Size.Y / 2;
    }

    /// <summary>Half the width and height of the upright box around a (turned) layer.</summary>
    public static Vector2 HalfBox(float rotation, Vector2 size)
    {
        float c = MathF.Abs(MathF.Cos(rotation)), s = MathF.Abs(MathF.Sin(rotation));
        return new Vector2(c * size.X + s * size.Y, s * size.X + c * size.Y) / 2;
    }

    /// <summary>True when the layer is turned by a multiple of 90° (its edges run along the texture's).</summary>
    public static bool Upright(float rotation)
    {
        var s = MathF.Abs(MathF.Sin(rotation));
        return s < 1e-3f || s > 1 - 1e-3f;
    }

    /// <summary>
    /// The box after dragging <paramref name="handle"/> to <paramref name="mouse"/>, from the box at the start of the
    /// drag. Corners resize both sides, edges one; the box never turns inside out.
    /// </summary>
    public static (Vector2 Center, Vector2 Size) Resize(Vector2 center, Vector2 size, float rotation, int handle, Vector2 mouse, ScaleMode mode)
    {
        var (ax, ay) = Axes(rotation);
        var sign = HandleSigns[handle];
        var centered = mode is ScaleMode.Centered or ScaleMode.CenteredFree;
        var proportional = IsCorner(handle) && mode is ScaleMode.Anchored or ScaleMode.Centered;
        // The fixed point: the opposite handle, or the centre.
        var anchor = centered ? center : center - ax * (sign.X * size.X / 2) - ay * (sign.Y * size.Y / 2);
        var span = centered ? 2f : 1f;
        var d = mouse - anchor;
        var local = new Vector2(Vector2.Dot(d, ax) * sign.X, Vector2.Dot(d, ay) * sign.Y) * span;

        Vector2 next;
        if (proportional)
        {
            // Along the diagonal: the projection of the mouse onto it.
            var k = Vector2.Dot(local, size) / MathF.Max(size.LengthSquared(), 1e-12f);
            var min = MathF.Max(MinSize / MathF.Max(size.X, 1e-6f), MinSize / MathF.Max(size.Y, 1e-6f));
            next = size * MathF.Max(k, min);
        }
        else
            next = new Vector2(sign.X != 0 ? MathF.Max(local.X, MinSize) : size.X, sign.Y != 0 ? MathF.Max(local.Y, MinSize) : size.Y);

        var newCenter = centered ? center : anchor + ax * (sign.X * next.X / 2) + ay * (sign.Y * next.Y / 2);
        return (newCenter, next);
    }

    /// <summary>
    /// Snaps the edges a resize moved onto the nearest line (texture edges and centre, other layers), when the layer is
    /// upright and one is within <paramref name="tolerance"/> (texture units per axis). Corners that keep proportions
    /// snap on the closer axis and scale the other along. Returns the lines used, for drawing.
    /// </summary>
    public static List<(bool Vertical, float At)> SnapResize(ref Vector2 center, ref Vector2 size, float rotation, int handle, ScaleMode mode,
                                                             Func<bool, IReadOnlyList<float>> lines, Vector2 tolerance)
    {
        var guides = new List<(bool, float)>();
        if (!Upright(rotation))
            return guides;
        var (ax, ay) = Axes(rotation);
        var sign = HandleSigns[handle];
        // The handle's direction in texture axes (a turned-by-90° box swaps them).
        var dir = ax * sign.X + ay * sign.Y;
        var signX = MathF.Sign(MathF.Round(dir.X));
        var signY = MathF.Sign(MathF.Round(dir.Y));
        var quarter = MathF.Abs(ax.Y) > 0.5f; // turned by ±90°: the layer's width runs along the texture's height
        var centered = mode is ScaleMode.Centered or ScaleMode.CenteredFree;
        var proportional = IsCorner(handle) && mode is ScaleMode.Anchored or ScaleMode.Centered;
        var half = HalfBox(rotation, size);
        var mid = center;

        // Best line per texture axis: (shift of the moving edge, the line).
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
            // Only the closer one, relative to the tolerance.
            if (MathF.Abs(bx.Value.Shift) / tolerance.X <= MathF.Abs(by.Value.Shift) / tolerance.Y)
                by = null;
            else
                bx = null;
        }

        var box = new Vector2(half.X * 2, half.Y * 2); // upright extent along the texture's axes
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
        // Fixed side stays where it was.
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
