using System;
using System.IO;
using System.Text;

namespace DalamudPlugins.Shared.Security;

/// <summary>
/// Writes a file so that it is always complete: the new content goes to a temporary file next to it, which then
/// takes its place. A crash, a full disk or a closed game in the middle leaves the previous file untouched.
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string text) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));

    public static void WriteAllBytes(string path, byte[] data) => Write(path, s => s.Write(data));

    public static void Write(string path, Action<Stream> write)
    {
        var temp = $"{path}.{Guid.NewGuid().ToString("N")[..8]}.tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                write(file);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // left behind: the original problem is the one worth reporting
        }
    }
}
