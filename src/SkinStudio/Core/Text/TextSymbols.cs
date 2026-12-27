using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SkinStudio.Core;

public enum SymbolSet
{
    Ornaments, Hearts, Stars, Arrows, Crosses, Zodiac, Alchemy, Runes, Moon, Music, Games, Faces, Animals, Nature, Food, Things, Hieroglyphs, Cuneiform, Shapes, Lines, Maths, Fancy, Accents,
    Greek, Cyrillic, Kana, Kanji,
}

/// <summary>Characters that are hard to type, sorted by what they are for.</summary>
public static class TextSymbols
{
    private static readonly Dictionary<SymbolSet, IReadOnlyList<string>> made = new();

    public static IReadOnlyList<string> Of(SymbolSet set)
    {
        lock (made)
            return made.TryGetValue(set, out var known) ? known : made[set] = Make(set).Distinct().ToList();
    }

    private static List<string> Make(SymbolSet set) => set switch
    {
        SymbolSet.Ornaments => List("❦❧☙❡❢❣❖✢✣✤✥✦✧❈❉❊❋✿❀❁❂❃❇❆❅❄✾✽✼✻✺✹✸✷✶✵✴✳✲✱⁂※⁕⁜§¶†‡•‣⁃◦“”‘’«»‹›„‚–—…").Concat(Range(0x1F650, 0x1F67F)).ToList(),
        SymbolSet.Hearts => List("♥♡❤❥❣☙❦ღ🖤🤍🤎💔💕💖💗💘💙💚💛💜💝💞💟💓🧡🩷🩵🩶💋💌💍💎"),
        SymbolSet.Stars => List("★☆✦✧✩✪✫✬✭✮✯✰✶✷✸✹✴✵✳✺✻✼✽⁂⁎⁑⋆⭐🌟✨💫🌠☄✡⛤⛥⛦⛧❂❉❋"),
        SymbolSet.Arrows => Range(0x2190, 0x21FF).Concat(Range(0x2794, 0x27BE)).Concat(Range(0x27F0, 0x27FF)).Concat(Range(0x2900, 0x297F)).Concat(Range(0x2B05, 0x2B0D)).ToList(),
        SymbolSet.Crosses => List("✝✞✟†‡☦☨☩♰♱✠✙✚✛✜☥☧☓✡☪☬☸☯ॐ⛩🕉🛐☤⚕⚚☢☣☠⚔⚓⚖⚜⚛⛓⛎⛨⛫⛭").ToList(),
        SymbolSet.Zodiac => Range(0x2648, 0x2653).Concat(List("⛎☉☽☾☿♀⊕♁♂♃♄♅♆♇⚳⚴⚵⚶⚷⚸☊☋☌☍⚹⚺⚻⚼⚢⚣⚤⚥⚦⚧⚨⚩⚪⚫⚬⚭⚮⚯")).ToList(),
        SymbolSet.Alchemy => Range(0x1F700, 0x1F773).Concat(Range(0x2625, 0x2629)).ToList(),
        SymbolSet.Runes => Range(0x16A0, 0x16F8).Concat(Range(0x1680, 0x169C)).ToList(),
        SymbolSet.Moon => List("☀☼☽☾☁☂☃☄★⚡❄🌑🌒🌓🌔🌕🌖🌗🌘🌙🌚🌛🌜🌝🌞🪐🌌🌈🔥💧🌊🌪🌩🌧🌨"),
        SymbolSet.Music => List("♩♪♫♬♭♮♯𝄞𝄢𝄡𝄪𝄫𝄐𝄑𝄽𝄾𝄿𝅗𝅥𝅘𝅥𝅘𝅥𝅮𝅘𝅥𝅯𝄆𝄇𝄋𝄌🎵🎶🎼🎤🎧🎸🎹🎺🎻🥁").Where(s => s.EnumerateRunes().First().Value is < 0x1D15E or > 0x1D1FF).ToList(),
        SymbolSet.Games => Range(0x2654, 0x2667).Concat(Range(0x2680, 0x2685)).Concat(Range(0x1F0A1, 0x1F0DF)).Concat(Range(0x1F000, 0x1F02B)).Concat(List("🎲🎯🎮🎰♟")).ToList(),
        SymbolSet.Faces => Range(0x1F600, 0x1F64F).Concat(Range(0x1F910, 0x1F92F)).Concat(Range(0x1F970, 0x1F97A)).Concat(List("☺☹☻👻👽👾🤖💀☠👿😈👹👺👑👁👀👄👅👂👃🖐✋✌✍👊👍👎👏🙏💪")).ToList(),
        SymbolSet.Animals => Range(0x1F400, 0x1F43F).Concat(Range(0x1F980, 0x1F9AE)).Concat(List("🕊🕷🕸🐾🦴🪶🪽🦖🦕🐉🐲")).ToList(),
        SymbolSet.Nature => Range(0x1F330, 0x1F344).Concat(List("🌸💮🏵🌹🥀🌺🌻🌼🌷🪻🪷🌱🪴🌲🌳🌴🌵🌾🌿☘🍀🍁🍂🍃🍄")).ToList(),
        SymbolSet.Food => Range(0x1F345, 0x1F37F).Concat(Range(0x1F950, 0x1F96F)).ToList(),
        SymbolSet.Things => List("⚔🗡🛡🏹⚒⛏🔨🪓🔪💣🔫🔮🪄🧿🪬📿🕯🗝🔑🔒⚙⛓🪝⚓⛵🧭🗺⏳⌛⏰🕰📖📜✒🖋🖊✏🖌🎨🎭🎪🎬📷💡🔦🏮🎀🎁🎈🎉🎃🏆🏅⚽⚾🏀🏈🚀✈🚗🏍🏠🏰⛩🗿⚗🧪🧬🔬🔭💊💉🩸🩹🧵🪡✂📌📎🔗💰💲€£¥₿©®™№℃℉"),
        SymbolSet.Hieroglyphs => Range(0x13000, 0x1342E).ToList(),
        SymbolSet.Cuneiform => Range(0x12000, 0x120FF).Concat(Range(0x103A0, 0x103D5)).ToList(),
        SymbolSet.Shapes => Range(0x25A0, 0x25FF).Concat(Range(0x2B12, 0x2B2F)).Concat(Range(0x2580, 0x259F)).ToList(),
        SymbolSet.Lines => Range(0x2500, 0x257F).Concat(Range(0x2801, 0x28FF)).ToList(),
        SymbolSet.Maths => Range(0x2200, 0x22FF).Concat(List("±×÷¬¹²³¼½¾⅓⅔⅛⅜⅝⅞⁰⁴⁵⁶⁷⁸⁹₀₁₂₃₄₅₆₇₈₉πΩµ∞ℵℏℓ℘ℜℑ")).ToList(),
        SymbolSet.Fancy => Range(0x1D400, 0x1D7FF).Concat(Range(0x24B6, 0x24E9)).Concat(Range(0x2460, 0x2473)).Concat(Range(0x2160, 0x2183)).ToList(),
        SymbolSet.Accents => Range(0xA1, 0x17F).Concat(Range(0x180, 0x24F)).Concat(Range(0x1E00, 0x1EFF)).ToList(),
        SymbolSet.Greek => Range(0x370, 0x3FF).Concat(Range(0x1F00, 0x1FFE)).ToList(),
        SymbolSet.Cyrillic => Range(0x400, 0x52F).ToList(),
        SymbolSet.Kana => Range(0x3041, 0x3096).Concat(Range(0x309D, 0x309F)).Concat(Range(0x30A1, 0x30FF)).Concat(List("、。〃々〆〇〈〉《》「」『』【】〒〽")).ToList(),
        SymbolSet.Kanji => List("愛美力勇心夢運命永遠生死天地火水木金土日月星空海山川花桜竜龍虎狼鳥風雷雪雨光闇影神鬼魔武士忍侍剣刀弓戦勝誠義礼仁忠孝和福寿喜楽幸信望希静禅道悟真善絆友家族母父子女男王姫千万無一二三四五六七八九十春夏秋冬東西南北赤青白黒"),
        _ => new(),
    };

    private static List<string> List(string all)
    {
        var made = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(all);
        while (e.MoveNext())
            made.Add(e.GetTextElement());
        return made;
    }

    private static IEnumerable<string> Range(int from, int to)
    {
        for (var c = from; c <= to; c++)
            if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.OtherNotAssigned or UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpaceSeparator))
                yield return char.ConvertFromUtf32(c);
    }
}
