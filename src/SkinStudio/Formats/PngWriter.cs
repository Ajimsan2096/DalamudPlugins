using DalamudPlugins.Shared.Textures;
using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SkinStudio.Formats;

/// <summary>
/// Writes an RGBA picture as a PNG (8 bits per channel, with transparency), so a layer can be taken to another body
/// or another program. Plain zlib from .NET, no image library.
/// </summary>
public static class PngWriter
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    public static void Write(string path, RgbaImage img) => File.WriteAllBytes(path, Encode(img));

    public static byte[] Encode(RgbaImage img)
    {
        int w = img.Width, h = img.Height;
        if (w <= 0 || h <= 0 || img.Pixels.Length < w * h * 4)
            throw new ArgumentException("The picture has no pixels.");
        using var output = new MemoryStream();
        output.Write(Signature);

        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)w);
        WriteBigEndian(header, 4, (uint)h);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        Chunk(output, "IHDR", header);

        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
            {
                var row = new byte[w * 4 + 1];
                var prev = new byte[w * 4];
                for (var y = 0; y < h; y++)
                {
                    // "Up" filter: each byte minus the one above; skin textures compress much better this way.
                    row[0] = 2;
                    var o = y * w * 4;
                    for (var i = 0; i < w * 4; i++)
                    {
                        var b = img.Pixels[o + i];
                        row[i + 1] = (byte)(b - prev[i]);
                        prev[i] = b;
                    }
                    z.Write(row);
                }
            }
            Chunk(output, "IDAT", raw.ToArray());
        }
        Chunk(output, "IEND", Array.Empty<byte>());
        return output.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBigEndian(len, 0, (uint)data.Length);
        s.Write(len);
        var t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        var crc = Crc(Crc(0xFFFFFFFFu, t), data) ^ 0xFFFFFFFFu;
        var c = new byte[4];
        WriteBigEndian(c, 0, crc);
        s.Write(c);
    }

    private static void WriteBigEndian(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static readonly uint[] CrcTable = MakeTable();

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    /// <summary>The PNG (zlib) CRC-32 carried on from <paramref name="crc"/> over <paramref name="data"/>.</summary>
    public static uint Crc(uint crc, byte[] data)
    {
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
