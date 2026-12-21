using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace SkinStudio.Core;

/// <summary>One surface to draw, with the index of the skin (textures) it uses and its triangles' tangent frames.</summary>
public sealed class RenderMesh
{
    public required BakeSurface Surface { get; init; }
    public required int Skin { get; init; }
    /// <summary>World +u and +v of each triangle.</summary>
    public required Vector3[] Tangents { get; init; }
    public required Vector3[] Bitangents { get; init; }
    /// <summary>
    /// Part of the skin you paint: clicking it picks a point of the body. Other meshes (eyes, hair…) are drawn and hide
    /// what is behind them, but are not picked; their texels with little alpha are not drawn.
    /// </summary>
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

/// <summary>The body to draw: its surfaces and bounds.</summary>
public sealed class RenderScene
{
    public required List<RenderMesh> Meshes { get; init; }
    public Vector3 Min { get; init; }
    public Vector3 Max { get; init; }
    private (bool GreenDown, Vector3[]?[] Even)? seams;

    /// <summary>What evens out the light where pieces of skin meet (<see cref="SeamShading"/>), worked out once per scene.</summary>
    /// <param name="normals">Normal texture of each skin before painting.</param>
    public Vector3[]?[] Seams(IReadOnlyList<RgbaImage?> normals, bool greenDown)
    {
        lock (Meshes)
        {
            if (seams is not { } known || known.GreenDown != greenDown)
                seams = known = (greenDown, SeamShading.Compute(Meshes, normals, greenDown));
            return known.Even;
        }
    }

    /// <param name="skins">The skin you paint, with the index of its textures.</param>
    /// <param name="around">What is drawn around it (eyes, hair…), with the index of its textures; not picked, and left out of the bounds.</param>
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

/// <summary>A drawn picture of the body, and for each pixel the point of the body it shows (to click on it).</summary>
public sealed class RenderFrame
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Rgba { get; init; }
    public required Vector3[] Position { get; init; }
    public required Vector3[] Normal { get; init; }
    public required bool[] Hit { get; init; }
    /// <summary>Texture position (0–1) of the skin under each pixel.</summary>
    public required Vector2[] Uv { get; init; }
    /// <summary>The skin (index in the scene) under each pixel.</summary>
    public required int[] Skin { get; init; }
    public required OrbitCamera Camera { get; init; }

    /// <summary>The body point under a pixel, if any.</summary>
    public bool Pick(int x, int y, out Vector3 position, out Vector3 normal)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height || !Hit[y * Width + x])
        {
            position = normal = default;
            return false;
        }
        position = Position[y * Width + x];
        normal = Normal[y * Width + x];
        return true;
    }
}

