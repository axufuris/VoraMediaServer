using System.Text;

namespace Vora.Application.Voices;

internal static class LetterSounds
{
    private static readonly (string Letters, string Sounds)[] Rules =
    [
        ("tion", "ʃən"), ("ough", "O"), ("augh", "ɔ"), ("eigh", "A"), ("igh", "I"), ("tch", "ʧ"), ("dge", "ʤ"), ("sch", "sk"),
        ("ch", "ʧ"), ("sh", "ʃ"), ("th", "θ"), ("ph", "f"), ("wh", "w"), ("ck", "k"), ("ng", "ŋ"), ("qu", "kw"), ("gh", "ɡ"), ("kn", "n"), ("wr", "ɹ"),
        ("ee", "i"), ("ea", "i"), ("oo", "u"), ("ou", "W"), ("ow", "W"), ("oi", "Y"), ("oy", "Y"), ("ai", "A"), ("ay", "A"), ("au", "ɔ"), ("aw", "ɔ"),
        ("ie", "i"), ("ei", "A"), ("ey", "i"), ("ar", "ɑɹ"), ("or", "ɔɹ"), ("er", "əɹ"), ("ir", "ɜɹ"), ("ur", "ɜɹ"),
        ("ce", "s"), ("ci", "sɪ"), ("ge", "ʤ"),
        ("a", "æ"), ("b", "b"), ("c", "k"), ("d", "d"), ("e", "ɛ"), ("f", "f"), ("g", "ɡ"), ("h", "h"), ("i", "ɪ"), ("j", "ʤ"), ("k", "k"), ("l", "l"), ("m", "m"),
        ("n", "n"), ("o", "ɑ"), ("p", "p"), ("q", "k"), ("r", "ɹ"), ("s", "s"), ("t", "t"), ("u", "ʌ"), ("v", "v"), ("w", "w"), ("x", "ks"), ("y", "i"), ("z", "z")
    ];

    public static string SoundOut(string word)
    {
        var left = word.ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetter).Aggregate(new StringBuilder(), (text, letter) => text.Append(letter)).ToString();
        if (left.Length > 3 && left[^1] == 'e' && !"aeiou".Contains(left[^2])) left = left[..^1];
        var sounds = new StringBuilder();
        while (left.Length > 0)
        {
            var (letters, sound) = Rules.First(rule => left.StartsWith(rule.Letters, StringComparison.Ordinal));
            sounds.Append(sound);
            left = left[letters.Length..];
            if (letters.Length == 1) left = left.TrimStart(letters[0]);
        }
        return EnglishWords.Stressed(sounds.ToString());
    }
}
