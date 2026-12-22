using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Bends a picture into an arc: the line through its middle becomes part of a circle of the same length, with its
/// middle where it was, and what is above and below follows it. Works on flat places from the picture's centre (x
/// right, y down, any unit). A positive bend takes the ends down (an arch); along the height, towards the right.
/// </summary>
public readonly struct Bender
{
    /// <summary>The most a picture can be bent (radians, end to end): short of a full circle, so the ends never cross.</summary>
    public const float Max = 300f * MathF.PI / 180f;

    private readonly float radius, side;
    private readonly bool tall;

    /// <param name="angle">How far one end is turned from the other (radians).</param>
    /// <param name="length">Length of the side that bends.</param>
    /// <param name="tall">The height bends (a tall picture), not the width.</param>
    public Bender(float angle, float length, bool tall)
    {
        angle = Math.Clamp(angle, -Max, Max);
        Active = MathF.Abs(angle) > 1e-3f && length > 1e-7f;
        radius = Active ? length / angle : 0f;
        side = MathF.Sign(radius);
        this.tall = tall;
    }

    public bool Active { get; }

    /// <summary>Where a place of the flat picture goes when it is bent.</summary>
    public Vector2 Bend(Vector2 p)
    {
        if (!Active)
            return p;
        p = Lying(p);
        var (sin, cos) = MathF.SinCos(p.X / radius);
        // Past the centre of the circle there is no room left: it gathers there.
        var r = radius - (p.Y * side > MathF.Abs(radius) ? radius : p.Y);
        return Lying(new Vector2(r * sin, radius - r * cos));
    }

    /// <summary>The place of the flat picture that is at <paramref name="p"/> once bent.</summary>
    public Vector2 Unbend(Vector2 p)
    {
        if (!Active)
            return p;
        p = Lying(p);
        var d = new Vector2(p.X, p.Y - radius);
        return Lying(new Vector2(MathF.Atan2(d.X * side, -d.Y * side) * radius, radius - side * d.Length()));
    }

    /// <summary>How far the picture is turned (radians, clockwise) around a place of the flat picture.</summary>
    public float Turn(Vector2 flat) => !Active ? 0f : tall ? -flat.Y / radius : flat.X / radius;

    /// <summary>The outline of a picture of this size once bent, clockwise from its top left, each side in <paramref name="steps"/> pieces.</summary>
    public Vector2[] Outline(Vector2 size, int steps = 24)
    {
        Span<Vector2> c = stackalloc[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f) };
        var points = new Vector2[4 * steps];
        for (var e = 0; e < 4; e++)
            for (var k = 0; k < steps; k++)
                points[e * steps + k] = Bend(Vector2.Lerp(c[e], c[(e + 1) % 4], k / (float)steps) * size);
        return points;
    }

    /// <summary>How far a picture of this size reaches from its centre once bent.</summary>
    public float Reach(Vector2 size)
    {
        if (!Active)
            return size.Length() / 2;
        var far = 0f;
        foreach (var p in Outline(size))
            far = MathF.Max(far, p.Length());
        return far * 1.01f; // between two points of the outline
    }

    /// <summary>A tall picture is bent as one lying down, with x and y exchanged.</summary>
    private Vector2 Lying(Vector2 p) => tall ? new Vector2(p.Y, p.X) : p;
}
