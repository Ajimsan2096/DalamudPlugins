using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DalamudPlugins.Shared.Security;

/// <summary>
/// Takes personal data out of text that ends up in a log or a report people paste in public: API keys, the Windows
/// user name inside paths, servers and e-mail addresses.
/// </summary>
public static partial class Redactor
{
    public const string Key = "<key>";
    public const string User = "<user>";

    private const int ShortestSecret = 6;
    private static volatile string[] secrets = Array.Empty<string>();

    /// <summary>Exact values to hide wherever they appear (the user's own API keys). Replaces the previous list.</summary>
    public static void SetSecrets(IEnumerable<string?> values) =>
        secrets = values.Where(v => v != null && v.Trim().Length >= ShortestSecret).Select(v => v!.Trim())
                        .Distinct().OrderByDescending(v => v.Length).ToArray();

    // "C:\Users\Name\...", "Z:\home\name\..." (Wine), "/home/name", also with the doubled backslashes of json.
    [GeneratedRegex(@"([\\/]{1,4}(?:users|home|documents and settings)[\\/]{1,4})([^\\/:*?""<>|\r\n']+)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex HomeRegex();

    [GeneratedRegex(@"(?<![\w:\\/.])(\\\\|\\\\\\\\)[^\\/\s""'<>|?*]+(\\{1,2}[^\\/\s""'<>|?*]+)", RegexOptions.CultureInvariant, 250)]
    private static partial Regex ServerRegex();

    [GeneratedRegex(@"\b(Bearer|DeepL-Auth-Key|Basic)\s+[^\s""',;]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex AuthorizationRegex();

    [GeneratedRegex(@"\b(?:sk|gsk|csk|xai|pplx|hf)[-_][A-Za-z0-9_\-]{12,}|\bAIza[A-Za-z0-9_\-]{20,}|" +
                    @"\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}:fx\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex KeyRegex();

    [GeneratedRegex(@"([?&](?:api[_-]?key|key|token|access_token|auth)=)[^&\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex QueryKeyRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+\-]{1,64}@[A-Za-z0-9\-]{1,63}(?:\.[A-Za-z0-9\-]{1,63}){1,4}\b", RegexOptions.CultureInvariant, 250)]
    private static partial Regex EmailRegex();

    /// <summary><paramref name="text"/> without personal data. Null stays null.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public static string? Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        try
        {
            foreach (var secret in secrets)
                text = text.Replace(secret, Key, StringComparison.Ordinal);
            text = AuthorizationRegex().Replace(text, "$1 " + Key);
            text = KeyRegex().Replace(text, Key);
            text = QueryKeyRegex().Replace(text, "$1" + Key);
            text = EmailRegex().Replace(text, "<email>");
            text = ServerRegex().Replace(text, @"\\<server>$2");
            text = HomeRegex().Replace(text, "$1" + User);
            return UserFolder(text);
        }
        catch (RegexMatchTimeoutException)
        {
            // Better no detail than somebody's data.
            return "(hidden: the text could not be checked for personal data)";
        }
    }

    /// <summary>The same for a long text, line by line: one that can't be checked does not hide the others.</summary>
    public static string CleanLines(string text) => string.Join('\n', text.Split('\n').Select(l => Clean(l)));

    /// <summary>The Windows user name as a folder anywhere else ("D:\Name\Mods").</summary>
    private static string UserFolder(string text)
    {
        var name = Environment.UserName;
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3 || !text.Contains(name, StringComparison.OrdinalIgnoreCase))
            return text;
        return Regex.Replace(text, @"(?<=[\\/])" + Regex.Escape(name) + @"(?=[\\/])", User,
                             RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
    }
}

/// <summary>An exception as it may be logged: same type name, message and stack trace, without personal data.</summary>
public sealed class RedactedException : Exception
{
    private readonly string full;

    public RedactedException(Exception ex) : base(Redactor.Clean(ex.Message))
    {
        full = Redactor.Clean(ex.ToString());
        StackTrace = Redactor.Clean(ex.StackTrace);
        HResult = ex.HResult;
    }

    public override string? StackTrace { get; }

    public override string ToString() => full;
}
