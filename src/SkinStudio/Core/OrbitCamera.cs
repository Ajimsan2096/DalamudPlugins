using System;
using System.Numerics;

namespace SkinStudio.Core;

/// <summary>
/// A camera that turns around a point: yaw around the vertical axis (0 = in front of the model, looking at -z),
/// pitch up and down, and a distance. Right-handed with y up, like the game's models.
/// </summary>
public struct OrbitCamera
{
    public Vector3 Target;
    public float Yaw;
    public float Pitch;
    public float Distance;
    /// <summary>Vertical field of view in radians.</summary>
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

    /// <summary>Focal length in pixels for an image <paramref name="height"/> tall.</summary>
    public readonly float Focal(int height) => height / 2f / MathF.Tan(Fov / 2);

    /// <summary>A point in pixels (top-left origin) and its depth along the view; false behind the camera.</summary>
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

    /// <summary>Moves the target in the view plane by a drag of <paramref name="pixels"/>.</summary>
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
