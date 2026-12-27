using System.Collections.Generic;
using System.Text;

namespace SkinStudio.Core;

/// <summary>
/// ImGui's text fields keep each character in 16 bits, and lose the ones past them: emojis, old scripts, rare Chinese. While they are
/// in a field, each of those is a character of the range that Unicode leaves for own use.
/// </summary>
public static class TextBox
{
    private const char First = '\uEC00', Last = '\uEFFF';

    private static readonly Dictionary<Rune, char> In = new();
    private static readonly Dictionary<char, Rune> Out = new();

    public static string ToField(string text)
    {
        var made = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
        {
            if (r.IsBmp)
            {
                made.Append((char)r.Value);
                continue;
            }
            if (!In.TryGetValue(r, out var c))
            {
                if (First + In.Count > Last)
                {
                    made.Append('?');
                    continue;
                }
                c = (char)(First + In.Count);
                In[r] = c;
                Out[c] = r;
            }
            made.Append(c);
        }
        return made.ToString();
    }

    public static string FromField(string text)
    {
        var made = new StringBuilder(text.Length);
        foreach (var c in text)
            if (Out.TryGetValue(c, out var r))
                made.Append(r.ToString());
            else
                made.Append(c);
        return made.ToString();
    }
}
