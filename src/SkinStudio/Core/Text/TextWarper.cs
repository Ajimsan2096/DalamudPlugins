using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>Bends a text as a whole. The box is the one of the text; y goes down and positive bends go up.</summary>
public sealed class TextWarper
{
    private readonly TextStyle style;
    private readonly Vector2 centre, half;

    public bool Active { get; }

    public TextWarper(TextStyle style, Vector2 min, Vector2 max)
    {
        this.style = style;
        centre = (min + max) / 2;
        half = Vector2.Max((max - min) / 2, new Vector2(1e-3f));
        Active = style.Warp != TextWarp.None && MathF.Abs(style.WarpBend) > 1e-3f || MathF.Abs(style.WarpAcross) > 1e-3f || MathF.Abs(style.WarpDown) > 1e-3f;
    }

    public Vector2 Bend(Vector2 p)
    {
        if (!Active)
            return p;
        var d = p - centre;
        float u = d.X / half.X, v = d.Y / half.Y, b = style.WarpBend, h = half.Y * 2, w = half.X * 2;
        float cu = MathF.Cos(Math.Clamp(u, -1, 1) * MathF.PI / 2), cv = MathF.Cos(Math.Clamp(v, -1, 1) * MathF.PI / 2);
        // Bent by how wide it is, or a long line of small letters would hardly move.
        var rise = b * MathF.Max(h, w * 0.35f);
        switch (style.Warp)
        {
            case TextWarp.Arc:
                d = Around(d, b * MathF.PI, w);
                break;
            case TextWarp.Circle:
                d = Around(d, MathF.CopySign(MathF.Max(MathF.Abs(b), 0.02f), b) * MathF.Tau, w);
                break;
            case TextWarp.ArcLower:
                d.Y += rise * cu * (v + 1) / 2;
                break;
            case TextWarp.ArcUpper:
                d.Y -= rise * cu * (1 - v) / 2;
                break;
            case TextWarp.Arch:
                d.Y -= rise * cu;
                break;
            case TextWarp.Bulge:
                d.Y *= 1 + b * cu * 1.2f;
                break;
            case TextWarp.ShellLower:
                d.X *= 1 + b * 0.35f * (v + 1) / 2;
                d.Y += rise * 0.7f * cu * (v + 1) / 2;
                break;
            case TextWarp.ShellUpper:
                d.X *= 1 + b * 0.35f * (1 - v) / 2;
                d.Y -= rise * 0.7f * cu * (1 - v) / 2;
                break;
            case TextWarp.Flag:
                d.Y -= rise * 0.5f * MathF.Sin(u * MathF.PI);
                break;
            case TextWarp.Wave:
                d.Y -= rise * 0.4f * MathF.Sin(u * MathF.Tau);
                break;
            case TextWarp.Fish:
                // A body and a tail: wide, narrow and wide again.
                d.Y *= 1 + b * 0.8f * MathF.Sin((u * 0.75f + 0.75f) * MathF.PI);
                break;
            case TextWarp.Rise:
                d.Y -= rise * 0.5f * MathF.Sin(Math.Clamp(u, -1, 1) * MathF.PI / 2);
                break;
            case TextWarp.Fisheye:
                d *= 1 + b * 0.8f * MathF.Max(0, 1 - (u * u + v * v) / 2);
                break;
            case TextWarp.Inflate:
                d.X *= 1 + b * 0.35f * cv;
                d.Y *= 1 + b * 0.7f * cu;
                break;
            case TextWarp.Squeeze:
                d.X *= 1 - b * 0.4f * cv;
                d.Y *= 1 + b * 0.4f * (1 - cu);
                break;
            case TextWarp.Twist:
                var turn = b * MathF.PI * MathF.Max(0, 1 - MathF.Sqrt(u * u + v * v * 0.25f));
                d = new Vector2(d.X * MathF.Cos(turn) - d.Y * MathF.Sin(turn), d.X * MathF.Sin(turn) + d.Y * MathF.Cos(turn));
                break;
        }
        d.Y *= 1 + style.WarpAcross * Math.Clamp(d.X / half.X, -1.2f, 1.2f) * 0.8f;
        d.X *= 1 + style.WarpDown * Math.Clamp(d.Y / half.Y, -1.2f, 1.2f) * 0.8f;
        return centre + d;
    }

    /// <summary>Along an arc as long as the text: the ends of a positive one go down.</summary>
    private static Vector2 Around(Vector2 d, float angle, float width)
    {
        // Hardly bent: the circle would be too large to count with.
        if (MathF.Abs(angle) < 5e-3f)
            return d;
        var r = width / angle;
        var a = d.X / r;
        return new Vector2((r - d.Y) * MathF.Sin(a), r - (r - d.Y) * MathF.Cos(a));
    }

    /// <summary>For letters that keep their shape: where the warp takes this point, and how it turns there.</summary>
    public Matrix3x2 Rigid(Vector2 at, float reach)
    {
        var to = Bend(at);
        var along = Bend(at + new Vector2(reach, 0)) - Bend(at - new Vector2(reach, 0));
        var turn = along.LengthSquared() > 1e-8f ? MathF.Atan2(along.Y, along.X) : 0f;
        return Matrix3x2.CreateTranslation(-at) * Matrix3x2.CreateRotation(turn) * Matrix3x2.CreateTranslation(to);
    }
}
