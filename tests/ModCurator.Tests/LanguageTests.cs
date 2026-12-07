using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>German, French and Japanese come from embedded tables keyed by the English text.</summary>
public static class LanguageTests
{
    public static void Run()
    {
        var before = Text.Language;
        try
        {
            Text.Language = UiLang.German;
            Check(Text.T("Settings", "Ajustes") == "Einstellungen", "German comes from its table");
            Text.Language = UiLang.French;
            Check(Text.TF("{0} mods", "{0} mods", 3) == "3 mods", "French templates are filled in");
            Text.Language = UiLang.Japanese;
            Check(Text.T("Close", "Cerrar") == "閉じる", "Japanese comes from its table");
            Check(Text.T("A text nobody translated", "Un texto sin traducir") == "A text nobody translated", "a missing text shows in English");
            Text.Language = UiLang.Spanish;
            Check(Text.T("Close", "Cerrar") == "Cerrar", "Spanish stays the one written in the code");
            Check(Text.FromCode("de-DE") == UiLang.German && Text.FromCode("xx") == UiLang.English, "language codes");
        }
        finally
        {
            Text.Language = before;
        }
    }
}
