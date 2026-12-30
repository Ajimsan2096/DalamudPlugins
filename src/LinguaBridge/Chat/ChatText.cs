using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using LinguaBridge.Translation;

namespace LinguaBridge.Chat;

/// <summary>
/// Prepares text for the game's chat. Everything that comes from a translation engine is somebody else's text: it
/// must never run a command, expand a game macro the user did not write, or carry characters the chat uses for its
/// own control codes.
/// </summary>
public static partial class ChatText
{
    public const int MaxBytes = 500;

    /// <summary>
    /// Text without control characters (the chat uses them for its own codes: links, colours...) nor invisible
    /// formatting ones (zero width, right-to-left override), which could hide a "/" or make text read backwards.
    /// Line breaks and tabs become spaces; with <paramref name="keepLines"/> line breaks stay (text for the clipboard).
    /// </summary>
    public static string StripControls(string text, bool keepLines = false)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                // Outside the basic plane: tag characters (U+E0001...) are invisible formatting too.
                if (CharUnicodeInfo.GetUnicodeCategory(text, i) != UnicodeCategory.Format)
                    sb.Append(c).Append(text[i + 1]);
                i++;
                continue;
            }
            switch (char.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Control:
                    if (c == '\n' && keepLines)
                        sb.Append(c);
                    else if (c is '\n' or '\t' or '\u0085' || (c == '\r' && !keepLines))
                        sb.Append(' ');
                    break;
                case UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator:
                    sb.Append(' ');
                    break;
                case UnicodeCategory.Format:
                    if (c == '\u200B')
                        sb.Append(' '); // zero width space: marks a word boundary
                    break;
                case UnicodeCategory.Surrogate:
                    break; // half a character
                default:
                    sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Replaces characters the game font (AXIS) cannot draw with close equivalents, so text shows
    /// correctly in the chat log. Accents like é è à ç ê are fine; œ, typographic quotes and
    /// French narrow spaces are not.
    /// </summary>
    public static string FoldForGame(string text)
    {
        // The game font has no Cyrillic: write Russian in Latin letters, the way Russian players type in game.
        text = Translit.ToLatin(StripControls(text));
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '\u00A0' or '\u202F' or '\u2009' or '\u2007': sb.Append(' '); break;
                case '\u2018' or '\u2019' or '\u02BC' or '\u2032': sb.Append('\''); break;
                case '\u201C' or '\u201D' or '\u201E' or '\u2033': sb.Append('"'); break;
                case '\u2013' or '\u2014' or '\u2212': sb.Append('-'); break;
                case '\u2026': sb.Append("..."); break;
                case '\u0153': sb.Append("oe"); break;
                case '\u0152': sb.Append("OE"); break;
                case '\u0133': sb.Append("ij"); break; // Dutch ĳ ligature
                case '\u0132': sb.Append("IJ"); break;
                case '\u2022': sb.Append('-'); break;
                case '\u20AC': sb.Append("EUR"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Characters the game may take as the start of a command.</summary>
    private static bool IsSlash(char c) => c is '/' or '\uFF0F';

    /// <summary>The text without a command at its start: "/logout", " / /logout", "\uFF0Flogout"...</summary>
    private static string WithoutCommand(string text)
    {
        var start = 0;
        while (start < text.Length && (IsSlash(text[start]) || char.IsWhiteSpace(text[start])))
            start++;
        return text[start..];
    }

    [GeneratedRegex(@"<([A-Za-z0-9][A-Za-z0-9\-]*(?:\.[0-9]+)?)>", RegexOptions.CultureInvariant)]
    private static partial Regex MacroRegex();

    /// <summary>
    /// Makes engine output safe for the game chat: one line, characters the game font can show, never starting with
    /// '/' (which would run a command). Game macros (&lt;pos&gt;, &lt;t&gt;, &lt;se.6&gt;...) only stay when
    /// <paramref name="original"/>, what the user wrote, has them too: an engine must not make you send your position.
    /// </summary>
    public static string Clean(string text, string original)
    {
        var own = MacroRegex().Matches(original).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = FoldForGame(text);
        // Until nothing changes: taking one macro apart must not put another together ("<<pos>pos>").
        for (var before = string.Empty; before != result;)
        {
            before = result;
            result = MacroRegex().Replace(result, m => own.Contains(m.Value) ? m.Value : m.Groups[1].Value);
        }
        return WithoutCommand(result).TrimEnd();
    }

    /// <summary>
    /// Last check before a line goes to the game: true when it is plain chat, or chat for the channel in
    /// <paramref name="prefix"/>. False when it would run any other command.
    /// </summary>
    public static bool IsPlainChat(string line, string prefix)
    {
        if (prefix.Length > 0)
        {
            if (!OutgoingCommand.IsChannelPrefix(prefix) || !line.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            line = line[prefix.Length..];
        }
        line = StripControls(line).TrimStart();
        return line.Length > 0 && !IsSlash(line[0]);
    }

    /// <summary>
    /// Splits <paramref name="body"/> into chat lines that fit in <see cref="MaxBytes"/> together with
    /// <paramref name="prefix"/> (e.g. "/p ") and an optional " (1/3)" marker. Prefers sentence ends,
    /// then spaces; never cuts inside a word unless a single word is longer than a line. No line starts with "/"
    /// after the prefix, so no part of a long text can run a command.
    /// </summary>
    public static List<string> Split(string prefix, string body, bool markers)
    {
        var budget = MaxBytes - Encoding.UTF8.GetByteCount(prefix) - (markers ? Encoding.UTF8.GetByteCount(" (10/10)") : 0);
        if (budget < 100)
            throw new ArgumentException("The name to send to is too long.");
        if (Encoding.UTF8.GetByteCount(prefix + body) <= MaxBytes)
            return new List<string> { prefix + WithoutCommand(body) };

        var parts = new List<string>();
        var rest = WithoutCommand(body.Trim());
        while (rest.Length > 0)
        {
            if (Encoding.UTF8.GetByteCount(rest) <= budget)
            {
                parts.Add(rest);
                break;
            }

            // Longest prefix that fits the byte budget.
            var fit = 0;
            var bytes = 0;
            while (fit < rest.Length)
            {
                var b = Encoding.UTF8.GetByteCount(rest.AsSpan(fit, char.IsHighSurrogate(rest[fit]) ? 2 : 1));
                if (bytes + b > budget)
                    break;
                bytes += b;
                fit += char.IsHighSurrogate(rest[fit]) ? 2 : 1;
            }

            int cut = LastBreak(rest, fit, ".!?\u2026\"*)") ?? LastBreak(rest, fit, ",;:") ?? rest.LastIndexOf(' ', Math.Max(0, fit - 1));
            if (cut <= 0 || cut < fit / 3)
                cut = fit;
            parts.Add(rest[..cut].TrimEnd());
            rest = WithoutCommand(rest[cut..]); // each part is a chat line of its own: none may start with "/"
        }

        if (!markers || parts.Count == 1)
            return parts.ConvertAll(p => prefix + p);
        return parts.Select((p, i) => $"{prefix}{p} ({i + 1}/{parts.Count})").ToList();
    }

    /// <summary>Index just after the last break character (followed by a space) before <paramref name="limit"/>.</summary>
    private static int? LastBreak(string text, int limit, string chars)
    {
        for (var i = Math.Min(limit, text.Length) - 1; i > 0; i--)
        {
            if (chars.IndexOf(text[i]) >= 0 && (i + 1 >= text.Length || text[i + 1] == ' '))
                return i + 1 <= limit ? i + 1 : null;
        }
        return null;
    }
}
