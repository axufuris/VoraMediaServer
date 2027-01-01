using System.Text.RegularExpressions;

namespace Vora.Application.Voices;

public static partial class EspeakSounds
{
    private static readonly (string From, string To)[] Shared =
    [
        ("^ɹ", "ɹ"), ("^r", "r"), ("ʔˌn\u0329", "ʔn"), ("ʔn\u0329", "ʔn"), ("a^ɪ", "I"), ("a^ʊ", "W"), ("d^ʒ", "ʤ"), ("e^ɪ", "A"), ("t^ʃ", "ʧ"), ("ɔ^ɪ", "Y"), ("ə^l", "ᵊl"),
        ("ʲo", "jo"), ("ʲə", "jə"), ("ʲ", ""), ("ɚ", "əɹ"), ("r", "ɹ"), ("x", "k"), ("ç", "k"), ("ɐ", "ə"), ("ɬ", "l"), ("\u0303", "")
    ];
    private static readonly (string From, string To)[] British = [("e^ə", "ɛː"), ("iə", "ɪə"), ("ə^ʊ", "Q")];
    private static readonly (string From, string To)[] American = [("o^ʊ", "O"), ("ɜːɹ", "ɜɹ"), ("ɜː", "ɜɹ"), ("ɪə", "iə"), ("ː", "")];

    public static string ToVoice(string said, bool isBritish)
    {
        var sounds = Shared.Aggregate(said.Trim().Replace('\u0361', '^').Replace('g', 'ɡ'), (text, pair) => text.Replace(pair.From, pair.To, StringComparison.Ordinal));
        sounds = LoneConsonant().Replace(sounds, "ᵊ$1").Replace("\u0329", "", StringComparison.Ordinal);
        sounds = (isBritish ? British : American).Aggregate(sounds, (text, pair) => text.Replace(pair.From, pair.To, StringComparison.Ordinal));
        sounds = EBeforeTie().Replace(sounds, "A");
        return sounds.Replace('o', 'ɔ').Replace('ɾ', 'T').Replace('ʔ', 't').Replace("^", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);
    }

    [GeneratedRegex("(\\S)\u0329")]
    private static partial Regex LoneConsonant();

    [GeneratedRegex("e(?!\\^)")]
    private static partial Regex EBeforeTie();
}
