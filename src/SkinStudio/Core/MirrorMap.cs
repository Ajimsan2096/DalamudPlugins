using System;
using System.Collections.Generic;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// The other side of a skin: for a point of the body (or of its texture) the matching point on the other side,
/// left ↔ right (x → −x, see <see cref="Symmetry"/>), as a body point and as a texture position. Used to paint a
/// stroke on both sides at once and to move or copy a flat layer to the other side of the body.
/// <para>
/// The reflected point is put back on the skin (the nearest point of its triangles), so a body that is not exactly
/// symmetric still works; farther than <see cref="Tolerance"/> from any skin there is no other side.
/// </para>
/// </summary>
public sealed class MirrorMap
{
    /// <summary>How far (metres) the reflection of a point may be from the skin and still count as its other side.</summary>
    public const float Tolerance = 0.04f;

    private const int UvCells = 128;

    private readonly Vector3[] pos;
    private readonly Vector3[] nrm;
    private readonly Vector2[] uv;
    private readonly int count;

    // 3D grid of triangles by their bounds.
    private readonly Vector3 min;
    private readonly float cell;
    private readonly int nx, ny, nz;
    private readonly List<int>[] grid;
    // Texture grid of triangles by their texture bounds.
    private readonly List<int>[] uvGrid;
    private readonly int[] stamp;
    private int query;

