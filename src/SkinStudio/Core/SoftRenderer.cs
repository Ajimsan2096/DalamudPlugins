using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Core;

public sealed class RenderMesh
{
    public required BakeSurface Surface { get; init; }
    public required int Skin { get; init; }
    public required Vector3[] Tangents { get; init; }
    public required Vector3[] Bitangents { get; init; }
    public bool Pickable { get; init; } = true;

    public static RenderMesh Of(BakeSurface s, int skin, bool pickable = true)
    {
        var n = s.Indices.Length / 3;
        var t = new Vector3[n];
        var b = new Vector3[n];
        for (var i = 0; i < n; i++)
        {
            int i0 = s.Indices[i * 3], i1 = s.Indices[i * 3 + 1], i2 = s.Indices[i * 3 + 2];
            (t[i], b[i]) = Baker.TangentFrame(s.Positions[i0], s.Positions[i1], s.Positions[i2], s.Uvs[i0], s.Uvs[i1], s.Uvs[i2]);
        }
        return new RenderMesh { Surface = s, Skin = skin, Tangents = t, Bitangents = b, Pickable = pickable };
    }
}

public sealed class RenderScene
{
    private (bool GreenDown, Vector3[]?[] Even)? seams;

    public required List<RenderMesh> Meshes { get; init; }
    public Vector3 Min { get; init; }
    public Vector3 Max { get; init; }

    public Vector3[]?[] Seams(IReadOnlyList<RgbaImage?> normals, bool greenDown)
    {
        lock (Meshes)
        {
            if (seams is not { } known || known.GreenDown != greenDown)
                seams = known = (greenDown, SeamShading.Compute(Meshes, normals, greenDown));
            return known.Even;
        }
    }

    public static RenderScene Of(IEnumerable<(IEnumerable<BakeSurface> Surfaces, int Skin)> skins,
                                 IEnumerable<(IEnumerable<BakeSurface> Surfaces, int Skin)>? around = null)
    {
        var meshes = skins.SelectMany(s => s.Surfaces.Select(x => RenderMesh.Of(x, s.Skin))).ToList();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var bodyCount = meshes.Count;
        if (around != null)
            meshes.AddRange(around.SelectMany(s => s.Surfaces.Select(x => RenderMesh.Of(x, s.Skin, false))));
        foreach (var p in meshes.Take(bodyCount).SelectMany(m => m.Surface.Positions))
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (bodyCount == 0)
            min = max = Vector3.Zero;
        return new RenderScene { Meshes = meshes, Min = min, Max = max };
    }
}

public sealed class RenderFrame
{
    private readonly RenderScene scene;
    private readonly int capacity;
    private readonly int[] mesh, triangle;
    private readonly Vector2[] weights;
    private readonly float[] depth;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public OrbitCamera Camera { get; private set; }
    public byte[] Rgba { get; }
    public bool[] Hit { get; }

    public RenderFrame(RenderScene scene, int width, int height)
    {
        this.scene = scene;
        Width = width;
        Height = height;
        capacity = width * height;
        Rgba = new byte[capacity * 4];
        Hit = new bool[capacity];
        mesh = new int[capacity];
        triangle = new int[capacity];
        weights = new Vector2[capacity];
        depth = new float[capacity];
    }

    public bool Fits(RenderScene s, int width, int height) => ReferenceEquals(s, scene) && width * height <= capacity;

    internal RenderScene Scene => scene;
    internal int[] Meshes => mesh;
    internal int[] Triangles => triangle;
    internal Vector2[] Weights => weights;
    internal float[] Depth => depth;

    internal void Reset(OrbitCamera cam, int width, int height)
    {
        Width = width;
        Height = height;
        Camera = cam;
        var n = width * height;
        Array.Clear(Hit, 0, n);
        Array.Fill(mesh, -1, 0, n);
        Array.Fill(depth, float.MaxValue, 0, n);
    }

    private BakeSurface? At(int o, out int i0, out int i1, out int i2, out Vector3 w)
    {
        i0 = i1 = i2 = 0;
        w = default;
        if (mesh[o] < 0)
            return null;
        var s = scene.Meshes[mesh[o]].Surface;
        var t = triangle[o];
        (i0, i1, i2) = (s.Indices[t], s.Indices[t + 1], s.Indices[t + 2]);
        w = new Vector3(weights[o], 1 - weights[o].X - weights[o].Y);
        return s;
    }

    public Vector3 PositionAt(int o) =>
        At(o, out var i0, out var i1, out var i2, out var w) is { } s ? s.Positions[i0] * w.X + s.Positions[i1] * w.Y + s.Positions[i2] * w.Z : default;

