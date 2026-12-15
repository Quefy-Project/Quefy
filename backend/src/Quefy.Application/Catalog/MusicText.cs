using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Quefy.Application.Catalog;

/// <summary>Writing system of a song's title and artist (what the DJ can tell without knowing the song).</summary>
public enum MusicScript
{
    Latin,
    Cyrillic,
    Greek,
    Arabic,
    Hebrew,
    Japanese,
    Korean,
    Chinese,
    Indic,
    Thai,
    Other,
}

/// <summary>
/// Text heuristics for song metadata: a language guess from the letters used (crowd language mix for the DJ), the
/// script of a language name the LLM gives back, and a transliteration-aware fuzzy key, so "Max Korzh – Motylek"
/// still matches the catalog's "Макс Корж – Мотылёк".
/// </summary>
public static partial class MusicText
{
    /// <summary>
    /// Script of the letters in title and artist. The title counts triple: it is in the song's language, while artist
    /// names are often transliterated ("YOASOBI", "Oxxxymiron"). Han characters next to kana are Japanese, next to hangul Korean.
    /// </summary>
    public static MusicScript ScriptOf(string title, string artist)
    {
        var counts = new Dictionary<MusicScript, int>();
        Count(title, 3);
        Count(artist, 1);
        if (counts.Remove(MusicScript.Chinese, out var han))
        {
            var host = counts.ContainsKey(MusicScript.Japanese) ? MusicScript.Japanese : counts.ContainsKey(MusicScript.Korean) ? MusicScript.Korean : MusicScript.Chinese;
            counts[host] = counts.GetValueOrDefault(host) + han;
        }

        return counts.Count == 0 ? MusicScript.Other : counts.MaxBy(c => c.Value).Key;

        void Count(string text, int weight)
        {
            foreach (var c in text)
            {
                if (Classify(c) is { } script)
                {
                    counts[script] = counts.GetValueOrDefault(script) + weight;
                }
            }
        }
    }

    /// <summary>
    /// Best-effort language label (English names, for the LLM prompt): Ukrainian and Russian are told apart by their
    /// unique letters; Latin-script titles without telltale letters are "English/Latin-script".
    /// </summary>
    public static string LanguageOf(string title, string artist)
    {
        var script = ScriptOf(title, artist);
        var text = $"{title} {artist}".ToLowerInvariant();
        return script switch
        {
            MusicScript.Cyrillic when text.IndexOfAny(['і', 'ї', 'є', 'ґ']) >= 0 => "Ukrainian",
            MusicScript.Cyrillic when text.IndexOfAny(['ы', 'э', 'ъ', 'ё']) >= 0 => "Russian",
            MusicScript.Cyrillic => "Russian/Ukrainian",
            MusicScript.Latin when text.IndexOfAny(['ñ', '¿', '¡']) >= 0 => "Spanish",
            MusicScript.Latin when text.IndexOfAny(['ã', 'õ']) >= 0 => "Portuguese",
            MusicScript.Latin when text.IndexOfAny(['ğ', 'ı', 'ş']) >= 0 => "Turkish",
            MusicScript.Latin when text.IndexOfAny(['ą', 'ę', 'ł', 'ś', 'ź', 'ż']) >= 0 => "Polish",
            MusicScript.Latin when text.IndexOfAny(['ř', 'ě', 'ů']) >= 0 => "Czech",
            MusicScript.Latin when text.IndexOfAny(['ß', 'ä']) >= 0 => "German",
            MusicScript.Latin when text.IndexOfAny(['œ', 'ç', 'è', 'ê']) >= 0 => "French",
            MusicScript.Latin => "English/Latin-script",
            MusicScript.Japanese => "Japanese",
            MusicScript.Korean => "Korean",
            MusicScript.Chinese => "Chinese",
            MusicScript.Greek => "Greek",
            MusicScript.Arabic => "Arabic",
            MusicScript.Hebrew => "Hebrew",
            MusicScript.Indic => "Hindi/Indic",
            MusicScript.Thai => "Thai",
            _ => "Other",
        };
    }

