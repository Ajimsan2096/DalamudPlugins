using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace SkinStudio.Formats;

/// <summary>Reads RAR and 7z archives in one go: their files are usually packed together, and opening one by one starts over each time.</summary>
public static class PackedFiles
{
    /// <summary>7-Zip packs with dictionaries of 64 MB and more in its best settings, over what the library allows on its own.</summary>
    private const long MaxDictionary = (1L << 30) + (1L << 20);

    static PackedFiles()
    {
        DictionarySizeLimits.Lzma = Math.Max(DictionarySizeLimits.Lzma, MaxDictionary);
        DictionarySizeLimits.Lzma2 = Math.Max(DictionarySizeLimits.Lzma2, MaxDictionary);
        DictionarySizeLimits.Rar5 = Math.Max(DictionarySizeLimits.Rar5, MaxDictionary);
        DictionarySizeLimits.Ppmd = Math.Max(DictionarySizeLimits.Ppmd, MaxDictionary);
    }

    /// <summary>Each file in turn, with '/' in its path. The stream is only good until the next one.</summary>
    public static IEnumerable<(string Key, Stream Data)> Read(Stream stream, Func<string, bool> wanted)
    {
        bool Take(IEntry e) => !e.IsDirectory && e.Key is { } key && !key.Contains("__MACOSX", StringComparison.Ordinal) && wanted(key);
        using var archive = ArchiveFactory.OpenArchive(stream);
        if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
        {
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
                if (Take(reader.Entry))
                {
                    using var s = reader.OpenEntryStream();
                    yield return (reader.Entry.Key!.Replace('\\', '/'), s);
                }
            yield break;
        }
        foreach (var e in archive.Entries.Where(Take))
        {
            using var s = e.OpenEntryStream();
            yield return (e.Key!.Replace('\\', '/'), s);
        }
    }
}

/// <summary>A temporary file that keeps what was unpacked out of memory. It goes away when it is closed.</summary>
public sealed class Spool : IDisposable
{
    private readonly FileStream file = new(Path.Combine(Path.GetTempPath(), $"bodystudio-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite,
                                           FileShare.None, 1 << 16, FileOptions.DeleteOnClose);

    public (long Start, long Length) Add(Stream data, long max, UnpackBudget budget)
    {
        lock (file)
        {
            file.Seek(0, SeekOrigin.End);
            var start = file.Position;
            var buffer = new byte[1 << 16];
            int n;
            while ((n = data.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (file.Position - start + n > max)
                    throw new InvalidDataException("the file is too big");
                budget.Take(n);
                file.Write(buffer, 0, n);
            }
            return (start, file.Position - start);
        }
    }

    public byte[] Read((long Start, long Length) at)
    {
        var bytes = new byte[at.Length];
        lock (file)
        {
            file.Position = at.Start;
            file.ReadExactly(bytes);
        }
        return bytes;
    }

    public Stream Open((long Start, long Length) at) => new Part(file, at.Start, at.Length);

    public void Dispose() => file.Dispose();

    private sealed class Part(FileStream file, long start, long length) : Stream
    {
        private long position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => position; set => position = value; }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var left = (int)Math.Min(buffer.Length, Math.Max(0, length - position));
            if (left == 0)
                return 0;
            lock (file)
            {
                file.Position = start + position;
                left = file.Read(buffer[..left]);
            }
            position += left;
            return left;
        }

        public override long Seek(long offset, SeekOrigin origin) => position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => position + offset,
            _ => length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>The size of a picture from the first bytes of its file, without decoding it.</summary>
public static class PictureSize
{
    public static (int Width, int Height)? Read(byte[] d)
    {
        int Le(int o, int n) => n == 2 ? d[o] | d[o + 1] << 8 : d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24;
        int Be(int o, int n) => n == 2 ? d[o] << 8 | d[o + 1] : d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3];
        if (d.Length < 30)
            return null;
        if (d[0] == 0x89 && d[1] == 'P')
            return (Be(16, 4), Be(20, 4));
        if (d[0] == 'D' && d[1] == 'D' && d[2] == 'S')
            return (Le(16, 4), Le(12, 4));
        if (d[0] == 'B' && d[1] == 'M')
            return (Le(18, 4), Math.Abs(Le(22, 4)));
        if (d[0] == 0xFF && d[1] == 0xD8)
            for (var o = 2; o + 9 < d.Length && d[o] == 0xFF; o += 2 + Be(o + 2, 2))
                if (d[o + 1] is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                    return (Be(o + 7, 2), Be(o + 5, 2));
        return null;
    }

    /// <summary>The game's textures have sides like 512 or 2048; the photos that come with a mod hardly ever do.</summary>
    public static bool IsTexture((int Width, int Height) size) =>
        size.Width >= 64 && size.Height >= 64 && (size.Width & size.Width - 1) == 0 && (size.Height & size.Height - 1) == 0;
}