/// <summary>
/// Draws the body on the CPU: perspective, depth buffer, the skin's colour texture with its normal map lit by a light
/// near the camera, and a highlight from its mask texture (shine and roughness, so wet or oiled skin shows). Nothing
/// touches the game's renderer; the result is uploaded as an image.
/// </summary>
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

    /// <param name="color">Colour texture of each skin (null: plain grey).</param>
    /// <param name="normal">Normal texture of each skin (null: smooth).</param>
    /// <param name="mask">Mask texture of each skin (red: shine, green: roughness; null or missing: no highlight).</param>
    /// <param name="seams">What evens out the light where pieces of skin meet (<see cref="RenderScene.Seams"/>; null: as the models are).</param>
    public static RenderFrame Render(RenderScene scene, IReadOnlyList<RgbaImage?> color, IReadOnlyList<RgbaImage?> normal, bool greenDown,
                                     OrbitCamera cam, int width, int height, CancellationToken ct = default, IReadOnlyList<RgbaImage?>? mask = null,
                                     IReadOnlyList<Vector3[]?>? seams = null)
    {
        mask ??= Array.Empty<RgbaImage?>();
        var rgba = new byte[width * height * 4];
        var pos = new Vector3[width * height];
        var nrm = new Vector3[width * height];
        var hit = new bool[width * height];
        var depth = new float[width * height];
        Array.Fill(depth, float.MaxValue);
        var frame = new RenderFrame
        {
            Width = width, Height = height, Rgba = rgba, Position = pos, Normal = nrm, Hit = hit,
            Uv = new Vector2[width * height], Skin = new int[width * height], Camera = cam,
        };

        // Vertices to the screen once per mesh.
        var screens = new Vector3[scene.Meshes.Count][]; // x, y, 1/depth (0 = behind the camera)
        var bandCount = (height + BandRows - 1) / BandRows;
        var bands = new List<Tri>[bandCount];
        for (var i = 0; i < bandCount; i++)
            bands[i] = new List<Tri>();
        for (var m = 0; m < scene.Meshes.Count; m++)
        {
            var s = scene.Meshes[m].Surface;
            var sc = screens[m] = new Vector3[s.Positions.Length];
            for (var v = 0; v < sc.Length; v++)
                sc[v] = cam.ToScreen(s.Positions[v], width, height, out var p, out var d) ? new Vector3(p, 1f / d) : Vector3.Zero;
            for (var t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                Vector3 a = sc[s.Indices[t]], b = sc[s.Indices[t + 1]], c = sc[s.Indices[t + 2]];
                if (a.Z <= 0 || b.Z <= 0 || c.Z <= 0)
                    continue; // crosses the camera: skipped (the camera stays outside the body)
                var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
                var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
                var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
                if (minX > maxX || minY > maxY)
                    continue;
                var tri = new Tri(m, t, minX, maxX, minY, maxY);
                for (var band = minY / BandRows; band <= maxY / BandRows; band++)
                    bands[band].Add(tri);
            }
        }

        var light = Vector3.Normalize(-cam.Forward + cam.Up * 0.45f - cam.Right * 0.35f);
        var view = -cam.Forward;
        Parallel.For(0, bandCount, new ParallelOptions { CancellationToken = ct }, band =>
        {
            int y0 = band * BandRows, y1 = Math.Min(height, y0 + BandRows);
            foreach (var tri in bands[band])
                Raster(scene.Meshes[tri.Mesh], screens[tri.Mesh], tri, Math.Max(y0, tri.MinY), Math.Min(y1 - 1, tri.MaxY),
                       width, color, normal, mask, seams?[tri.Mesh], greenDown, light, view, depth, frame);
        });
        return frame;
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    private static void Raster(RenderMesh mesh, Vector3[] sc, in Tri tri, int yFrom, int yTo, int width, IReadOnlyList<RgbaImage?> colors,
                               IReadOnlyList<RgbaImage?> normals, IReadOnlyList<RgbaImage?> masks, Vector3[]? seam, bool greenDown, Vector3 light, Vector3 view,
                               float[] depth, RenderFrame f)
    {
        var s = mesh.Surface;
        int i0 = s.Indices[tri.Index], i1 = s.Indices[tri.Index + 1], i2 = s.Indices[tri.Index + 2];
        Vector3 a3 = sc[i0], b3 = sc[i1], c3 = sc[i2];
        Vector2 a = new(a3.X, a3.Y), b = new(b3.X, b3.Y), c = new(c3.X, c3.Y);
        var area = Edge(a, b, c);
        if (MathF.Abs(area) < 1e-9f)
            return;
        var inv = 1f / area;
        var color = mesh.Skin < colors.Count ? colors[mesh.Skin] : null;
        var nmap = mesh.Skin < normals.Count ? normals[mesh.Skin] : null;
        var smap = mesh.Skin < masks.Count ? masks[mesh.Skin] : null;
        var half = Vector3.Normalize(light + view);
        var ti = tri.Index / 3;
        Vector3 tan = mesh.Tangents[ti], bit = mesh.Bitangents[ti];

        for (var y = yFrom; y <= yTo; y++)
            for (var x = tri.MinX; x <= tri.MaxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float w0 = Edge(b, c, p) * inv, w1 = Edge(c, a, p) * inv, w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0)
                    continue;
                // Perspective-correct weights.
                float z0 = w0 * a3.Z, z1 = w1 * b3.Z, z2 = w2 * c3.Z;
                var invDepth = z0 + z1 + z2;
                var d = 1f / invDepth;
                var o = y * width + x;
                if (d >= depth[o])
                    continue;
                z0 *= d; z1 *= d; z2 *= d;
                var uv = s.Uvs[i0] * z0 + s.Uvs[i1] * z1 + s.Uvs[i2] * z2;
                uv -= new Vector2(MathF.Floor(uv.X), MathF.Floor(uv.Y));
                var col = color != null ? Fetch(color, uv) : new Vector4(190, 190, 190, 255);
                if (!mesh.Pickable && col.W < CharacterLook.AlphaCut)
                    continue; // a cut-out (between hair strands, around lashes)
                depth[o] = d;
                var position = s.Positions[i0] * z0 + s.Positions[i1] * z1 + s.Positions[i2] * z2;
                var n = s.Normals[i0] * z0 + s.Normals[i1] * z1 + s.Normals[i2] * z2;
                n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.Normalize(Vector3.Cross(tan, bit));
                var inside = Vector3.Dot(n, view) < 0;
                if (inside)
                    n = -n; // seen from inside (an open edge): light it like the outside
                var shade = Shade(nmap, uv, greenDown, tan, bit, n);
                if (seam != null && !inside)
                {
                    var even = shade + seam[i0] * z0 + seam[i1] * z1 + seam[i2] * z2;
                    if (even.LengthSquared() > 1e-12f)
                        shade = Vector3.Normalize(even);
                }
                var diffuse = MathF.Max(0f, Vector3.Dot(shade, light));
                var k = 0.32f + 0.78f * diffuse;
                var spec = 0f;
                if (smap != null)
                {
                    var m = Fetch(smap, uv);
                    spec = Highlight(m, shade, half) * 255f;
                    k *= Darkening(m.Z);
                }
                var o4 = o * 4;
                f.Rgba[o4] = (byte)MathF.Min(255f, col.X * k + spec);
                f.Rgba[o4 + 1] = (byte)MathF.Min(255f, col.Y * k + spec);
                f.Rgba[o4 + 2] = (byte)MathF.Min(255f, col.Z * k + spec);
                f.Rgba[o4 + 3] = 255;
                f.Position[o] = position;
                f.Normal[o] = n;
                f.Hit[o] = mesh.Pickable;
                f.Uv[o] = uv;
                f.Skin[o] = mesh.Skin;
            }
    }

    /// <summary>The normal the light sees at a point: the model's, turned by the normal map.</summary>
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

    /// <summary>
    /// The white highlight a skin's mask gives at a point (0–1): its red is how shiny, its green how rough (as wet skin
    /// paints them). Plain skin gets a faint, broad sheen; wet skin a bright, tight one. An approximation of the game's
    /// shader, enough to see where the skin is wet.
    /// </summary>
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

    /// <summary>
    /// How much a mask's blue darkens the skin (1 = not at all): blue is how much the skin takes your skin colour, so
    /// wet skin painted towards <see cref="WetSkin.DarkBlue"/> looks darker in game. Usual skin (blue about 153) is
    /// left as it is; an approximation, enough to see it.
    /// </summary>
    public static float Darkening(float blue)
    {
        var over = Math.Clamp((blue / 255f - 0.62f) / (WetSkin.DarkBlue - 0.62f), 0f, 1f);
        return 1f - 0.3f * over;
    }

    /// <summary>Bilinear read of an opaque texture (0–255 per channel), wrapping.</summary>
    private static Vector4 Fetch(RgbaImage img, Vector2 uv)
    {
        int w = img.Width, h = img.Height;
        float fx = uv.X * w - 0.5f, fy = uv.Y * h - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        int xa = (x0 % w + w) % w, xb = (xa + 1) % w, ya = (y0 % h + h) % h, yb = (ya + 1) % h;
        var p = img.Pixels;
        Vector4 Px(int x, int y)
        {
            var o = (y * w + x) * 4;
            return new Vector4(p[o], p[o + 1], p[o + 2], p[o + 3]);
        }
        return Vector4.Lerp(Vector4.Lerp(Px(xa, ya), Px(xb, ya), tx), Vector4.Lerp(Px(xa, yb), Px(xb, yb), tx), ty);
    }
}
