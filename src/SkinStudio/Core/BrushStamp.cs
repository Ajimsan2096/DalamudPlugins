using System;
using System.Numerics;
using Newtonsoft.Json;

namespace SkinStudio.Core;

/// <summary>
/// A brush tip made from a picture, like the brushes of painting programs (Photoshop, Procreate, ZBrush alphas…):
/// the picture is stamped along the stroke, as big as the brush, with the dynamics below. Its pixels say how much
/// each point paints (255 = fully). The picture is kept in <see cref="Alpha"/>; the settings are saved as JSON.
/// </summary>
public sealed class BrushStamp
{
    /// <summary>The largest side a tip is kept at (bigger pictures are shrunk when imported).</summary>
    public const int MaxSide = 1024;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    /// <summary>The file it was imported from (its name only), to tell where it came from.</summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>The pack it belongs to: the file or folder the user imported (a zip, a .brushset, a folder of brushes).</summary>
    public string Pack { get; set; } = string.Empty;
    /// <summary>A fingerprint of its picture, so the same tip is not imported twice.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>Distance between two stamps, as a share of the tip's size (0.02–3).</summary>
    public float Spacing { get; set; } = 0.25f;
    /// <summary>The tip's angle, in degrees.</summary>
    public float Angle { get; set; }
    /// <summary>Random turn of each stamp: 0 none, 1 any angle.</summary>
    public float AngleJitter { get; set; }
    /// <summary>Random shrinking of each stamp: 0 none, 1 down to nothing.</summary>
    public float SizeJitter { get; set; }
    /// <summary>How far each stamp is thrown off the line, across it, in tip sizes (0–2).</summary>
    public float Scatter { get; set; }
    /// <summary>Random lowering of each stamp's strength: 0 none, 1 down to nothing.</summary>
    public float OpacityJitter { get; set; }
    /// <summary>The tip turns with the stroke's direction (a chain or a braid follows the line).</summary>
    public bool FollowStroke { get; set; }
    /// <summary>Stamps laid at each step (with scatter, a spray of them).</summary>
    public int Count { get; set; } = 1;
    /// <summary>Each stamp may be flipped at random (left–right).</summary>
    public bool FlipJitter { get; set; }

    [JsonIgnore]
    public int Width { get; set; }
    [JsonIgnore]
    public int Height { get; set; }
    /// <summary>How much each pixel paints, row by row (0–255).</summary>
    [JsonIgnore]
    public byte[] Alpha { get; set; } = Array.Empty<byte>();

    [JsonIgnore]
    public bool Loaded => Alpha.Length == Width * Height && Width > 0 && Height > 0;

    /// <summary>A fingerprint of a picture (its size and pixels).</summary>
    public static string HashOf(int width, int height, byte[] alpha)
    {
        var data = new byte[alpha.Length + 8];
        BitConverter.GetBytes(width).CopyTo(data, 0);
        BitConverter.GetBytes(height).CopyTo(data, 4);
        alpha.CopyTo(data, 8);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data), 0, 12);
    }

    /// <summary>The settings only (the same picture), to change them without touching the one in use.</summary>
    public BrushStamp CopySettings() => (BrushStamp)MemberwiseClone();

    /// <summary>The tip at a point (pixels of the tip, centres at +0.5), bilinear; 0 outside. 0–1.</summary>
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

    /// <summary>
    /// The pixels one stamp touches on a <paramref name="w"/>×<paramref name="h"/> picture and how much (0–1), given to
    /// <paramref name="apply"/> (x, y, amount; true when it changed something). The stamp is centred on
    /// <paramref name="centre"/> (pixels), <paramref name="radius"/> pixels from the centre to the middle of its longer
    /// side, turned by <paramref name="angle"/> (radians) and flipped when asked.
    /// </summary>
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
        // Tip pixels per picture pixel: its longer side spans the brush's diameter.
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

    /// <summary>One stamp of a step: its offset from the dab's centre and size (in radii), angle (radians), flip and strength.</summary>
    public readonly record struct Pose(Vector2 Offset, float Scale, float Angle, bool Flip, float Amount);

    /// <summary>
    /// The stamps of one step of a stroke: the tip's dynamics (scatter, size, angle, strength, flip) drawn from
    /// <paramref name="random"/>. <paramref name="direction"/> is the stroke's (x right, y down).
    /// </summary>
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

    /// <summary>How much one stamp covers a point <paramref name="local"/> radii from the dab's centre (x right, y down); 0–1.</summary>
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
        // Tip pixels per radius: its longer side spans the dab's diameter.
        var k = Math.Max(Width, Height) / (2f * pose.Scale);
        return Sample(Width / 2f + lx * k, Height / 2f + ly * k) * pose.Amount;
    }

    /// <summary>
    /// The stamps of one step of a stroke on a picture of <paramref name="w"/>×<paramref name="h"/> (see
    /// <see cref="Poses"/>), each given to <paramref name="apply"/>. <paramref name="direction"/> is the stroke's, in
    /// picture pixels.
    /// </summary>
    public bool Step(int w, int h, Vector2 centre, Vector2 direction, float radius, ref uint random, Func<int, int, float, bool> apply)
    {
        var changed = false;
        foreach (var p in Poses(direction, ref random))
            changed |= Footprint(w, h, centre + p.Offset * radius, radius * p.Scale, p.Angle, p.Flip, p.Amount, apply);
        return changed;
    }
}
