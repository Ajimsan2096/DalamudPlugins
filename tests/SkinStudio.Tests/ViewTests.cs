using DalamudPlugins.Shared.Textures;
using System;
using System.Collections.Generic;
using System.Numerics;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Phase 2: camera, the CPU renderer, picking and switching layers between flat and on the body.</summary>
public static class ViewTests
{
    public static void Run()
    {
        // Camera in front (+z) of the origin, looking at -z: +x is to the right, +y up.
        var cam = new OrbitCamera { Target = Vector3.Zero, Distance = 2, Fov = MathF.PI / 3 };
        Check(Near(cam.Right.X, 1) && Near(cam.Up.Y, 1) && Near(cam.Forward.Z, -1), "camera: basis in front");
        Check(cam.ToScreen(Vector3.Zero, 100, 100, out var sp, out var d) && Near(sp.X, 50) && Near(sp.Y, 50) && Near(d, 2), "camera: target in the middle");
        cam.ToScreen(new Vector3(0.5f, 0.5f, 0), 100, 100, out sp, out _);
        Check(sp.X > 50 && sp.Y < 50, "camera: right and up on screen");
        Check(!cam.ToScreen(new Vector3(0, 0, 3), 100, 100, out _, out _), "camera: behind is not drawn");
        var back = cam;
        back.Yaw = MathF.PI;
        Check(Near(back.Right.X, -1) && Near(back.Position.Z, -2), "camera: from behind, right is -x");
        var fit = OrbitCamera.Fit(new Vector3(-0.3f, 0, -0.1f), new Vector3(0.3f, 1.7f, 0.1f));
        Check(fit.ToScreen(new Vector3(0, 1.7f, 0), 100, 100, out sp, out _) && sp.Y > 0 && fit.ToScreen(Vector3.Zero, 100, 100, out var sp2, out _) && sp2.Y < 100,
              "camera: fit shows the whole body");

        // A quad facing the camera, red texture: the middle pixel shows it and picks its point.
        var quad = Builders.Quad();
        var shifted = new BakeSurface
        {
            Positions = Array.ConvertAll(quad.Positions, p => p - new Vector3(0.5f, -0.5f, 0)),
            Normals = quad.Normals, Uvs = quad.Uvs, Indices = quad.Indices,
        };
        var scene = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)new[] { shifted }, 0) });
        var red = Builders.Solid(8, 8, 255, 0, 0);
        var frame = SoftRenderer.Render(scene, new RgbaImage?[] { red }, new RgbaImage?[] { null }, true, cam, 64, 64);
        Check(frame.Pick(32, 32, out var p, out var n) && Near(p.X, 0, 0.05f) && Near(p.Y, 0, 0.05f) && Near(n.Z, 1), "render: picks the quad's centre");
        var o = (32 * 64 + 32) * 4;
        Check(frame.Rgba[o] > 150 && frame.Rgba[o + 1] < 30, "render: texture colour, lit");
        Check(!frame.Pick(1, 1, out _, out _) && frame.Rgba[3] == 0, "render: background empty");
        // The top-right of the quad (u≈1, v≈0) is up and right on screen.
        frame.Pick(40, 24, out p, out _);
        Check(p.X > 0 && p.Y > 0, "render: not mirrored");

        // Depth: a second quad in front hides the first.
        var front = new BakeSurface
        {
            Positions = Array.ConvertAll(shifted.Positions, q => q + new Vector3(0, 0, 0.5f)),
            Normals = quad.Normals, Uvs = quad.Uvs, Indices = quad.Indices,
        };
        scene = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)new[] { shifted, front }, 0) });
        frame = SoftRenderer.Render(scene, new RgbaImage?[] { red }, new RgbaImage?[] { null }, true, cam, 64, 64);
        Check(frame.Pick(32, 32, out p, out _) && Near(p.Z, 0.5f, 0.01f), "render: nearest surface wins");

        // Flat ↔ on the body keeps the place and the size.
        var surfaces = new[] { Builders.Quad() };
        var layer = new Layer { Center = new Vector2(0.25f, 0.75f), Size = new Vector2(0.2f, 0.1f) };
        Check(Placement.ToProjected(layer, surfaces, Vector3.UnitY), "placement: flat to body");
        Check(layer.Mode == PlacementMode.Projected && Near(layer.Origin.X, 0.25f) && Near(layer.Origin.Y, -0.75f) && Near(layer.Direction.Z, -1),
              "placement: centre and direction on the body");
        Check(Near(layer.WorldSize.X, 0.2f) && Near(layer.WorldSize.Y, 0.1f), "placement: size in metres");
        Check(Placement.ToUv(layer, surfaces, "g") && Near(layer.Center.X, 0, 0.3f) && layer.Mode == PlacementMode.Uv && layer.GroupKey == "g",
              "placement: back to flat near the same place");
        var off = new Layer { Center = new Vector2(0.5f, 0.5f) };
        Check(!Placement.ToProjected(off, new[] { new BakeSurface { Positions = Array.Empty<Vector3>(), Normals = Array.Empty<Vector3>(), Uvs = Array.Empty<Vector2>(), Indices = Array.Empty<int>() } }, Vector3.UnitY),
              "placement: not on the body → refused");
        // A whole-texture overlay: its centre falls between the body's parts; the nearest part is used and the sticker
        // gets a usable size.
        var q = Builders.Quad();
        var corner = new[] { new BakeSurface { Positions = q.Positions, Normals = q.Normals, Uvs = Array.ConvertAll(q.Uvs, u => u * 0.4f), Indices = q.Indices } };
        var overlay = new Layer { Center = new Vector2(0.5f, 0.5f), Size = Vector2.One };
        Check(Placement.ToProjected(overlay, corner, Vector3.UnitY) && overlay.Mode == PlacementMode.Projected
              && Near(overlay.Origin.X, 1f, 0.01f) && Near(overlay.Origin.Y, -1f, 0.01f),
              $"placement: centre off the body → the nearest part ({overlay.Origin})");
        Check(Near(MathF.Max(overlay.WorldSize.X, overlay.WorldSize.Y), Placement.MaxStickerSize), $"placement: an overlay becomes a usable sticker ({overlay.WorldSize})");

        // Painting through the projection, then seeing it in the render: same spot.
        var gray = Builders.Solid(64, 64, 120, 120, 120);
        var decal = new Layer
        {
            Image = Builders.Solid(4, 4, 0, 0, 255), Mode = PlacementMode.Projected, Origin = new Vector3(0.25f, -0.25f, 0),
            Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(0.2f, 0.2f), Depth = 0.1f,
        };
        var baked = Baker.Bake(gray, LayerKind.Color, surfaces, new[] { decal });
        scene = RenderScene.Of(new[] { ((IEnumerable<BakeSurface>)surfaces, 0) });
        var c2 = new OrbitCamera { Target = new Vector3(0.5f, -0.5f, 0), Distance = 2, Fov = MathF.PI / 3 };
        frame = SoftRenderer.Render(scene, new RgbaImage?[] { baked }, new RgbaImage?[] { null }, true, c2, 128, 128);
        c2.ToScreen(decal.Origin, 128, 128, out sp, out _);
        var po = ((int)sp.Y * 128 + (int)sp.X) * 4;
        Check(frame.Rgba[po + 2] > 150 && frame.Rgba[po] < 60, "round trip: a sticker placed at a point shows at that point");
    }
}
