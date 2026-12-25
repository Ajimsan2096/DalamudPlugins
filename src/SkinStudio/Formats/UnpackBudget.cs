using System.IO;
using System.Threading;

namespace SkinStudio.Formats;

/// <summary>
/// How much an archive may take once unpacked, all its files and the archives inside it together. A few kilobytes can
/// unpack to terabytes on purpose ("zip bombs"): past the limit, reading stops instead of filling the memory or the disk.
/// </summary>
public sealed class UnpackBudget(long total)
{
    private long left = total;

    public void Take(long bytes)
    {
        if (Interlocked.Add(ref left, -bytes) < 0)
            throw new InvalidDataException("the archive is too big once unpacked");
    }

    /// <summary>Everything in a stream, within this budget and at most <paramref name="maxFile"/> bytes.</summary>
    public byte[] ReadAll(Stream s, long maxFile)
    {
        using var m = new MemoryStream();
        var buffer = new byte[1 << 16];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (m.Length + n > maxFile)
                throw new InvalidDataException("the file is too big");
            Take(n);
            m.Write(buffer, 0, n);
        }
        return m.ToArray();
    }
}
