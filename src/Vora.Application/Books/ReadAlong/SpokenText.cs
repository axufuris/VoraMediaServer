using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Vora.Application.Books.ReadAlong;

internal readonly record struct TextWord(string Key, int Start, int End);

internal static class SpokenText
{
    private static readonly FrozenDictionary<string, string> SameWord = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["mr"] = "mister", ["mrs"] = "missus", ["dr"] = "doctor", ["st"] = "saint", ["prof"] = "professor", ["capt"] = "captain",
        ["ok"] = "okay", ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6",
        ["seven"] = "7", ["eight"] = "8", ["nine"] = "9", ["ten"] = "10", ["eleven"] = "11", ["twelve"] = "12"
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static List<TextWord> Words(string text)
    {
        var words = new List<TextWord>();
        var key = new StringBuilder();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (IsWordByItself(character))
            {
                Finish(index);
                words.Add(new TextWord(character.ToString(), index, index + 1));
            }
            else if (char.IsLetterOrDigit(character) || char.IsSurrogate(character))
            {
                if (key.Length == 0) start = index;
                key.Append(Folded(character));
            }
            else if (!IsInsideWord(text, index, key.Length > 0))
            {
                Finish(index);
            }
        }
        Finish(text.Length);
        return words;

        void Finish(int end)
        {
            if (key.Length == 0) return;
            var word = key.ToString();
            words.Add(new TextWord(SameWord.GetValueOrDefault(word, word), start, end));
            key.Clear();
        }
    }

    public static bool IsWordByItself(char character) => character
        is >= '\u3040' and <= '\u30FF'
        or >= '\u3400' and <= '\u4DBF'
        or >= '\u4E00' and <= '\u9FFF'
        or >= '\uF900' and <= '\uFAFF'
        or >= '\u0E00' and <= '\u0E7F' and not ('\u0E31' or >= '\u0E34' and <= '\u0E3A' or >= '\u0E47' and <= '\u0E4E');

    private static bool IsInsideWord(string text, int index, bool hasStarted) =>
        hasStarted && (CharUnicodeInfo.GetUnicodeCategory(text[index]) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format
            || text[index] is '\'' or '’' && index + 1 < text.Length && char.IsLetter(text[index + 1]));

    private static string Folded(char character)
    {
        if (character < 128) return char.ToLowerInvariant(character).ToString();
        if (char.IsSurrogate(character)) return character.ToString();
        var plain = new StringBuilder();
        foreach (var part in character.ToString().Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(part));
        }
        return plain.Length == 0 ? character.ToString() : plain.ToString();
    }
}