    public Vector2 UvAt(int o) =>
        At(o, out var i0, out var i1, out var i2, out var w) is { } s ? SoftRenderer.Wrap(s.Uvs[i0] * w.X + s.Uvs[i1] * w.Y + s.Uvs[i2] * w.Z) : default;

    public Vector3 NormalAt(int o)
    {
        if (At(o, out var i0, out var i1, out var i2, out var w) is not { } s)
            return default;
        var m = scene.Meshes[mesh[o]];
        var t = triangle[o] / 3;
        var n = SoftRenderer.Smooth(s.Normals[i0] * w.X + s.Normals[i1] * w.Y + s.Normals[i2] * w.Z, m.Tangents[t], m.Bitangents[t]);
        return Vector3.Dot(n, -Camera.Forward) < 0 ? -n : n;
    }

    public int SkinAt(int o) => mesh[o] < 0 ? 0 : scene.Meshes[mesh[o]].Skin;

    public bool Pick(int x, int y, out Vector3 position, out Vector3 normal)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height || !Hit[y * Width + x])
        {
            position = normal = default;
            return false;
        }
        position = PositionAt(y * Width + x);
        normal = NormalAt(y * Width + x);
        return true;
    }
}

public sealed record RenderMaps(IReadOnlyList<RgbaImage?> Color, IReadOnlyList<RgbaImage?> Normal, IReadOnlyList<RgbaImage?> Mask,
                                bool GreenDown, IReadOnlyList<Vector3[]?>? Seams)
{
    /// <summary>The light each skin gives off where its normal map's alpha says, as its material holds it.</summary>
    public IReadOnlyList<Vector3?>? Lights { get; init; }
}

public static class SoftRenderer
{
    private const int BandRows = 16;

    private readonly struct Tri
    {
        public readonly int Mesh, Index, MinX, MaxX, MinY, MaxY;
        public Tri(int mesh, int index, int minX, int maxX, int minY, int maxY)
        {
            Mesh = mesh; Index = index; MinX = minX; MaxX = maxX; MinY = minY; MaxY = maxY;
        }
    }

    public static RenderFrame Render(RenderScene scene, IReadOnlyList<RgbaImage?> color, IReadOnlyList<RgbaImage?> normal, bool greenDown,
                                     OrbitCamera cam, int width, int height, CancellationToken ct = default, IReadOnlyList<RgbaImage?>? mask = null,
                                     IReadOnlyList<Vector3[]?>? seams = null)
    {
        var frame = new RenderFrame(scene, width, height);
        var maps = new RenderMaps(color, normal, mask ?? Array.Empty<RgbaImage?>(), greenDown, seams);
        Look(frame, maps, cam, width, height, ct);
        Paint(frame, maps, ct: ct);
        return frame;
    }

    /// <summary>Finds what is seen at each pixel. Only a new camera, size or scene needs it again.</summary>
    public static void Look(RenderFrame frame, RenderMaps maps, OrbitCamera cam, int width, int height, CancellationToken ct = default)
    {
        frame.Reset(cam, width, height);
        var scene = frame.Scene;
        var view = new CameraView(cam, width, height);
        var options = Work.Quick(ct);
        var bandCount = (height + BandRows - 1) / BandRows;
        var screens = new Vector3[scene.Meshes.Count][];
        var binned = new List<Tri>?[scene.Meshes.Count][];
        Parallel.For(0, scene.Meshes.Count, options, m =>
        {
            var s = scene.Meshes[m].Surface;
            var bands = binned[m] = new List<Tri>?[bandCount];
            var sc = screens[m] = new Vector3[s.Positions.Length];
            for (var v = 0; v < sc.Length; v++)
                sc[v] = view.ToScreen(s.Positions[v], out var p, out var d) ? new Vector3(p, 1f / d) : Vector3.Zero;
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                Vector3 a = sc[s.Indices[t]], b = sc[s.Indices[t + 1]], c = sc[s.Indices[t + 2]];
                if (a.Z <= 0 || b.Z <= 0 || c.Z <= 0)
                    continue;
                var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
                var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
                var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
                if (minX > maxX || minY > maxY)
                    continue;
                var tri = new Tri(m, t, minX, maxX, minY, maxY);
                for (var band = minY / BandRows; band <= maxY / BandRows; band++)
                    (bands[band] ??= new List<Tri>()).Add(tri);
            }
        });
        Parallel.For(0, bandCount, options, band =>
        {
            int y0 = band * BandRows, y1 = Math.Min(height, y0 + BandRows);
            for (var m = 0; m < binned.Length; m++)
            {
                if (binned[m][band] is not { } tris)
                    continue;
                var mesh = scene.Meshes[m];
                var color = !mesh.Pickable && mesh.Skin < maps.Color.Count ? maps.Color[mesh.Skin] : null;
                foreach (var tri in tris)
                    Cover(mesh, screens[m], tri, Math.Max(y0, tri.MinY), Math.Min(y1 - 1, tri.MaxY), width, color, frame);
            }
        });
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    internal static Vector2 Wrap(Vector2 uv) => uv - new Vector2(MathF.Floor(uv.X), MathF.Floor(uv.Y));

