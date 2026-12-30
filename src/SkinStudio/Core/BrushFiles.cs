using System;
using System.IO;
using System.IO.Compression;

namespace SkinStudio.Core;

/// <summary>A brush's small picture: how strong each of its Side × Side pixels is, and the size of the full picture.</summary>
public sealed record BrushThumb(int Width, int Height, byte[] Alpha)
{
    public const int Side = 64;

    public static BrushThumb Of(BrushStamp t)
    {
        const int side = Side;
        var alpha = new byte[side * side];
        var scale = MathF.Max(t.Width, t.Height) / (float)side;
        float ox = (side - t.Width / scale) / 2, oy = (side - t.Height / scale) / 2;
        var steps = Math.Clamp((int)MathF.Ceiling(scale), 1, 8);
        var values = new float[side * side];
        var peak = 0f;
        for (var y = 0; y < side; y++)
        for (var x = 0; x < side; x++)
        {
            var sum = 0f;
            for (var j = 0; j < steps; j++)
            for (var i = 0; i < steps; i++)
                sum += t.Sample((x - ox + (i + 0.5f) / steps) * scale, (y - oy + (j + 0.5f) / steps) * scale);
            values[y * side + x] = sum / (steps * steps);
            peak = MathF.Max(peak, values[y * side + x]);
        }
        var gain = peak > 0 ? 1f / peak : 1f;
        for (var i = 0; i < values.Length; i++)
            alpha[i] = (byte)(MathF.Pow(Math.Clamp(values[i] * gain, 0f, 1f), 0.7f) * 255f + 0.5f);
        return new BrushThumb(t.Width, t.Height, alpha);
    }

    /// <summary>White, as strong as the brush paints.</summary>
    public byte[] Rgba()
    {
        var px = new byte[Alpha.Length * 4];
        Array.Fill(px, (byte)255);
        for (var i = 0; i < Alpha.Length; i++)
            px[i * 4 + 3] = Alpha[i];
        return px;
    }
}

/// <summary>The two files of an imported brush: {id}.tip, its full picture, and {id}.thumb, its small one, which can always be made again.</summary>
public sealed class BrushFiles(string folder)
{
    // Changes when small pictures are made in another way, so old ones are made again.
    private const int ThumbMark = 0x31544842;
    private const int ThumbLength = 12 + BrushThumb.Side * BrushThumb.Side;

    private string TipPath(string id) => Path.Combine(folder, id + ".tip");
    private string ThumbPath(string id) => Path.Combine(folder, id + ".thumb");

    public void WriteTip(BrushStamp t)
    {
        Directory.CreateDirectory(folder);
        using var file = File.Create(TipPath(t.Id));
        using var z = new DeflateStream(file, CompressionLevel.Optimal);
        using var w = new BinaryWriter(z);
        w.Write(t.Width);
        w.Write(t.Height);
        w.Write(t.Alpha);
    }

    /// <summary>Puts the full picture in the brush. False when its file is missing or damaged; the brush is then left as it was.</summary>
    public bool ReadTip(BrushStamp t)
    {
        try
        {
            using var file = File.OpenRead(TipPath(t.Id));
            using var z = new DeflateStream(file, CompressionMode.Decompress);
            using var r = new BinaryReader(z);
            int w = r.ReadInt32(), h = r.ReadInt32();
            if (w <= 0 || h <= 0 || w > BrushStamp.MaxSide || h > BrushStamp.MaxSide)
                return false;
            var alpha = r.ReadBytes(w * h);
            if (alpha.Length != w * h)
                return false;
            t.Width = w;
            t.Height = h;
            t.Alpha = alpha;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The small picture: from its file or, the first time, from the full one. Works on any thread and doesn't touch the library's brushes.</summary>
    public BrushThumb? Thumb(string id)
    {
        if (ReadThumb(id) is { } saved)
            return saved;
        var t = new BrushStamp { Id = id };
        return ReadTip(t) ? MakeThumb(t) : null;
    }

    public BrushThumb MakeThumb(BrushStamp t)
    {
        var thumb = BrushThumb.Of(t);
        try
        {
            using var w = new BinaryWriter(File.Create(ThumbPath(t.Id)));
            w.Write(ThumbMark);
            w.Write(thumb.Width);
            w.Write(thumb.Height);
            w.Write(thumb.Alpha);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is made again next time.
        }
        return thumb;
    }

    private BrushThumb? ReadThumb(string id)
    {
        try
        {
            var path = ThumbPath(id);
            if (!File.Exists(path))
                return null;
            var data = File.ReadAllBytes(path);
            if (data.Length != ThumbLength || BitConverter.ToInt32(data, 0) != ThumbMark)
                return null;
            return new BrushThumb(BitConverter.ToInt32(data, 4), BitConverter.ToInt32(data, 8), data[12..]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Delete(string id)
    {
        foreach (var path in new[] { TipPath(id), ThumbPath(id) })
            try
            {
                File.Delete(path);
            }
            catch
            {
            }
    }
}
