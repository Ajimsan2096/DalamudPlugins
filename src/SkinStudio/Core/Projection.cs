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

    public Projection(Layer layer)
    {
        mode = layer.Mode;
        mirror = layer.Mirror;
        float c = MathF.Cos(layer.Rotation), s = MathF.Sin(layer.Rotation);
        center = layer.Center;
        // Texture space has v pointing down, so a positive angle turns the picture clockwise on screen.
        uvRight = new Vector2(c, s);
        uvDown = new Vector2(-s, c);
        invSize = new Vector2(1f / MathF.Max(1e-6f, layer.Size.X), 1f / MathF.Max(1e-6f, layer.Size.Y));

        origin = layer.Origin;
        toward = -SafeNormalize(layer.Direction, -Vector3.UnitZ); // from the body towards the viewer
        var up = layer.Up - toward * Vector3.Dot(layer.Up, toward);
        up = SafeNormalize(up, MathF.Abs(toward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitZ);
        if (up.LengthSquared() < 0.5f)
            up = SafeNormalize(Vector3.UnitY - toward * toward.Y, Vector3.UnitZ);
        // Right-handed view: right = up × toward (looking along -toward).
        var r0 = Vector3.Normalize(Vector3.Cross(up, toward));
        var d0 = -up;
        right = r0 * c + d0 * s;
        down = -r0 * s + d0 * c;
        invW = 1f / MathF.Max(1e-6f, layer.WorldSize.X);
        invH = 1f / MathF.Max(1e-6f, layer.WorldSize.Y);
        depth = MathF.Max(1e-4f, layer.Depth);
        minCos = MathF.Cos(Math.Clamp(layer.MaxAngle, 1f, 179f) * MathF.PI / 180f);
    }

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
            st = new Vector2(Vector2.Dot(d, uvRight) * invSize.X + 0.5f, Vector2.Dot(d, uvDown) * invSize.Y + 0.5f);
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
            st = new Vector2(Vector3.Dot(d, right) * invW + 0.5f, Vector3.Dot(d, down) * invH + 0.5f);
        }
        if (mirror)
            st.X = 1f - st.X;
        return st.X is >= 0f and <= 1f && st.Y is >= 0f and <= 1f;
    }

    /// <summary>
    /// Turns a normal from the picture's tangent space (x right, y down, z out: the game's convention) into the skin's
    /// tangent space at a texel, given the texel's tangent frame (t = along +u, b = along +v, n = normal).
    /// </summary>
    public Vector3 ToSkinTangent(Vector3 pic, Vector3 t, Vector3 b, Vector3 n)
    {
        if (mirror)
            pic.X = -pic.X;
        if (mode == PlacementMode.Uv)
        {
            var xy = uvRight * pic.X + uvDown * pic.Y;
            return new Vector3(xy.X, xy.Y, pic.Z);
        }
        var world = right * pic.X + down * pic.Y + toward * pic.Z;
        return new Vector3(Vector3.Dot(world, t), Vector3.Dot(world, b), Vector3.Dot(world, n));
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
    public static Vector3[] WorldCorners(Layer layer)
    {
        var p = new Projection(layer);
        var r = p.right * layer.WorldSize.X * 0.5f;
        var d = p.down * layer.WorldSize.Y * 0.5f;
        var o = layer.Origin;
        return new[] { o - r - d, o + r - d, o + r + d, o - r + d };
    }

    /// <summary>A radius around <see cref="Layer.Origin"/> that holds everything a 3D placement can reach.</summary>
    public static float WorldRadius(Layer layer) =>
        MathF.Sqrt(layer.WorldSize.X * layer.WorldSize.X / 4 + layer.WorldSize.Y * layer.WorldSize.Y / 4 + layer.Depth * layer.Depth);
}
