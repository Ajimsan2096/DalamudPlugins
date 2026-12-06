using System.Text.RegularExpressions;

namespace ModCurator.Analysis;

/// <summary>Builds the clean name suggested for a mod: no file extension, version, "copy" or extra spaces.</summary>
public static partial class Names
{
    [GeneratedRegex(@"\.(pmp|ttmp2?|zip|rar|7z)$", RegexOptions.IgnoreCase)]
    private static partial Regex Extension();

    // A version token: v2, V1_0_1, v2.4, 3.8.2, 1_0_3. A bare whole number ("[178] Buckler", "No.2") is not a version.
    [GeneratedRegex(@"(?<=^|[\s\-_\(\[])(v\d+([._]\d+){0,3}|\d+(\.\d+){1,3}|\d+(_\d+){1,3})(?=$|[\s\-_\)\]])", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    [GeneratedRegex(@"(\s-\s?(copy|copia)|\((copy|copia|\d)\))\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Copy();

    [GeneratedRegex(@"\(\s*\)|\[\s*\]")]
    private static partial Regex EmptyBrackets();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>The cleaned name, or null when there is nothing to clean or nothing would be left.</summary>
    public static string? Clean(string name)
    {
        var n = name.Trim();
        n = Extension().Replace(n, "").Trim();
        n = Copy().Replace(n, "").Trim();
        n = Version().Replace(n, "");
        n = EmptyBrackets().Replace(n, "");
        n = Spaces().Replace(n, " ").Trim().Trim('-', '_', '.', ',', '–').Trim();
        if (n.Length == 0 || n == name)
            return null;
        return n;
    }
}
