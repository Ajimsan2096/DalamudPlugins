using System;
using System.Collections.Generic;
using System.Numerics;
using SkinStudio.Core;
using static SkinStudio.Tests.Assert;

namespace SkinStudio.Tests;

/// <summary>Stickers rolled around a limb: the limb is found and the picture carries on round the back.</summary>
public static class WrapTests
{
    /// <summary>A closed tube (an arm) of <paramref name="radius"/> along <paramref name="axis"/> through the origin.</summary>
    private static BakeSurface Tube(float radius, Vector3 axis, float length = 0.3f, int around = 48, int rings = 40)
    {
        axis = Vector3.Normalize(axis);
        var side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
        var front = Vector3.Cross(side, axis);
        var pos = new List<Vector3>();
        var nrm = new List<Vector3>();
        var uv = new List<Vector2>();
        for (var r = 0; r <= rings; r++)
            for (var a = 0; a < around; a++)
            {
                var ang = a * MathF.Tau / around;
                var o = front * MathF.Cos(ang) + side * MathF.Sin(ang);
                pos.Add(o * radius + axis * (r / (float)rings - 0.5f) * length);
                nrm.Add(o);
                uv.Add(new Vector2(a / (float)around, r / (float)rings));
            }
        var idx = new List<int>();
        for (var r = 0; r < rings; r++)
            for (var a = 0; a < around; a++)
            {
                int i0 = r * around + a, i1 = r * around + (a + 1) % around, i2 = i0 + around, i3 = i1 + around;
                idx.AddRange(new[] { i0, i2, i1, i1, i2, i3 });
            }
        return new BakeSurface { Positions = pos.ToArray(), Normals = nrm.ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray() };
    }

    public static void Run()
    {
        const float R = 0.04f;
        var arm = new[] { Tube(R, Vector3.UnitY) };
        var fit = LimbFit.Fit(new Vector3(0, 0, R), -Vector3.UnitZ, arm);
        Check(fit is { } f0 && MathF.Abs(f0.Radius - R) < R * 0.15f && MathF.Abs(Vector3.Dot(f0.Axis, Vector3.UnitY)) > 0.98f
              && new Vector2(f0.Center.X, f0.Center.Z).Length() < 0.006f,
              $"limb: found the arm's axis and girth ({fit})");

        var tilted = new[] { Tube(R, new Vector3(1, 1, 0)) };
        var fit2 = LimbFit.Fit(new Vector3(0, 0, R), -Vector3.UnitZ, tilted);
        Check(fit2 is { } f2 && MathF.Abs(Vector3.Dot(f2.Axis, Vector3.Normalize(new Vector3(1, 1, 0)))) > 0.97f, $"limb: a slanted arm ({fit2})");

        // An arm hanging 2 cm from the torso: the torso must not pull the fit or take the paint.
        var torso = Tube(0.12f, Vector3.UnitY, 0.5f, 96, 50);
        var moved = new BakeSurface { Positions = Array.ConvertAll(torso.Positions, p => p + new Vector3(-0.18f, 0, 0)), Normals = torso.Normals, Uvs = torso.Uvs, Indices = torso.Indices };
        var near = new[] { arm[0], moved };
        var fit3 = LimbFit.Fit(new Vector3(0, 0, R), -Vector3.UnitZ, near);
        Check(fit3 is { } f3 && MathF.Abs(f3.Radius - R) < R * 0.2f && MathF.Abs(Vector3.Dot(f3.Axis, Vector3.UnitY)) > 0.97f
              && new Vector2(f3.Center.X, f3.Center.Z).Length() < 0.01f, $"limb: an arm beside the torso ({fit3})");

        var waist = LimbFit.Fit(new Vector3(-0.18f, 0, 0.12f), -Vector3.UnitZ, near);
        Check(waist is { } w && MathF.Abs(w.Radius - 0.12f) < 0.02f && MathF.Abs(Vector3.Dot(w.Axis, Vector3.UnitY)) > 0.95f, $"limb: round the waist ({waist})");

        // A band nearly as wide as the arm's girth, centred on its front.
        var girth = MathF.Tau * R;
        var layer = new Layer
        {
            Mode = PlacementMode.Projected, Origin = new Vector3(0, 0, R), Direction = -Vector3.UnitZ, Up = Vector3.UnitY,
            WorldSize = new Vector2(girth * 0.96f, 0.05f), Wrap = true,
        };
        var wrapped = new Projection(layer, fit);
        var flatLayer = layer.Clone();
        flatLayer.Wrap = false;
        var flat = new Projection(flatLayer, fit);
        Vector3 At(float deg) => new(MathF.Sin(deg * MathF.PI / 180f) * R, 0, MathF.Cos(deg * MathF.PI / 180f) * R);
        Vector3 Out(float deg) => Vector3.Normalize(At(deg));

        Check(wrapped.Map(default, At(0), Out(0), out var st, out _) && Near(st.X, 0.5f, 0.02f) && Near(st.Y, 0.5f, 0.02f), "wrap: centre on the front");
        Check(wrapped.Map(default, At(120), Out(120), out _, out _) && !flat.Map(default, At(120), Out(120), out _, out _),
              "wrap: reaches the side a flat sticker can't");
        var endA = wrapped.Map(default, At(170), Out(170), out var a, out _);
        var endB = wrapped.Map(default, At(-170), Out(-170), out var b, out _);
        Check(endA && endB && a.X > 0.9f && b.X < 0.1f, $"wrap: both ends meet at the back ({a.X:0.00}, {b.X:0.00})");
        Check(!wrapped.Map(default, At(60) + new Vector3(0, 0.04f, 0), Out(60), out _, out _), "wrap: not beyond the picture's height");
        Check(!wrapped.Map(default, At(60) * 2.5f, Out(60), out _, out _), "wrap: not on skin away from the limb");
        Check(!wrapped.Map(default, At(60) * 0.9f, -Out(60), out _, out _), "wrap: not on skin facing the limb");

        // Normal maps: the picture's "right" follows the skin round the arm.
        var side = wrapped.ToSkinTangent(new Vector3(1, 0, 0), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        Check(Near(side.X, 1f, 0.02f), "wrap: normal map on the front");
        var t = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Out(90)));
        var back = wrapped.ToSkinTangent(new Vector3(1, 0, 0), t, -Vector3.UnitY, Out(90));
        Check(Near(back.X, 1f, 0.02f), $"wrap: normal map turned round the side ({back})");

