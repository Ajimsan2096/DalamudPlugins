using System;
using System.Numerics;

namespace SkinStudio.Core;

public record struct OrbitCamera
{
    public Vector3 Target;
    public float Yaw;
    public float Pitch;
    public float Distance;
    public float Fov;

    public static OrbitCamera Fit(Vector3 min, Vector3 max)
    {
        var size = max - min;
        var fov = 30f * MathF.PI / 180f;
        var height = MathF.Max(size.Y, MathF.Max(size.X, size.Z));
        return new OrbitCamera
        {
            Target = (min + max) / 2,
            Yaw = 0,
            Pitch = 0,
            Fov = fov,
            Distance = MathF.Max(0.1f, height * 0.55f / MathF.Tan(fov / 2) + size.Z / 2),
        };
    }

    public readonly Vector3 Position =>
        Target + Distance * new Vector3(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch));

    public readonly Vector3 Forward => Vector3.Normalize(Target - Position);

    public readonly Vector3 Right
    {
        get
        {
            var r = Vector3.Cross(Forward, Vector3.UnitY);
            return r.LengthSquared() > 1e-8f ? Vector3.Normalize(r) : new Vector3(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
        }
    }

    public readonly Vector3 Up => Vector3.Cross(Right, Forward);

    public readonly float Focal(int height) => height / 2f / MathF.Tan(Fov / 2);

    public readonly bool ToScreen(Vector3 p, int width, int height, out Vector2 screen, out float depth)
    {
        var d = p - Position;
        depth = Vector3.Dot(d, Forward);
        if (depth <= 1e-4f)
        {
            screen = default;
            return false;
        }
        var f = Focal(height) / depth;
        screen = new Vector2(width / 2f + Vector3.Dot(d, Right) * f, height / 2f - Vector3.Dot(d, Up) * f);
        return true;
    }

    public void Pan(Vector2 pixels, int height)
    {
        var k = Distance / Focal(height);
        Target += (-Right * pixels.X + Up * pixels.Y) * k;
    }

    public void Orbit(Vector2 pixels)
    {
        Yaw -= pixels.X * 0.01f;
        Pitch = Math.Clamp(Pitch + pixels.Y * 0.01f, -1.5f, 1.5f);
    }
}

public readonly struct CameraView
{
    private readonly Vector3 position, forward, right, up;
    private readonly float focal, centreX, centreY;

    public CameraView(OrbitCamera cam, int width, int height)
    {
        position = cam.Position;
        forward = cam.Forward;
        right = cam.Right;
        up = cam.Up;
        focal = cam.Focal(height);
        centreX = width / 2f;
        centreY = height / 2f;
    }

    public bool ToScreen(Vector3 p, out Vector2 screen, out float depth)
    {
        var d = p - position;
        depth = Vector3.Dot(d, forward);
        if (depth <= 1e-4f)
        {
            screen = default;
            return false;
        }
        var f = focal / depth;
        screen = new Vector2(centreX + Vector3.Dot(d, right) * f, centreY - Vector3.Dot(d, up) * f);
        return true;
    }
}
