using System;
using System.Numerics;
using Newtonsoft.Json;

namespace SkinStudio.Core;

public sealed class BrushStamp
{
    public const int MaxSide = 1024;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Pack { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;

    public float Spacing { get; set; } = 0.25f;
    public float Angle { get; set; }
    public float AngleJitter { get; set; }
    public float SizeJitter { get; set; }
    public float Scatter { get; set; }
    public float OpacityJitter { get; set; }
    public bool FollowStroke { get; set; }
    public int Count { get; set; } = 1;
    public bool FlipJitter { get; set; }

    [JsonIgnore]
    public int Width { get; set; }
    [JsonIgnore]
    public int Height { get; set; }
    [JsonIgnore]
    public byte[] Alpha { get; set; } = Array.Empty<byte>();

    [JsonIgnore]
    public bool Loaded => Alpha.Length == Width * Height && Width > 0 && Height > 0;

    public static string HashOf(int width, int height, byte[] alpha)
    {
        var data = new byte[alpha.Length + 8];
        BitConverter.GetBytes(width).CopyTo(data, 0);
        BitConverter.GetBytes(height).CopyTo(data, 4);
        alpha.CopyTo(data, 8);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data), 0, 12);
    }

    public BrushStamp CopySettings() => (BrushStamp)MemberwiseClone();

    public float Sample(float x, float y)
    {
        x -= 0.5f;
        y -= 0.5f;
        if (x <= -1 || y <= -1 || x >= Width || y >= Height)
            return 0f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float tx = x - x0, ty = y - y0;
        float P(int px, int py) => px < 0 || py < 0 || px >= Width || py >= Height ? 0f : Alpha[py * Width + px];
        var top = P(x0, y0) + (P(x0 + 1, y0) - P(x0, y0)) * tx;
        var bottom = P(x0, y0 + 1) + (P(x0 + 1, y0 + 1) - P(x0, y0 + 1)) * tx;
        return (top + (bottom - top) * ty) / 255f;
    }

    public bool Footprint(int w, int h, Vector2 centre, float radius, float angle, bool flip, float amount, Func<int, int, float, bool> apply)
    {
        if (!Loaded || radius <= 0 || amount <= 0)
            return false;
        var reach = radius * 1.4143f;
        var x0 = Math.Max(0, (int)MathF.Floor(centre.X - reach));
        var x1 = Math.Min(w - 1, (int)MathF.Ceiling(centre.X + reach));
        var y0 = Math.Max(0, (int)MathF.Floor(centre.Y - reach));
        var y1 = Math.Min(h - 1, (int)MathF.Ceiling(centre.Y + reach));
        float cos = MathF.Cos(-angle), sin = MathF.Sin(-angle);
        var scale = Math.Max(Width, Height) / (2f * radius);
        var changed = false;
        for (var y = y0; y <= y1; y++)
        {
            var dy = y + 0.5f - centre.Y;
            for (var x = x0; x <= x1; x++)
            {
                var dx = x + 0.5f - centre.X;
                var lx = dx * cos - dy * sin;
                var ly = dx * sin + dy * cos;
                if (flip)
                    lx = -lx;
                var f = Sample(Width / 2f + lx * scale, Height / 2f + ly * scale) * amount;
                if (f > 0)
                    changed |= apply(x, y, f);
            }
        }
        return changed;
    }

    public readonly record struct Pose(Vector2 Offset, float Scale, float Angle, bool Flip, float Amount);

    public Pose[] Poses(Vector2 direction, ref uint random)
    {
        var dir = direction.LengthSquared() > 1e-12f ? Vector2.Normalize(direction) : Vector2.UnitX;
        var across = new Vector2(-dir.Y, dir.X);
        var poses = new Pose[Math.Clamp(Count, 1, 16)];
        for (var i = 0; i < poses.Length; i++)
        {
            var scale = 1f - Math.Clamp(SizeJitter, 0f, 1f) * Dabs.Next(ref random);
            var angle = Angle * MathF.PI / 180f + (FollowStroke ? MathF.Atan2(dir.Y, dir.X) : 0f) +
                        (Dabs.Next(ref random) * 2 - 1) * MathF.PI * Math.Clamp(AngleJitter, 0f, 1f);
            var offset = across * ((Dabs.Next(ref random) * 2 - 1) * Math.Clamp(Scatter, 0f, 2f) * 2);
            var amount = 1f - Math.Clamp(OpacityJitter, 0f, 1f) * Dabs.Next(ref random);
            var flip = FlipJitter && Dabs.Next(ref random) < 0.5f;
            poses[i] = new Pose(offset, scale, angle, flip, amount);
        }
        return poses;
    }

    public float At(Vector2 local, Pose pose)
    {
        if (!Loaded || pose.Scale <= 0 || pose.Amount <= 0)
            return 0f;
        var d = local - pose.Offset;
        float cos = MathF.Cos(-pose.Angle), sin = MathF.Sin(-pose.Angle);
        var lx = d.X * cos - d.Y * sin;
        var ly = d.X * sin + d.Y * cos;
        if (pose.Flip)
            lx = -lx;
        var k = Math.Max(Width, Height) / (2f * pose.Scale);
        return Sample(Width / 2f + lx * k, Height / 2f + ly * k) * pose.Amount;
    }

    public bool Step(int w, int h, Vector2 centre, Vector2 direction, float radius, ref uint random, Func<int, int, float, bool> apply)
    {
        var changed = false;
        foreach (var p in Poses(direction, ref random))
            changed |= Footprint(w, h, centre + p.Offset * radius, radius * p.Scale, p.Angle, p.Flip, p.Amount, apply);
        return changed;
    }
}
