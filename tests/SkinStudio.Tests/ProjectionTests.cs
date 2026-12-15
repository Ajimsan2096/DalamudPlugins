using System;
using System.Numerics;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

public static class ProjectionTests
{
    public static void Run()
    {
        var l = new Layer { Center = new Vector2(0.5f, 0.5f), Size = new Vector2(0.2f, 0.1f) };
        var p = new Projection(l);
        Check(p.Map(new Vector2(0.5f, 0.5f), default, default, out var st, out _) && Near(st.X, 0.5f) && Near(st.Y, 0.5f), "uv: centre maps to the middle");
        Check(p.Map(new Vector2(0.41f, 0.46f), default, default, out st, out _) && Near(st.X, 0.05f) && Near(st.Y, 0.1f), "uv: near the top-left corner");
        Check(!p.Map(new Vector2(0.5f, 0.6f), default, default, out _, out _), "uv: outside the height");

        // 90° clockwise: the picture's right points down the texture.
        l.Rotation = MathF.PI / 2;
        p = new Projection(l);
        Check(p.Map(new Vector2(0.5f, 0.58f), default, default, out st, out _) && Near(st.X, 0.9f) && Near(st.Y, 0.5f), "uv: rotated 90°");
        var n = p.ToSkinTangent(new Vector3(1, 0, 0), default, default, default);
        Check(Near(n.X, 0) && Near(n.Y, 1), "uv: normal turned with the picture");

        l.Rotation = 0;
        l.Mirror = true;
        p = new Projection(l);
        Check(p.Map(new Vector2(0.41f, 0.5f), default, default, out st, out _) && Near(st.X, 0.95f), "uv: mirrored");
        Check(Near(p.ToSkinTangent(new Vector3(1, 0, 0), default, default, default).X, -1), "uv: mirrored normal");

        // 3D: looking at the -z direction from the front, up = +y.
        var d = new Layer { Mode = PlacementMode.Projected, Origin = Vector3.Zero, Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(2, 2), Depth = 0.5f, MaxAngle = 80 };
        p = new Projection(d);
        Check(p.Map(default, new Vector3(0.5f, 0.5f, 0), Vector3.UnitZ, out st, out var wgt) && Near(st.X, 0.75f) && Near(st.Y, 0.25f) && Near(wgt, 1),
              "3D: right and up of the picture");
        Check(!p.Map(default, new Vector3(0, 0, 0.6f), Vector3.UnitZ, out _, out _), "3D: beyond the depth");
        Check(!p.Map(default, Vector3.Zero, -Vector3.UnitZ, out _, out _), "3D: back faces get nothing");
        var tilted = Vector3.Normalize(new Vector3(MathF.Sin(1.3f), 0, MathF.Cos(1.3f))); // ~74°: inside the soft edge
        Check(p.Map(default, Vector3.Zero, tilted, out _, out wgt) && wgt is > 0 and < 1, "3D: soft fade near the angle limit");
        var inSkin = p.ToSkinTangent(new Vector3(0, 1, 0), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        Check(Near(inSkin.X, 0) && Near(inSkin.Y, 1), "3D: picture down = texture down on a front-facing quad");
        d.Rotation = MathF.PI / 2;
        p = new Projection(d);
        Check(p.Map(default, new Vector3(0, -0.5f, 0), Vector3.UnitZ, out st, out _) && Near(st.X, 0.75f) && Near(st.Y, 0.5f), "3D: rotated 90° clockwise");

        // Moving a sticker by a point off its centre (as the 3D view does when it is grabbed away from the middle):
        // the grabbed point keeps its place in the picture.
        var g = new Layer { Mode = PlacementMode.Projected, Origin = Vector3.Zero, Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(0.4f, 0.6f), Depth = 0.2f, MaxAngle = 80, Rotation = 0.4f };
        var axes = Projection.Axes(g);
        var grabbed = axes.Right * 0.15f + axes.Down * -0.2f;
        var grab = new Vector2(Vector3.Dot(grabbed, axes.Right), Vector3.Dot(grabbed, axes.Down));
        new Projection(g).Map(default, grabbed, Vector3.UnitZ, out var before, out _);
        var target = new Vector3(0.3f, -0.1f, 0.05f);
        Placement.Aim(g, target, Vector3.UnitZ, g.Up);
        axes = Projection.Axes(g);
        g.Origin = target - axes.Right * grab.X - axes.Down * grab.Y;
        Check(new Projection(g).Map(default, target, Vector3.UnitZ, out var after, out _) && Near(after.X, before.X) && Near(after.Y, before.Y),
              "3D: a sticker moved by an off-centre point keeps that point under the mouse");

        // Fine placement: slide, in/out and tilt, from the front (toward = +z, up = +y, right = +x).
        var f = new Layer { Mode = PlacementMode.Projected, Origin = new Vector3(0, 1, 0.1f), Direction = -Vector3.UnitZ, Up = Vector3.UnitY, WorldSize = new Vector2(0.1f, 0.1f), Depth = 0.05f, MaxAngle = 80, Rotation = 0.7f };
        Placement.Slide(f, 0.01f, 0.002f);
        Check(Near(f.Origin.X, 0.01f) && Near(f.Origin.Y, 1.002f) && Near(f.Origin.Z, 0.1f), "3D: slide moves across its plane (its rotation aside), not onto the skin");
        Placement.Push(f, 0.003f);
        Check(Near(f.Origin.Z, 0.103f) && Near(f.Origin.X, 0.01f), "3D: push moves it out of the skin");
        var keep = f.Origin;
        Placement.Tilt(f, 10f * MathF.PI / 180f, 0);
        var fr = Projection.Frame(f);
        Check(fr.Up.Z > 0.15f && Near(fr.Right.X, 1) && f.Origin == keep, "3D: tilt up brings its top towards the viewer, centre kept");
        Placement.Tilt(f, -10f * MathF.PI / 180f, 0);
        fr = Projection.Frame(f);
        Check(Near(fr.Toward.Z, 1) && Near(fr.Up.Y, 1), "3D: tilting back undoes it");
        Placement.Tilt(f, 0, 20f * MathF.PI / 180f);
        fr = Projection.Frame(f);
        Check(fr.Toward.X > 0.3f && Near(fr.Up.Y, 1), "3D: swing right turns its face to the right");
        Check(Near(Vector3.Dot(fr.Right, fr.Up), 0) && Near(Vector3.Dot(fr.Right, fr.Toward), 0) && Near(Vector3.Dot(fr.Up, fr.Toward), 0),
              "3D: the frame stays square after tilting");
    }
}
