namespace ModCurator;

/// <summary>
/// Interface text in English and Spanish. Each string is written in both languages where it is used, so a
/// translation can never go missing or drift from its English source.
/// </summary>
internal static class Text
{
    public static bool Spanish { get; set; } = true;

    public static string T(string en, string es) => Spanish ? es : en;

    public static string TF(string en, string es, params object?[] args) => string.Format(Spanish ? es : en, args);
}
