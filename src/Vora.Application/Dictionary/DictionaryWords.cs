using System.Globalization;
using System.Text;
using Vora.Plugins;

namespace Vora.Application.Dictionary;

public static class DictionaryWords
{
    public const int MostCharacters = 60;
    public const int MostWords = 4;
    private const char SoftHyphen = '\u00AD';

    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MostCharacters * 2) return null;
        var plain = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormC))
        {
            if (letter == SoftHyphen) continue;
            plain.Append(letter is '’' or 'ʼ' ? '\'' : char.IsControl(letter) ? ' ' : letter);
        }

        var words = plain.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > MostWords) return null;
        var joined = string.Join(' ', words);
        var from = 0;
        var to = joined.Length;
        while (from < to && !Belongs(joined, from)) from++;
        while (to > from && !Belongs(joined, to - 1)) to--;
        var word = joined[from..to];
        return word.Length is > 0 and <= MostCharacters && word.Any(char.IsLetterOrDigit) ? word : null;
    }

    public static string LanguageCode(string? language)
    {
        var first = language?.Split('-', '_')[0].Trim().ToLowerInvariant();
        return first switch
        {
            { Length: 2 } => first,
            { Length: 3 } => MetadataLanguageCodes.ToIso6391(MetadataLanguageCodes.Normalize(first)),
            _ => "en",
        };
    }

    private static bool Belongs(string text, int index) =>
        char.IsLetterOrDigit(text[index]) || char.IsSurrogate(text[index]) || char.GetUnicodeCategory(text[index]) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
}
