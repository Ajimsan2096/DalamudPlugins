using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace LinguaBridge.Translation;

/// <summary>
/// Which addresses an AI provider may have. The requests carry the user's key and other people's chat, so they only
/// go out encrypted (https); plain http is for a model on this PC or on the user's own network.
/// </summary>
public static class Endpoint
{
    private static readonly string[] LocalSuffixes = { ".local", ".lan", ".home", ".home.arpa", ".internal", ".localhost" };

    /// <summary>The address of <paramref name="path"/> under a provider's base URL, or null when it may not be used.</summary>
    public static Uri? Build(string baseUrl, string path)
    {
        if (!Uri.TryCreate(baseUrl.Trim().TrimEnd('/') + path, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return null;
        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && IsOwnNetwork(uri)) ? uri : null;
    }

    /// <summary>True when a base URL can be used as it is (settings: warns while it cannot).</summary>
    public static bool IsAllowed(string baseUrl) => Build(baseUrl, "/models") != null;

    /// <summary>This PC, or an address that only exists inside a home / office network.</summary>
    public static bool IsOwnNetwork(Uri uri)
    {
        if (uri.IsLoopback)
            return true;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
            return IsPrivate(ip);
        var host = uri.Host.TrimEnd('.');
        // A name without dots ("my-server") is only found on the local network.
        return !host.Contains('.') || LocalSuffixes.Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip))
            return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) ||
               (b[0] == 100 && b[1] is >= 64 and <= 127); // 100.64/10: private overlay networks (Tailscale...)
    }
}
