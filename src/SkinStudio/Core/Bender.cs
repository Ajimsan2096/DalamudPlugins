using System;
using System.Numerics;

namespace SkinStudio.Core;

public readonly struct Bender
{
    public const float Max = 300f * MathF.PI / 180f;

    private readonly float radius, side;
    private readonly bool tall;

    public Bender(float angle, float length, bool tall)
    {
        angle = Math.Clamp(angle, -Max, Max);
        Active = MathF.Abs(angle) > 1e-3f && length > 1e-7f;
        radius = Active ? length / angle : 0f;
        side = MathF.Sign(radius);
        this.tall = tall;
    }

    public bool Active { get; }

    public Vector2 Bend(Vector2 p)
    {
        if (!Active)
            return p;
        p = Lying(p);
        var (sin, cos) = MathF.SinCos(p.X / radius);
        var r = radius - (p.Y * side > MathF.Abs(radius) ? radius : p.Y);
        return Lying(new Vector2(r * sin, radius - r * cos));
    }

    public Vector2 Unbend(Vector2 p)
    {
        if (!Active)
            return p;
        p = Lying(p);
        var d = new Vector2(p.X, p.Y - radius);
        return Lying(new Vector2(MathF.Atan2(d.X * side, -d.Y * side) * radius, radius - side * d.Length()));
    }

    public float Turn(Vector2 flat) => !Active ? 0f : tall ? -flat.Y / radius : flat.X / radius;

    public Vector2[] Outline(Vector2 size, int steps = 24)
    {
        Span<Vector2> c = stackalloc[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f) };
        var points = new Vector2[4 * steps];
        for (var e = 0; e < 4; e++)
            for (var k = 0; k < steps; k++)
                points[e * steps + k] = Bend(Vector2.Lerp(c[e], c[(e + 1) % 4], k / (float)steps) * size);
        return points;
    }

    public float Reach(Vector2 size)
    {
        if (!Active)
            return size.Length() / 2;
        var far = 0f;
        foreach (var p in Outline(size))
            far = MathF.Max(far, p.Length());
        return far * 1.01f;
    }

    private Vector2 Lying(Vector2 p) => tall ? new Vector2(p.Y, p.X) : p;
}