    internal static Vector3 Smooth(Vector3 n, Vector3 tan, Vector3 bit) =>
        n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.Normalize(Vector3.Cross(tan, bit));

    private static void Cover(RenderMesh mesh, Vector3[] sc, in Tri tri, int yFrom, int yTo, int width, RgbaImage? color, RenderFrame f)
    {
        var s = mesh.Surface;
        int i0 = s.Indices[tri.Index], i1 = s.Indices[tri.Index + 1], i2 = s.Indices[tri.Index + 2];
        Vector3 a3 = sc[i0], b3 = sc[i1], c3 = sc[i2];
        Vector2 a = new(a3.X, a3.Y), b = new(b3.X, b3.Y), c = new(c3.X, c3.Y);
        var area = Edge(a, b, c);
        if (MathF.Abs(area) < 1e-9f)
            return;
        var inv = 1f / area;
        var depth = f.Depth;
        for (var y = yFrom; y <= yTo; y++)
            for (var x = tri.MinX; x <= tri.MaxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float w0 = Edge(b, c, p) * inv, w1 = Edge(c, a, p) * inv, w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0)
                    continue;
                float z0 = w0 * a3.Z, z1 = w1 * b3.Z, z2 = w2 * c3.Z;
                var d = 1f / (z0 + z1 + z2);
                var o = y * width + x;
                if (d >= depth[o])
                    continue;
                z0 *= d; z1 *= d; z2 *= d;
                if (color != null && Fetch(color, Wrap(s.Uvs[i0] * z0 + s.Uvs[i1] * z1 + s.Uvs[i2] * z2)).W < CharacterLook.AlphaCut)
                    continue;
                depth[o] = d;
                f.Meshes[o] = tri.Mesh;
                f.Triangles[o] = tri.Index;
                f.Weights[o] = new Vector2(z0, z1);
                f.Hit[o] = mesh.Pickable;
            }
    }

    /// <summary>Colours the pixels found by <see cref="Look"/>; with <paramref name="changed"/> (per skin), only those showing a changed square.</summary>
    public static void Paint(RenderFrame frame, RenderMaps maps, IReadOnlyList<TileSet?>? changed = null, CancellationToken ct = default)
    {
        var cam = frame.Camera;
        var light = Vector3.Normalize(-cam.Forward + cam.Up * 0.45f - cam.Right * 0.35f);
        var view = -cam.Forward;
        var half = Vector3.Normalize(light + view);
        int width = frame.Width, height = frame.Height;
        Parallel.For(0, (height + BandRows - 1) / BandRows, Work.Quick(ct), band =>
        {
            for (int o = band * BandRows * width, end = Math.Min(height, (band + 1) * BandRows) * width; o < end; o++)
            {
                var m = frame.Meshes[o];
                if (m < 0)
                {
                    if (changed == null)
                        Unsafe.WriteUnaligned(ref frame.Rgba[o * 4], 0u);
                    continue;
                }
                var mesh = frame.Scene.Meshes[m];
                var skin = mesh.Skin;
                var tiles = changed != null && skin < changed.Count ? changed[skin] : null;
                if (changed != null && tiles == null)
                    continue;
                var s = mesh.Surface;
                var t = frame.Triangles[o];
                int i0 = s.Indices[t], i1 = s.Indices[t + 1], i2 = s.Indices[t + 2];
                float z0 = frame.Weights[o].X, z1 = frame.Weights[o].Y, z2 = 1 - z0 - z1;
                var uv = Wrap(s.Uvs[i0] * z0 + s.Uvs[i1] * z1 + s.Uvs[i2] * z2);
                if (tiles != null && !tiles[Math.Clamp((int)(uv.X * tiles.Width), 0, tiles.Width - 1) >> TileLog.Shift,
                                            Math.Clamp((int)(uv.Y * tiles.Height), 0, tiles.Height - 1) >> TileLog.Shift])
                    continue;
                Shade(mesh, m, t, i0, i1, i2, z0, z1, z2, uv, maps, light, view, half, frame.Rgba, o * 4);
            }
        });
    }

    private static void Shade(RenderMesh mesh, int m, int t, int i0, int i1, int i2, float z0, float z1, float z2, Vector2 uv, RenderMaps maps,
                              Vector3 light, Vector3 view, Vector3 half, byte[] rgba, int o4)
    {
        var s = mesh.Surface;
        var color = mesh.Skin < maps.Color.Count ? maps.Color[mesh.Skin] : null;
        var nmap = mesh.Skin < maps.Normal.Count ? maps.Normal[mesh.Skin] : null;
        var smap = mesh.Skin < maps.Mask.Count ? maps.Mask[mesh.Skin] : null;
        Vector3 tan = mesh.Tangents[t / 3], bit = mesh.Bitangents[t / 3];
        var col = color != null ? Fetch(color, uv) : new Vector4(190, 190, 190, 255);
        var n = Smooth(s.Normals[i0] * z0 + s.Normals[i1] * z1 + s.Normals[i2] * z2, tan, bit);
        var inside = Vector3.Dot(n, view) < 0;
        if (inside)
            n = -n;
        var shade = Shade(nmap, uv, maps.GreenDown, tan, bit, n);
        if (!inside && maps.Seams?[m] is { } seam)
        {
            var even = shade + seam[i0] * z0 + seam[i1] * z1 + seam[i2] * z2;
            if (even.LengthSquared() > 1e-12f)
                shade = Vector3.Normalize(even);
        }
        var k = 0.32f + 0.78f * MathF.Max(0f, Vector3.Dot(shade, light));
        var spec = 0f;
        if (smap != null)
        {
            var texel = Fetch(smap, uv);
            spec = Highlight(texel, shade, half) * 255f;
            k *= Darkening(texel.Z);
        }
        var shown = Vector3.Min(new Vector3(col.X, col.Y, col.Z) * k + new Vector3(spec), new Vector3(255f));
        if (nmap != null && maps.Lights != null && mesh.Skin < maps.Lights.Count && maps.Lights[mesh.Skin] is { } glow)
            shown = Lit(shown, glow * (Fetch(nmap, uv).W / 255f));
        rgba[o4] = (byte)shown.X;
        rgba[o4 + 1] = (byte)shown.Y;
        rgba[o4 + 2] = (byte)shown.Z;
        rgba[o4 + 3] = 255;
    }

    /// <summary>A colour as it is shown (0–255) with light added to it as light adds up, which is not how colours are written.</summary>
    internal static Vector3 Lit(Vector3 shown, Vector3 light)
    {
        if (light == Vector3.Zero)
            return shown;
        var c = shown / 255f;
        return Vector3.Min(Vector3.SquareRoot(c * c + light), Vector3.One) * 255f;
    }

    internal static Vector3 Shade(RgbaImage? map, Vector2 uv, bool greenDown, Vector3 tan, Vector3 bit, Vector3 n)
    {
        if (map == null)
            return n;
        var t = Fetch(map, uv);
        var ts = NormalMath.Decode((byte)t.X, (byte)t.Y, !greenDown);
        var (to, bo, no) = NormalMath.Orthonormal(tan, bit, n);
        var mapped = to * ts.X + bo * ts.Y + no * ts.Z;
        return mapped.LengthSquared() > 1e-12f ? Vector3.Normalize(mapped) : n;
    }

    public static float Highlight(Vector4 maskTexel, Vector3 normal, Vector3 half)
    {
        var shine = maskTexel.X / 255f;
        var smooth = 1f - maskTexel.Y / 255f;
        var strength = shine * shine * smooth * smooth * 0.9f;
        if (strength <= 0.002f)
            return 0f;
        var exponent = 8f + 120f * smooth * smooth;
        return strength * MathF.Pow(MathF.Max(0f, Vector3.Dot(normal, half)), exponent);
    }

    public static float Darkening(float blue)
    {
        var over = Math.Clamp((blue / 255f - 0.62f) / (WetSkin.DarkBlue - 0.62f), 0f, 1f);
        return 1f - 0.3f * over;
    }

    private static Vector4 Fetch(RgbaImage img, Vector2 uv)
    {
        int w = img.Width, h = img.Height;
        float fx = uv.X * w - 0.5f, fy = uv.Y * h - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        int xa = Fold(x0, w), xb = xa + 1 == w ? 0 : xa + 1, ya = Fold(y0, h), yb = ya + 1 == h ? 0 : ya + 1;
        var p = img.Pixels;
        return Vector4.Lerp(Vector4.Lerp(Texel(p, (ya * w + xa) * 4), Texel(p, (ya * w + xb) * 4), tx),
                            Vector4.Lerp(Texel(p, (yb * w + xa) * 4), Texel(p, (yb * w + xb) * 4), tx), ty);
    }

    private static int Fold(int x, int n) => (uint)x < (uint)n ? x : (x % n + n) % n;

    private static Vector4 Texel(byte[] p, int o) => new(p[o], p[o + 1], p[o + 2], p[o + 3]);
}