    /// <summary>The script a language (as named by the LLM, e.g. "Russian", "es", "K-pop Korean") is written in; null if unknown.</summary>
    public static MusicScript? ScriptOfLanguage(string? language)
    {
        var l = (language ?? "").Trim().ToLowerInvariant();
        if (l.Length == 0 || l.Contains("instrumental"))
        {
            return null;
        }

        if (l is "ru" or "uk" or "be" or "bg" or "sr" or "kk" or "mk"
            || CyrillicLanguages.Any(l.Contains))
        {
            return MusicScript.Cyrillic;
        }

        if (l is "ja" || l.Contains("japan"))
        {
            return MusicScript.Japanese;
        }

        if (l is "ko" || l.Contains("korea"))
        {
            return MusicScript.Korean;
        }

        if (l is "zh" || l.Contains("chinese") || l.Contains("mandarin") || l.Contains("cantonese"))
        {
            return MusicScript.Chinese;
        }

        if (l is "el" || l.Contains("greek"))
        {
            return MusicScript.Greek;
        }

        if (l is "ar" || l.Contains("arab"))
        {
            return MusicScript.Arabic;
        }

        if (l is "he" || l.Contains("hebrew"))
        {
            return MusicScript.Hebrew;
        }

        if (l is "hi" || l.Contains("hindi") || l.Contains("punjabi") || l.Contains("bengali") || l.Contains("tamil"))
        {
            return MusicScript.Indic;
        }

        return l.Contains("thai") ? MusicScript.Thai : MusicScript.Latin;
    }

    private static readonly string[] CyrillicLanguages = ["russian", "ukrainian", "belarusian", "bulgarian", "serbian", "kazakh", "macedonian", "русск", "украин", "україн"];

    /// <summary>
    /// Fuzzy comparison key: lower case, no brackets/punctuation/diacritics, Cyrillic transliterated, common spelling
    /// variants folded (x→ks, w→v, y/j→i, ph→f, kh→h, c→k) and doubled letters collapsed.
    /// </summary>
    public static string Fold(string value)
    {
        var simple = Simplify(value);
        var latin = new StringBuilder(simple.Length + 8);
        foreach (var c in simple)
        {
            latin.Append(Translit.TryGetValue(c, out var t) ? t : c.ToString());
        }

        var folded = Variants().Replace(latin.ToString(), m => m.Value switch
        {
            "kh" => "h",
            "ph" => "f",
            "ck" => "k",
            "x" => "ks",
            "w" => "v",
            "y" or "j" => "i",
            "c" => "k",
            _ => m.Value,
        });
        return Doubles().Replace(folded, "$1");
    }

    /// <summary>Lower case, bracketed parts and remaster/live suffixes removed, letters/digits/spaces only, diacritics stripped.</summary>
    public static string Simplify(string value)
    {
        var lower = Parenthetical().Replace(value.ToLowerInvariant(), " ");
        var builder = new StringBuilder(lower.Length);
        // NFD splits "ё" into "е" + a combining mark and "й" into "и" + a mark: keep those two letters whole.
        foreach (var c in lower.Replace('ё', 'е').Replace("й", "\u0001").Normalize(NormalizationForm.FormD))
        {
            if (c == '\u0001')
            {
                builder.Append('й');
            }
            else if (char.IsLetterOrDigit(c) || c == ' ')
            {
                builder.Append(c);
            }
            else if (c is '&' or '-' or '/' or ',')
            {
                builder.Append(' ');
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static MusicScript? Classify(char c)
    {
        if (!char.IsLetter(c))
        {
            return null;
        }

        return c switch
        {
            <= 'ɏ' => MusicScript.Latin,
            >= 'Ͱ' and <= 'Ͽ' => MusicScript.Greek,
            >= 'Ѐ' and <= 'ԯ' => MusicScript.Cyrillic,
            >= '֐' and <= '׿' => MusicScript.Hebrew,
            >= '؀' and <= 'ۿ' => MusicScript.Arabic,
            >= 'ऀ' and <= '෿' => MusicScript.Indic,
            >= '฀' and <= '๿' => MusicScript.Thai,
            >= 'Ḁ' and <= 'ỿ' => MusicScript.Latin,
            >= '぀' and <= 'ヿ' => MusicScript.Japanese,
            >= 'ᄀ' and <= 'ᇿ' or >= '가' and <= '힯' or >= '㄰' and <= '㆏' => MusicScript.Korean,
            >= '一' and <= '鿿' => MusicScript.Chinese,
            _ => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.OtherLetter ? MusicScript.Other : null,
        };
    }

    private static readonly Dictionary<char, string> Translit = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['ґ'] = "g", ['д'] = "d", ['е'] = "e", ['є'] = "ie", ['ж'] = "zh",
        ['з'] = "z", ['и'] = "i", ['і'] = "i", ['ї'] = "i", ['й'] = "i", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
        ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ў'] = "u", ['ф'] = "f", ['х'] = "h",
        ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh", ['ъ'] = "", ['ы'] = "i", ['ь'] = "", ['э'] = "e", ['ю'] = "iu",
        ['я'] = "ia",
    };

    [GeneratedRegex(@"\(.*?\)|\[.*?\]| - .*remaster.*| - live.*", RegexOptions.IgnoreCase)]
    private static partial Regex Parenthetical();

    [GeneratedRegex("kh|ph|ck|c(?!h)|x|w|y|j")]
    private static partial Regex Variants();

    [GeneratedRegex(@"([a-z])\1+")]
    private static partial Regex Doubles();
}
