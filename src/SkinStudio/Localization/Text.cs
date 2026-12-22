using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;

namespace SkinStudio;

public enum UiLang
{
    English,
    Spanish,
    German,
    French,
    Japanese,
}

internal static class Text
{
    public static UiLang Language { get; set; } = UiLang.English;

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
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"SkinStudio.Localization.{code}.json");
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                if (JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd()) is { } d)
                    return d;
            }
        }
        catch (Exception)
        {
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
            return string.Format(en, args);
        }
    }
}