    private MirrorMap(List<Vector3> p, List<Vector3> n, List<Vector2> t)
    {
        pos = p.ToArray();
        nrm = n.ToArray();
        uv = t.ToArray();
        count = pos.Length / 3;
        stamp = new int[count];

        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var v in pos)
        {
            lo = Vector3.Min(lo, v);
            hi = Vector3.Max(hi, v);
        }
        var size = hi - lo;
        cell = MathF.Max(0.01f, MathF.Max(size.X, MathF.Max(size.Y, size.Z)) / 96f);
        min = lo - new Vector3(cell);
        nx = Math.Max(1, (int)(size.X / cell) + 3);
        ny = Math.Max(1, (int)(size.Y / cell) + 3);
        nz = Math.Max(1, (int)(size.Z / cell) + 3);
        grid = new List<int>[nx * ny * nz];
        uvGrid = new List<int>[UvCells * UvCells];
        for (var t3 = 0; t3 < count; t3++)
        {
            Vector3 a = pos[t3 * 3], b = pos[t3 * 3 + 1], c = pos[t3 * 3 + 2];
            var (x0, y0, z0) = Cell(Vector3.Min(a, Vector3.Min(b, c)));
            var (x1, y1, z1) = Cell(Vector3.Max(a, Vector3.Max(b, c)));
            for (var z = z0; z <= z1; z++)
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                        (grid[(z * ny + y) * nx + x] ??= new List<int>()).Add(t3);

            Vector2 ua = uv[t3 * 3], ub = uv[t3 * 3 + 1], uc = uv[t3 * 3 + 2];
            var ulo = Vector2.Min(ua, Vector2.Min(ub, uc));
            var uhi = Vector2.Max(ua, Vector2.Max(ub, uc));
            int u0 = UvCell(ulo.X), u1 = UvCell(uhi.X), v0 = UvCell(ulo.Y), v1 = UvCell(uhi.Y);
            for (var v = v0; v <= v1; v++)
                for (var u = u0; u <= u1; u++)
                    (uvGrid[v * UvCells + u] ??= new List<int>()).Add(t3);
        }
    }

    /// <summary>The map of these surfaces (one skin, or several); null when they have no triangles.</summary>
    public static MirrorMap? Build(IEnumerable<BakeSurface> surfaces)
    {
        var p = new List<Vector3>();
        var n = new List<Vector3>();
        var t = new List<Vector2>();
        foreach (var s in surfaces)
            for (var k = 0; k + 2 < s.Indices.Length; k += 3)
            {
                int i0 = s.Indices[k], i1 = s.Indices[k + 1], i2 = s.Indices[k + 2];
                if (i0 >= s.Positions.Length || i1 >= s.Positions.Length || i2 >= s.Positions.Length ||
                    i0 >= s.Uvs.Length || i1 >= s.Uvs.Length || i2 >= s.Uvs.Length)
                    continue;
                Vector2 a = s.Uvs[i0], b = s.Uvs[i1], c = s.Uvs[i2];
                // Like the baker: a triangle outside 0–1 paints where its texture repeats.
                var shift = new Vector2(MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                p.Add(s.Positions[i0]);
                p.Add(s.Positions[i1]);
                p.Add(s.Positions[i2]);
                var face = Vector3.Cross(s.Positions[i1] - s.Positions[i0], s.Positions[i2] - s.Positions[i0]);
                n.Add(Normal(s, i0, face));
                n.Add(Normal(s, i1, face));
                n.Add(Normal(s, i2, face));
                t.Add(a - shift);
                t.Add(b - shift);
                t.Add(c - shift);
            }
        return p.Count == 0 ? null : new MirrorMap(p, n, t);
    }

    private static Vector3 Normal(BakeSurface s, int i, Vector3 face) =>
        i < s.Normals.Length && s.Normals[i].LengthSquared() > 1e-12f ? s.Normals[i] : face;

    private (int X, int Y, int Z) Cell(Vector3 p)
    {
        var c = (p - min) / cell;
        return (Math.Clamp((int)c.X, 0, nx - 1), Math.Clamp((int)c.Y, 0, ny - 1), Math.Clamp((int)c.Z, 0, nz - 1));
    }

    private static int UvCell(float v) => Math.Clamp((int)(v * UvCells), 0, UvCells - 1);

    // ------------------------------------------------------------------ queries

    /// <summary>The body point at a texture position; false where no triangle covers it.</summary>
    public bool AtUv(Vector2 at, out Vector3 position, out Vector3 normal)
    {
        position = normal = default;
        if (at.X is < 0f or > 1f || at.Y is < 0f or > 1f)
            return false;
        var list = uvGrid[UvCell(at.Y) * UvCells + UvCell(at.X)];
        if (list == null)
            return false;
        foreach (var t in list)
        {
            Vector2 a = uv[t * 3], b = uv[t * 3 + 1], c = uv[t * 3 + 2];
            var area = Cross(b - a, c - a);
            if (MathF.Abs(area) < 1e-14f)
                continue;
            float w0 = Cross(b - at, c - at) / area, w1 = Cross(c - at, a - at) / area, w2 = 1 - w0 - w1;
            if (w0 < -1e-5f || w1 < -1e-5f || w2 < -1e-5f)
                continue;
            position = pos[t * 3] * w0 + pos[t * 3 + 1] * w1 + pos[t * 3 + 2] * w2;
            normal = SafeNormalize(nrm[t * 3] * w0 + nrm[t * 3 + 1] * w1 + nrm[t * 3 + 2] * w2);
            return true;
        }
        return false;
    }

    /// <summary>
    /// The skin point nearest to <paramref name="p"/> within <paramref name="reach"/> metres: position, normal and
    /// texture position. False when no skin is that close.
    /// </summary>
    public bool Nearest(Vector3 p, float reach, out Vector3 position, out Vector3 normal, out Vector2 texture)
    {
        position = normal = default;
        texture = default;
        var (x0, y0, z0) = Cell(p - new Vector3(reach));
        var (x1, y1, z1) = Cell(p + new Vector3(reach));
        var best = reach * reach;
        var found = -1;
        Vector3 bw = default;
        query++;
        for (var z = z0; z <= z1; z++)
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var list = grid[(z * ny + y) * nx + x];
                    if (list == null)
                        continue;
                    foreach (var t in list)
                    {
                        if (stamp[t] == query)
                            continue;
                        stamp[t] = query;
                        var w = Closest(p, pos[t * 3], pos[t * 3 + 1], pos[t * 3 + 2]);
                        var q = pos[t * 3] * w.X + pos[t * 3 + 1] * w.Y + pos[t * 3 + 2] * w.Z;
                        var d = Vector3.DistanceSquared(p, q);
                        if (d <= best)
                        {
                            best = d;
                            found = t;
                            bw = w;
                            position = q;
                        }
                    }
                }
        if (found < 0)
            return false;
        normal = SafeNormalize(nrm[found * 3] * bw.X + nrm[found * 3 + 1] * bw.Y + nrm[found * 3 + 2] * bw.Z);
        texture = uv[found * 3] * bw.X + uv[found * 3 + 1] * bw.Y + uv[found * 3 + 2] * bw.Z;
        return true;
    }

    /// <summary>The other side of a body point: its reflection put back on the skin.</summary>
    public bool Other(Vector3 p, out Vector3 position, out Vector3 normal, out Vector2 texture) =>
        Nearest(Symmetry.Reflect(p), Tolerance, out position, out normal, out texture);

    /// <summary>The other side of a texture position: where the reflection of its body point is on the texture.</summary>
    public bool OtherUv(Vector2 at, out Vector2 texture)
    {
        texture = default;
        return AtUv(at, out var p, out _) && Other(p, out _, out _, out texture);
    }

    /// <summary>
    /// True when both sides use the same part of the texture (the game's faces: the texture holds half the face and
    /// the model draws it on both halves), so whatever is painted on the texture shows on both sides.
    /// </summary>
    public bool SidesShareTexture
    {
        get
        {
            if (shared is { } known)
                return known;
            int tried = 0, same = 0;
            var step = Math.Max(1, pos.Length / 400);
            for (var i = 0; i < pos.Length; i += step)
            {
                if (MathF.Abs(pos[i].X) < 0.01f || !Other(pos[i], out _, out _, out var t))
                    continue;
                tried++;
                if (Vector2.Distance(t, uv[i]) < 0.01f)
                    same++;
            }
            shared = tried > 0 && same >= tried * 0.7f;
            return shared.Value;
        }
    }

    private bool? shared;

    /// <summary>
    /// A flat layer moved to the other side of the body: centre, size, rotation and flip such that it lands as the
    /// reflection of where it is now. The texture of each side can be laid out differently (turned, flipped or
    /// scaled), so the change is measured around the layer's centre. False when its centre has no other side.
    /// </summary>
    public bool MirrorFlat(Layer layer, out Vector2 center, out Vector2 size, out float rotation, out bool mirror)
    {
        center = size = default;
        rotation = 0;
        mirror = false;
        if (!OtherUv(layer.Center, out center))
            return false;
        float c = MathF.Cos(layer.Rotation), s = MathF.Sin(layer.Rotation);
        // The picture's own right and down on the texture (its right runs the other way when it is flipped).
        var right = new Vector2(c, s) * (layer.Mirror ? -1f : 1f);
        var down = new Vector2(-s, c);
        var step = Math.Clamp(MathF.Min(layer.Size.X, layer.Size.Y) * 0.25f, 0.002f, 0.01f);
        if (!Derivative(layer.Center, center, right, step, out var r2) || !Derivative(layer.Center, center, down, step, out var d2))
            return false;
        // Rotation from where the picture's down points now; flipped if its right ended up on the other hand.
        var dn = SafeNormalize(d2);
        rotation = MathF.Atan2(-dn.X, dn.Y);
        var uvRight = new Vector2(MathF.Cos(rotation), MathF.Sin(rotation));
        mirror = Vector2.Dot(r2, uvRight) < 0;
        size = new Vector2(layer.Size.X * r2.Length(), layer.Size.Y * d2.Length());
        if (!float.IsFinite(size.X) || !float.IsFinite(size.Y) || size.X <= 0 || size.Y <= 0)
            return false;
        return true;
    }

    /// <summary>How a small step along <paramref name="dir"/> from <paramref name="at"/> moves on the other side (per texture unit).</summary>
    private bool Derivative(Vector2 at, Vector2 other, Vector2 dir, float step, out Vector2 d)
    {
        d = default;
        var okPlus = OtherUv(at + dir * step, out var plus);
        var okMinus = OtherUv(at - dir * step, out var minus);
        // Steps that jump across a seam (to another island of the texture) don't count.
        var limit = step * 8;
        okPlus &= Vector2.Distance(plus, other) < limit;
        okMinus &= Vector2.Distance(minus, other) < limit;
        if (okPlus && okMinus)
            d = (plus - minus) / (2 * step);
        else if (okPlus)
            d = (plus - other) / step;
        else if (okMinus)
            d = (other - minus) / step;
        else
            return false;
        return d.LengthSquared() > 1e-10f;
    }

    // ------------------------------------------------------------------ geometry

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    private static Vector3 SafeNormalize(Vector3 v) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : Vector3.UnitZ;

    private static Vector2 SafeNormalize(Vector2 v) => v.LengthSquared() > 1e-12f ? Vector2.Normalize(v) : Vector2.UnitY;

    /// <summary>Barycentric weights of the point of triangle abc nearest to p (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return new Vector3(1, 0, 0);
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return new Vector3(0, 1, 0);
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            var v = d1 / (d1 - d3);
            return new Vector3(1 - v, v, 0);
        }
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return new Vector3(0, 0, 1);
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            var w = d2 / (d2 - d6);
            return new Vector3(1 - w, 0, w);
        }
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
        {
            var w = (d4 - d3) / (d4 - d3 + (d5 - d6));
            return new Vector3(0, 1 - w, w);
        }
        var denom = 1f / (va + vb + vc);
        var vv = vb * denom;
        var ww = vc * denom;
        return new Vector3(1 - vv - ww, vv, ww);
    }
}
