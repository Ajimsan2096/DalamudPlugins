using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DalamudPlugins.Shared.Security;
using DalamudPlugins.Shared.Textures;

namespace SkinStudio.Services;

/// <summary>
/// The name of every online font written in it, drawn beforehand: the library shows them all without downloading thousands of
/// fonts. A single file, downloaded once, made by scripts/FontSamples. Fonts newer than it are drawn from their own file.
/// </summary>
internal sealed class FontSamples
{
    private const string Url = "https://raw.githubusercontent.com/Ajimsan2096/DalamudPlugins/main/assets/SkinStudio/fonts/samples.bin";
    /// <summary>SHA-256 of the file: another one is never opened.</summary>
    public const string Hash = "d1d80d60ca3c39dc90c23c0a342b79503628221992a757127be0b6e1aa78e1e5";
    /// <summary>Pixels of the size of the letters.</summary>
    public const int PerEm = 48;
    public const int MaxWidth = 1024, MaxHeight = 512, MaxFile = 24 * 1024 * 1024;

    private const uint Magic = 0x31534642;

    private readonly string path;
    private readonly string hash;
    private readonly Func<string, int, Func<byte[], bool>, Task<byte[]>> download;
    private volatile Dictionary<string, ReadOnlyMemory<byte>>? all;
    private Task? opening;

    public FontSamples(string path, Func<string, int, Func<byte[], bool>, Task<byte[]>> download, string hash = Hash)
    {
        this.path = path;
        this.download = download;
        this.hash = hash;
    }

    /// <summary>They are on their way: it isn't worth bringing the fonts themselves meanwhile.</summary>
    public bool Coming => opening is { IsCompleted: false };

    public bool Has(string id) => all?.ContainsKey(id) == true;

    /// <summary>Opens the file, or downloads it. After it failed, it is tried again.</summary>
    public void Prepare(bool again = false)
    {
        if (all == null && (opening == null || again && opening.IsCompleted))
            opening = Task.Run(Open);
    }

    private async Task Open()
    {
        try
        {
            var data = File.Exists(path) && new FileInfo(path).Length <= MaxFile ? await File.ReadAllBytesAsync(path).ConfigureAwait(false) : null;
            if (data == null || !Good(data))
            {
                data = await download(Url, MaxFile, Good).ConfigureAwait(false);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.WriteAllBytes(path, data);
            }
            all = Read(data);
        }
        catch (Exception ex)
        {
            DiagLog.Debug(ex, "Body Studio: the samples of the fonts are not available");
        }
    }

    private bool Good(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).Equals(hash, StringComparison.OrdinalIgnoreCase);

    /// <summary>White letters, or null when there is none for that font.</summary>
    public RgbaImage? Get(string id) => all is { } known && known.TryGetValue(id, out var data) ? Unpack(data) : null;

    // The file: how many there are, for each one its id and how long it is, and then all of them. Each is its size and its
    // opacity in 16 levels, two pixels a byte, compressed.

    public static byte[] Write(IEnumerable<(string Id, RgbaImage Image)> samples)
    {
        var made = samples.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => (Id: Encoding.ASCII.GetBytes(s.Id), Data: Pack(s.Image))).ToList();
        using var to = new MemoryStream();
        using var w = new BinaryWriter(to);
        w.Write(Magic);
        w.Write(made.Count);
        foreach (var (id, data) in made)
        {
            w.Write((byte)id.Length);
            w.Write(id);
            w.Write(data.Length);
        }
        foreach (var (_, data) in made)
            w.Write(data);
        return to.ToArray();
    }

    public static Dictionary<string, ReadOnlyMemory<byte>> Read(byte[] file)
    {
        using var r = new BinaryReader(new MemoryStream(file));
        if (r.ReadUInt32() != Magic || r.ReadInt32() is var count && count is < 0 or > 100_000)
            throw new InvalidDataException("not a file of samples");
        var lengths = new List<(string Id, int Length)>();
        for (var i = 0; i < count; i++)
            lengths.Add((Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte())), r.ReadInt32()));
        var at = (int)r.BaseStream.Position;
        var made = new Dictionary<string, ReadOnlyMemory<byte>>(count);
        foreach (var (id, length) in lengths)
        {
            if (length < 0 || length > file.Length - at)
                throw new InvalidDataException("the file of samples is cut short");
            made[id] = file.AsMemory(at, length);
            at += length;
        }
        return made;
    }

    private static byte[] Pack(RgbaImage image)
    {
        var stride = (image.Width + 1) / 2;
        var half = new byte[stride * image.Height];
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                half[y * stride + x / 2] |= (byte)((image.Pixels[(y * image.Width + x) * 4 + 3] + 8) / 17 << (x % 2 * 4));
        using var to = new MemoryStream();
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(size, (ushort)image.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(size[2..], (ushort)image.Height);
        to.Write(size);
        using (var zip = new BrotliStream(to, CompressionLevel.SmallestSize, true))
            zip.Write(half);
        return to.ToArray();
    }

    private static RgbaImage Unpack(ReadOnlyMemory<byte> data)
    {
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data.Span), height = BinaryPrimitives.ReadUInt16LittleEndian(data.Span[2..]);
        if (width is 0 or > MaxWidth || height is 0 or > MaxHeight)
            throw new InvalidDataException("a sample has an impossible size");
        var stride = (width + 1) / 2;
        var half = new byte[stride * height];
        using (var zip = new BrotliStream(new MemoryStream(data[4..].ToArray()), CompressionMode.Decompress))
            zip.ReadExactly(half);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var o = (y * width + x) * 4;
                pixels[o] = pixels[o + 1] = pixels[o + 2] = 255;
                pixels[o + 3] = (byte)((half[y * stride + x / 2] >> (x % 2 * 4) & 15) * 17);
            }
        return new RgbaImage { Width = width, Height = height, Pixels = pixels };
    }
}