        // Arms sloping down at 45° (Bibo+, A-pose) and 34° (TBSE), the band placed facing the view (up = world up):
        // it still makes a ring round the arm, not a slanted strip across its front; turned 90° it runs along it.
        foreach (var slope in new[] { Vector3.Normalize(new Vector3(1, -1, 0)), Vector3.Normalize(new Vector3(0.83f, -0.57f, 0)) })
            SlopingBand(slope, girth);

        // Without a limb to wrap around (or with it off) it is a flat sticker.
        Check(!new Projection(layer).Map(default, At(120), Out(120), out _, out _), "wrap: flat when no limb was found");
    }

    private static void SlopingBand(Vector3 slope, float girth)
    {
        const float R = 0.04f;
        var aPose = new[] { Tube(R, slope) };
        var fit4 = LimbFit.Fit(new Vector3(0, 0, R), -Vector3.UnitZ, aPose);
        var ring = new Layer
        {
            Mode = PlacementMode.Projected, Origin = new Vector3(0, 0, R), Direction = -Vector3.UnitZ, Up = Vector3.UnitY,
            WorldSize = new Vector2(girth * 0.96f, 0.03f), Wrap = true,
        };
        var ringProjection = new Projection(ring, fit4);
        var sideAxis = Vector3.Normalize(Vector3.Cross(slope, Vector3.UnitZ));
        Vector3 Round(float deg) => (Vector3.UnitZ * MathF.Cos(deg * MathF.PI / 180f) + sideAxis * MathF.Sin(deg * MathF.PI / 180f)) * R;
        var allRound = true;
        for (var deg = -160; deg <= 160; deg += 20)
            allRound &= ringProjection.Map(default, Round(deg), Vector3.Normalize(Round(deg)), out _, out _);
        Check(fit4 != null && allRound, $"wrap: a band on an arm sloping {MathF.Atan2(-slope.Y, slope.X) * 180 / MathF.PI:0}° goes all the way round it");
        Check(!ringProjection.Map(default, Round(0) + slope * 0.03f, Vector3.UnitZ, out _, out _), "wrap: …and stays a narrow ring");
        // The outline the 3D view draws lies on the arm and is the picture's border.
        var outline = ringProjection.WrappedOutline(8)!;
        var onBorder = true;
        var why = "";
        // Read back through a picture 2% larger (the border itself sits exactly on 0 or 1).
        var larger = ring.Clone();
        larger.WorldSize *= 1.02f;
        var check = new Projection(larger, fit4);
        foreach (var q in outline)
        {
            if (!onBorder) break;
            var radial = q - Vector3.Dot(q, slope) * slope;
            var mapped = check.Map(default, q, Vector3.Normalize(radial), out var qs, out _);
            onBorder &= MathF.Abs(radial.Length() - R) < R * 0.2f && mapped
                        && MathF.Min(MathF.Min(qs.X, 1 - qs.X), MathF.Min(qs.Y, 1 - qs.Y)) < 0.02f;
            if (!onBorder) why = $" {q} r={radial.Length():0.000} mapped={mapped} st={qs}";
        }
        Check(outline.Length == 32 && onBorder && new Projection(ring).WrappedOutline() == null, $"wrap: its outline runs round the arm along the picture's border{why}");
        ring.Rotation = MathF.PI / 2;
        var along = new Projection(ring, fit4);
        Check(along.Map(default, Round(0) + slope * 0.1f, Vector3.UnitZ, out _, out _) && !along.Map(default, Round(90), Vector3.Normalize(Round(90)), out _, out _),
              "wrap: …turned 90° it runs along the arm");
    }
}
