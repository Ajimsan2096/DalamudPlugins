using System;
using System.IO;
using System.Text;

namespace SkinStudio.Services;

/// <summary>Writes a file whole or not at all: what was there stays until the new one is ready.</summary>
internal static class SafeFile
{
    public static void Write(string file, Action<string> write)
    {
        var tmp = file + ".tmp";
        try
        {
            File.Delete(tmp);
            write(tmp);
            File.Move(tmp, file, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static void WriteText(string file, string text) => Write(file, tmp => File.WriteAllText(tmp, text, new UTF8Encoding(false)));

    public static void WriteBytes(string file, byte[] data) => Write(file, tmp => File.WriteAllBytes(tmp, data));
}
