using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace LinguaBridge;

/// <summary>
/// Keeps API keys out of the settings file in readable form. Windows encrypts them with the user's own account
/// (DPAPI), so a copied or shared LinguaBridge.json gives nobody the keys. In memory they are plain strings; keys
/// written by versions up to 1.18 (plain text) are still read, and encrypted by the next save.
/// </summary>
public sealed class SecretConverter : JsonConverter<string>
{
    private const string Prefix = "dpapi:";

    /// <summary>How a key is encrypted; replaced only by the tests, which do not run on Windows.</summary>
    internal static ISecretBox Box { get; set; } = new WindowsSecretBox();

    private static int plainTextRead;
    private static int unreadable;

    /// <summary>True once after a key was read in plain text: the settings should be saved now, to encrypt it.</summary>
    public static bool TakePlainTextRead() => Interlocked.Exchange(ref plainTextRead, 0) > 0;

    /// <summary>
    /// True once after a key could not be read back (settings copied from another PC or Windows account): the user
    /// has to paste it again.
    /// </summary>
    public static bool TakeUnreadable() => Interlocked.Exchange(ref unreadable, 0) > 0;

    public override void WriteJson(JsonWriter writer, string? value, JsonSerializer serializer)
    {
        if (string.IsNullOrEmpty(value))
        {
            writer.WriteValue(value ?? string.Empty);
            return;
        }
        // Without encryption (never seen on Windows or Wine) the key is kept as before rather than lost.
        var data = Box.Protect(Encoding.UTF8.GetBytes(value));
        writer.WriteValue(data == null ? value : Prefix + Convert.ToBase64String(data));
    }

    public override string ReadJson(JsonReader reader, Type objectType, string? existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        if (reader.TokenType != JsonToken.String || reader.Value is not string { Length: > 0 } stored)
            return string.Empty;
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
        {
            Interlocked.Increment(ref plainTextRead);
            return stored;
        }
        try
        {
            if (Box.Unprotect(Convert.FromBase64String(stored[Prefix.Length..])) is { } data)
                return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            // damaged: the same as not being able to read it
        }
        Interlocked.Increment(ref unreadable);
        return string.Empty;
    }
}

/// <summary>Encrypts and decrypts with a key only this user has. Null when it cannot be done.</summary>
internal interface ISecretBox
{
    byte[]? Protect(byte[] data);
    byte[]? Unprotect(byte[] data);
}

/// <summary>Windows' own per-user encryption (DPAPI, crypt32). Wine has it too.</summary>
internal sealed class WindowsSecretBox : ISecretBox
{
    private const int UiForbidden = 0x1;

    /// <summary>Mixed into the encryption, so another program's DPAPI data is never taken for a key.</summary>
    private static readonly byte[] Purpose = "LinguaBridge API key v1"u8.ToArray();

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr LocalFree(IntPtr memory);

    public byte[]? Protect(byte[] data) => Run(data, protect: true);

    public byte[]? Unprotect(byte[] data) => Run(data, protect: false);

    private static byte[]? Run(byte[] data, bool protect)
    {
        var inputPin = GCHandle.Alloc(data, GCHandleType.Pinned);
        var purposePin = GCHandle.Alloc(Purpose, GCHandleType.Pinned);
        var output = default(Blob);
        try
        {
            var input = new Blob { Size = data.Length, Data = inputPin.AddrOfPinnedObject() };
            var purpose = new Blob { Size = Purpose.Length, Data = purposePin.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref input, null, ref purpose, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref purpose, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok || output.Data == IntPtr.Zero || output.Size < 0)
                return null;
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (output.Data != IntPtr.Zero)
                LocalFree(output.Data);
            purposePin.Free();
            inputPin.Free();
        }
    }
}
