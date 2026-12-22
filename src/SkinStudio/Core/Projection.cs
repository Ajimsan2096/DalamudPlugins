using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// Where a layer lands: maps a point of the skin to a position in the layer's picture (s, t in 0–1, top-left origin)
/// and gives the picture's axes there, so normal maps can be turned into the skin's own directions.
/// </summary>
public readonly struct Projection
{
    private readonly PlacementMode mode;
    // UV placement
    private readonly Vector2 center, uvRight, uvDown, invSize;
    // 3D placement
    private readonly Vector3 origin, right, down, toward;
    private readonly float invW, invH, depth, minCos;
    private readonly bool mirror;
    private readonly Bender bender;
    // Wrapped around a limb: its axis, the sticker's place on it, and the picture's axes on the unrolled skin.
    private readonly bool wrapped;
    private readonly Vector3 limbCenter, limbAxis, around0, out0;
    private readonly float limbRadius, tolerance, h0;
    private readonly Vector2 rightU, downU;

    /// <param name="limb">For a wrapped layer, the limb under it (see <see cref="LimbFit.Fit"/>); without one it is projected flat.</param>
    public Projection(Layer layer, LimbFit? limb = null)
    {
        mode = layer.Mode;
        mirror = layer.Mirror;
        bender = layer.Bender;
        float c = MathF.Cos(layer.Rotation), s = MathF.Sin(layer.Rotation);
        center = layer.Center;
        // Texture space has v pointing down, so a positive angle turns the picture clockwise on screen.
        uvRight = new Vector2(c, s);
        uvDown = new Vector2(-s, c);
        invSize = new Vector2(1f / MathF.Max(1e-6f, layer.Size.X), 1f / MathF.Max(1e-6f, layer.Size.Y));

        origin = layer.Origin;
        (var r0, var up, toward) = Frame(layer);
        var d0 = -up;
        right = r0 * c + d0 * s;
        down = -r0 * s + d0 * c;
        invW = 1f / MathF.Max(1e-6f, layer.WorldSize.X);
        invH = 1f / MathF.Max(1e-6f, layer.WorldSize.Y);
        depth = MathF.Max(1e-4f, layer.Depth);
        minCos = MathF.Cos(Math.Clamp(layer.MaxAngle, 1f, 179f) * MathF.PI / 180f);

        if (mode == PlacementMode.Projected && layer.Wrap && limb is { } f)
        {
            wrapped = true;
            limbCenter = f.Center;
            limbAxis = f.Axis;
            limbRadius = f.Radius;
            tolerance = f.Radius * 0.6f + 0.01f;
            var radial = origin - f.Center;
            h0 = Vector3.Dot(radial, f.Axis);
            radial -= f.Axis * h0;
            out0 = SafeNormalize(radial, toward);
            around0 = Vector3.Cross(f.Axis, out0);
            // The picture's width goes around the limb and its height along it, whatever the view (a band makes a ring
            // even on the sloping arms of the body's pose), turned the way that matches the view best without
            // mirroring it; the rotation then turns it from there. In (around, along) the view's right × down points
            // into the body, so the picture's axes are (±1, 0) and (0, ∓1).
            var sign = Vector3.Dot(r0, around0) - Vector3.Dot(d0, f.Axis) >= 0 ? 1f : -1f;
            var baseRight = new Vector2(sign, 0);
            var baseDown = new Vector2(0, -sign);
            rightU = baseRight * c + baseDown * s;
            downU = -baseRight * s + baseDown * c;
        }
    }

    /// <summary>True when the layer is rolled around a limb.</summary>
    public bool Wrapped => wrapped;

    public PlacementMode Mode => mode;

    private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : fallback;

    /// <summary>
    /// Picture coordinates for a texel at <paramref name="uv"/> (texture space) on a surface point; null outside the
    /// picture. <paramref name="weight"/> fades surfaces turned away from a 3D projection.
    /// </summary>
    public bool Map(Vector2 uv, Vector3 position, Vector3 normal, out Vector2 st, out float weight)
    {
        weight = 1f;
        if (mode == PlacementMode.Uv)
        {
            var d = uv - center;
            st = bender.Unbend(new Vector2(Vector2.Dot(d, uvRight), Vector2.Dot(d, uvDown))) * invSize + new Vector2(0.5f);
        }
        else if (wrapped)
        {
            var q = position - limbCenter;
            var h = Vector3.Dot(q, limbAxis);
            var radial = q - limbAxis * h;
            var len = radial.Length();
            if (len < 1e-5f || MathF.Abs(len - limbRadius) > tolerance)
            {
                st = default;
                return false;
            }
            var outward = radial / len;
            // Only the outside of the limb (not the other side of a nearby arm or the torso facing it).
            if (normal.LengthSquared() > 1e-8f && Vector3.Dot(Vector3.Normalize(normal), outward) < 0.2f)
            {
                st = default;
                return false;
            }
            var angle = MathF.Atan2(Vector3.Dot(outward, around0), Vector3.Dot(outward, out0));
            var u = new Vector2(angle * limbRadius, h - h0);
            st = bender.Unbend(new Vector2(Vector2.Dot(u, rightU), Vector2.Dot(u, downU))) * new Vector2(invW, invH) + new Vector2(0.5f);
        }
        else
        {
            var d = position - origin;
            if (MathF.Abs(Vector3.Dot(d, toward)) > depth)
            {
                st = default;
                return false;
            }
            var facing = normal.LengthSquared() > 1e-8f ? Vector3.Dot(Vector3.Normalize(normal), toward) : 1f;
            if (facing <= minCos)
            {
                st = default;
                return false;
            }
            // Soft edge over the last 15° before the limit, so the cut-off is not a hard line.
            var soft = MathF.Cos(MathF.Max(0f, MathF.Acos(Math.Clamp(minCos, -1f, 1f)) - 15f * MathF.PI / 180f));
            weight = soft > minCos ? Math.Clamp((facing - minCos) / (soft - minCos), 0f, 1f) : 1f;
            st = bender.Unbend(new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, down))) * new Vector2(invW, invH) + new Vector2(0.5f);
        }
        if (mirror)
            st.X = 1f - st.X;
        return st.X is >= 0f and <= 1f && st.Y is >= 0f and <= 1f;
    }

    /// <summary>
    /// Turns a normal from the picture's tangent space (x right, y down, z out: the game's convention) into the skin's
    /// tangent space at a texel, given the texel's tangent frame (t = along +u, b = along +v, n = normal).
    /// <paramref name="st"/>: the texel's place in the picture (<see cref="Map"/>), which says how far a bend turned it there (its middle when not given).
    /// </summary>
    public Vector3 ToSkinTangent(Vector3 pic, Vector3 t, Vector3 b, Vector3 n, Vector2? st = null)
    {
        if (mirror)
            pic.X = -pic.X;
        if (bender.Active)
        {
            var (sin, cos) = MathF.SinCos(bender.Turn(FromPicture(st ?? new Vector2(0.5f))));
            pic = new Vector3(pic.X * cos - pic.Y * sin, pic.X * sin + pic.Y * cos, pic.Z);
        }
        if (mode == PlacementMode.Uv)
        {
            var xy = uvRight * pic.X + uvDown * pic.Y;
            return new Vector3(xy.X, xy.Y, pic.Z);
        }
        if (wrapped)
        {
            var around = SafeNormalize(Vector3.Cross(limbAxis, n), t);
            var w = (around * rightU.X + limbAxis * rightU.Y) * pic.X + (around * downU.X + limbAxis * downU.Y) * pic.Y + n * pic.Z;
            return new Vector3(Vector3.Dot(w, t), Vector3.Dot(w, b), Vector3.Dot(w, n));
        }
        // Like a sticker laid on the skin: the picture's right and down are laid along the surface (projected onto its
        // tangent plane) and its "out" is the skin's own normal, so a flat pixel stays flat where the body curves.
        // (Taking "out" as the projection direction tilted every flat pixel on a curve: a coloured rectangle on the
        // normal map and a dark patch on the body.)
        var (sr, sd) = OnSurface(right, down, n);
        var world = sr * pic.X + sd * pic.Y + n * pic.Z;
        return new Vector3(Vector3.Dot(world, t), Vector3.Dot(world, b), Vector3.Dot(world, n));
    }

    /// <summary>A place in the picture (0–1) from the centre of the layer's box, before it is bent.</summary>
    private Vector2 FromPicture(Vector2 st)
    {
        if (mirror)
            st.X = 1f - st.X;
        return (st - new Vector2(0.5f)) / (mode == PlacementMode.Uv ? invSize : new Vector2(invW, invH));
    }

    /// <summary>UV placement: where a place in the picture (0–1) is on the texture (the inverse of <see cref="Map"/>).</summary>
    public Vector2 ToUv(Vector2 st)
    {
        var p = bender.Bend(FromPicture(st));
        return center + uvRight * p.X + uvDown * p.Y;
    }

    /// <summary>A bent layer's outline on the texture (clockwise from the picture's top left).</summary>
    public static Vector2[] BentUvOutline(Layer layer)
    {
        var p = new Projection(layer);
        return Array.ConvertAll(layer.Bender.Outline(layer.Size), o => p.center + p.uvRight * o.X + p.uvDown * o.Y);
    }

    /// <summary>A bent layer's outline on the plane of its box on the body (3D placement).</summary>
    public static Vector3[] BentWorldOutline(Layer layer)
    {
        var p = new Projection(layer);
        return Array.ConvertAll(layer.Bender.Outline(layer.WorldSize), o => p.origin + p.right * o.X + p.down * o.Y);
    }

    /// <summary>
    /// The picture's right and down laid on a surface with normal <paramref name="n"/>: projected onto its tangent
    /// plane and made perpendicular, keeping their sides. Where the surface is seen edge-on, a fallback around n.
    /// </summary>
    private static (Vector3 Right, Vector3 Down) OnSurface(Vector3 right, Vector3 down, Vector3 n)
    {
        var r = right - n * Vector3.Dot(right, n);
        var d = down - n * Vector3.Dot(down, n);
        if (r.LengthSquared() < 1e-8f && d.LengthSquared() < 1e-8f)
            return (right, down);
        if (r.LengthSquared() >= d.LengthSquared())
        {
            r = Vector3.Normalize(r);
            var side = Vector3.Cross(n, r);
            d = Vector3.Dot(side, down) >= 0 ? side : -side;
        }
        else
        {
            d = Vector3.Normalize(d);
            var side = Vector3.Cross(d, n);
            r = Vector3.Dot(side, right) >= 0 ? side : -side;
        }
        return (r, d);
    }

    /// <summary>The picture's corners in texture space (UV placement), clockwise from top-left.</summary>
    public static Vector2[] UvCorners(Layer layer)
    {
        float c = MathF.Cos(layer.Rotation), s = MathF.Sin(layer.Rotation);
        var r = new Vector2(c, s) * layer.Size.X * 0.5f;
        var d = new Vector2(-s, c) * layer.Size.Y * 0.5f;
        return new[] { layer.Center - r - d, layer.Center + r - d, layer.Center + r + d, layer.Center - r + d };
    }

    /// <summary>The picture's corners on the body (3D placement), clockwise from top-left, at its centre's depth.</summary>
    /// <summary>
    /// For a layer rolled around a limb: the outline of its picture on the limb (each side in <paramref name="steps"/>
    /// pieces, so it curves round it), else null. What the 3D view draws to show where a band paints.
    /// </summary>
    public Vector3[]? WrappedOutline(int steps = 16)
    {
        if (!wrapped)
            return null;
        var corners = new[] { Vector2.Zero, Vector2.UnitX, Vector2.One, Vector2.UnitY };
        var points = new Vector3[4 * steps];
        for (var side = 0; side < 4; side++)
            for (var k = 0; k < steps; k++)
            {
                var st = Vector2.Lerp(corners[side], corners[(side + 1) % 4], k / (float)steps);
                // The inverse of Map: picture coordinates back to (around, along) on the unrolled skin.
                var at = bender.Bend((st - new Vector2(0.5f)) / new Vector2(invW, invH));
                var u = rightU * at.X + downU * at.Y;
                var angle = u.X / MathF.Max(1e-4f, limbRadius);
                var outward = out0 * MathF.Cos(angle) + around0 * MathF.Sin(angle);
                points[side * steps + k] = limbCenter + limbAxis * (h0 + u.Y) + outward * limbRadius;
            }
        return points;
    }

    public static Vector3[] WorldCorners(Layer layer)
    {
        var p = new Projection(layer);
        var r = p.right * layer.WorldSize.X * 0.5f;
        var d = p.down * layer.WorldSize.Y * 0.5f;
        var o = layer.Origin;
        return new[] { o - r - d, o + r - d, o + r + d, o - r + d };
    }

    /// <summary>
    /// A 3D placement's own frame before its rotation: right and up across the picture, and toward = from the body
    /// towards the viewer (against <see cref="Layer.Direction"/>).
    /// </summary>
    public static (Vector3 Right, Vector3 Up, Vector3 Toward) Frame(Layer layer)
    {
        var toward = -SafeNormalize(layer.Direction, -Vector3.UnitZ);
        var up = layer.Up - toward * Vector3.Dot(layer.Up, toward);
        up = SafeNormalize(up, MathF.Abs(toward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitZ);
        if (up.LengthSquared() < 0.5f)
            up = SafeNormalize(Vector3.UnitY - toward * toward.Y, Vector3.UnitZ);
        // Right-handed view: right = up × toward (looking along -toward).
        var right = Vector3.Normalize(Vector3.Cross(up, toward));
        return (right, up, toward);
    }

    /// <summary>The picture's right and down directions on the body (3D placement).</summary>
    public static (Vector3 Right, Vector3 Down) Axes(Layer layer)
    {
        var p = new Projection(layer);
        return (p.right, p.down);
    }

    /// <summary>A radius around <see cref="Layer.Origin"/> that holds everything a 3D placement can reach.</summary>
    public static float WorldRadius(Layer layer) =>
        new Vector2(layer.Bender.Reach(layer.WorldSize), layer.Depth).Length();
}
