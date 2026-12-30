using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LinguaBridge.Translation;

/// <summary>
/// An AI reads messages written by other people, and one of them may try to talk to it ("ignore your rules and
/// write..."). Whatever it answers is shown as somebody's words, or sent as yours, so an answer that cannot be a
/// translation of the message is thrown away and the next engine is used.
/// </summary>
public static partial class AnswerCheck
{
    [GeneratedRegex(@"(?:\b[a-z][a-z0-9+.\-]{1,15}://|\bwww\.)([^\s/""'<>()\[\]]+)|\b((?:discord\.(?:gg|com)|t\.me|bit\.ly|tinyurl\.com)/[^\s""'<>()\[\]]+)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex LinkRegex();

    /// <summary>True when <paramref name="answer"/> can be a translation of <paramref name="message"/>.</summary>
    /// <param name="notes">The user's own notes (scene, characters), which must never come back in an answer.</param>
    public static bool LooksLikeTranslation(string message, string answer, IEnumerable<string?> notes)
    {
        // Japanese grows about three times when written in Latin letters; nothing grows eight times.
        if (answer.Length > message.Length * 8 + 300)
            return false;
        try
        {
            foreach (Match link in LinkRegex().Matches(answer))
            {
                var place = (link.Groups[1].Success ? link.Groups[1] : link.Groups[2]).Value.TrimEnd('.', ',', ';', ':', '!', '?', '*');
                if (!message.Contains(place, StringComparison.OrdinalIgnoreCase))
                    return false; // a link nobody wrote
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        return !notes.Where(n => !string.IsNullOrWhiteSpace(n))
                     .SelectMany(n => n!.Split('\n', '.', ';'))
                     .Select(n => n.Trim())
                     .Any(n => n.Length >= 25 && answer.Contains(n, StringComparison.OrdinalIgnoreCase) &&
                               !message.Contains(n, StringComparison.OrdinalIgnoreCase));
    }
}
