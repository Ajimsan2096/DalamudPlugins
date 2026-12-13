using System;

namespace SkinStudio;

/// <summary>
/// Interface text: every string is written in English and Spanish where it is used. The language follows the
/// setting (by default Dalamud's: Spanish when it is Spanish, English otherwise).
/// </summary>
internal static class Text
{
    public static bool Spanish { get; set; }

    public static string T(string en, string es) => Spanish ? es : en;

    public static string TF(string en, string es, params object[] args) => string.Format(T(en, es), args);
}
