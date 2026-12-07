using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;

namespace ModCurator;

/// <summary>Languages of the interface. Stored by code in the configuration ("en", "es", "de", "fr", "ja").</summary>
public enum UiLang
{
    English,
    Spanish,
    German,
    French,
    Japanese,
}

/// <summary>
/// Interface text. Each string is written in English and Spanish where it is used, so those two can never go missing
/// or drift. German, French and Japanese come from tables keyed by the English text (Localization/*.json, embedded);
/// a string missing from a table shows in English.
/// </summary>
internal static class Text
{
    public static UiLang Language { get; set; } = UiLang.Spanish;

    /// <summary>True when the interface is in Spanish.</summary>
    public static bool Spanish
    {
        get => Language == UiLang.Spanish;
        set => Language = value ? UiLang.Spanish : UiLang.English;
    }

    public static readonly (UiLang Lang, string Code, string Name)[] Languages =
    {
        (UiLang.English, "en", "English"),
        (UiLang.Spanish, "es", "Español"),
        (UiLang.German, "de", "Deutsch"),
        (UiLang.French, "fr", "Français"),
        (UiLang.Japanese, "ja", "日本語"),
    };

    public static string Code(UiLang lang) => Array.Find(Languages, l => l.Lang == lang).Code ?? "en";

    public static UiLang FromCode(string? code)
    {
        foreach (var l in Languages)
            if (code != null && code.StartsWith(l.Code, StringComparison.OrdinalIgnoreCase))
                return l.Lang;
        return UiLang.English;
    }

    private static readonly Dictionary<UiLang, Dictionary<string, string>> tables = new();

    private static string Lookup(string en)
    {
        if (!tables.TryGetValue(Language, out var table))
            tables[Language] = table = Load(Code(Language));
        return table.TryGetValue(en, out var t) && t.Length > 0 ? t : en;
    }

    private static Dictionary<string, string> Load(string code)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"ModCurator.Localization.{code}.json");
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                if (JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd()) is { } d)
                    return d;
            }
        }
        catch (Exception)
        {
            // A broken table just leaves the English text.
        }
        return new Dictionary<string, string>();
    }

    public static string T(string en, string es) => Language switch
    {
        UiLang.Spanish => es,
        UiLang.English => en,
        _ => Lookup(en),
    };

    public static string TF(string en, string es, params object?[] args)
    {
        var format = T(en, es);
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            // A translated template with a broken placeholder: fall back to the English one.
            return string.Format(en, args);
        }
    }
}
