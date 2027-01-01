using System.Collections.Frozen;
using System.Text.Json;

namespace Vora.Application.Voices;

internal enum WordRole
{
    Any,
    Noun,
    Verb,
    Past,
    Last
}

internal sealed class EnglishWords
{
    private const string Vowels = "AIOQWYaiuæɑɒɔəɛɜɪʊʌᵻ";
    private const string TapVowels = "AIOWYiuæɑəɛɪɹʊʌ";
    private const char Strong = 'ˈ';
    private const char Weak = 'ˌ';

    private static readonly FrozenDictionary<string, string> LetterNames = new Dictionary<string, string>
    {
        ["a"] = "ˈA", ["b"] = "bˈi", ["c"] = "sˈi", ["d"] = "dˈi", ["e"] = "ˈi", ["f"] = "ˈɛf", ["g"] = "ʤˈi", ["h"] = "ˈAʧ", ["i"] = "ˈI", ["j"] = "ʤˈA",
        ["k"] = "kˈA", ["l"] = "ˈɛl", ["m"] = "ˈɛm", ["n"] = "ˈɛn", ["o"] = "ˈO", ["p"] = "pˈi", ["q"] = "kjˈu", ["r"] = "ˈɑɹ", ["s"] = "ˈɛs", ["t"] = "tˈi",
        ["u"] = "jˈu", ["v"] = "vˈi", ["w"] = "dˈʌbᵊlju", ["x"] = "ˈɛks", ["y"] = "wˈI", ["z"] = "zˈi"
    }.ToFrozenDictionary();

    private readonly bool _isBritish;
    private readonly Dictionary<string, string> _plain = new(200_000);
    private readonly Dictionary<string, Dictionary<string, string?>> _byRole = [];

    public EnglishWords(bool isBritish, params IEnumerable<Stream> dictionaries)
    {
        _isBritish = isBritish;
        foreach (var stream in dictionaries) Add(stream);
    }

    public string? Find(string word, WordRole role)
    {
        if (Known(word, role) is { } sounds) return sounds;
        return WithEnding(word, role);
    }

    public string Spelled(string word)
    {
        var letters = word.Where(char.IsAsciiLetter).Select(letter => NameOf(char.ToLowerInvariant(letter))).ToList();
        if (letters.Count == 0) return "";
        var joined = string.Concat(letters).Replace(Strong, Weak);
        var last = joined.LastIndexOf(Weak);
        return last < 0 ? joined : $"{joined[..last]}{Strong}{joined[(last + 1)..]}";
    }

    public static string Stressed(string sounds)
    {
        if (sounds.Contains(Strong)) return sounds;
        if (sounds.Contains(Weak)) return sounds.Replace(Weak, Strong);
        var vowel = sounds.IndexOfAny([.. Vowels]);
        return vowel < 0 ? sounds : sounds.Insert(vowel, Strong.ToString());
    }

    public static string Unstressed(string sounds) => sounds.Replace(Weak.ToString(), "", StringComparison.Ordinal).Replace(Strong, Weak);

    public static bool StartsWithVowel(string sounds) => sounds.FirstOrDefault(c => c is not (Strong or Weak)) is var first && Vowels.Contains(first);

    private string NameOf(char letter) => letter switch
    {
        'z' when _isBritish => "zˈɛd",
        'o' when _isBritish => "ˈQ",
        'r' when _isBritish => "ˈɑː",
        'w' when _isBritish => "dˈʌbᵊljuː",
        _ when _isBritish => LetterNames[letter.ToString()].Replace("i", "iː", StringComparison.Ordinal).Replace("u", "uː", StringComparison.Ordinal),
        _ => LetterNames[letter.ToString()]
    };

    private string? Known(string word, WordRole role)
    {
        if (_byRole.TryGetValue(word, out var byRole))
        {
            string[] wanted = role switch
            {
                WordRole.Last => ["None"],
                WordRole.Noun => ["NOUN"],
                WordRole.Verb => ["VERB"],
                WordRole.Past => ["VBN", "VBD", "ADJ"],
                _ => []
            };
            return wanted.Select(name => byRole.GetValueOrDefault(name)).FirstOrDefault(sounds => sounds != null) ?? byRole.GetValueOrDefault("DEFAULT");
        }
        return _plain.GetValueOrDefault(word);
    }

    private string? WithEnding(string word, WordRole role)
    {
        if (word.EndsWith("s'", StringComparison.Ordinal)) return Find(word[..^1], role);
        if (word.EndsWith("'s", StringComparison.Ordinal)) return Plural(Find(word[..^2], role));
        if (word.EndsWith("in'", StringComparison.Ordinal)) return Find(word[..^1] + "g", role) is { } full && full.EndsWith("ɪŋ", StringComparison.Ordinal) ? full[..^1] + "n" : null;
        if (word.EndsWith('\'') && word.Length > 1) return Find(word[..^1], role);
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) && Known(word[..^3] + "y", role) is { } y) return Plural(y);
        if (word.Length > 2 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal))
        {
            if (Known(word[..^1], role) is { } one) return Plural(one);
            if (word.Length > 4 && word.EndsWith("es", StringComparison.Ordinal) && Known(word[..^2], role) is { } e) return Plural(e);
        }
        if (word.Length > 4 && word.EndsWith("ied", StringComparison.Ordinal) && Known(word[..^3] + "y", role) is { } tried) return PastOf(tried);
        if (word.Length > 3 && word.EndsWith("ed", StringComparison.Ordinal) && Stem(word[..^2], role) is { } done) return PastOf(done);
        if (word.Length > 4 && word.EndsWith("ing", StringComparison.Ordinal) && Stem(word[..^3], role) is { } doing) return Going(doing);
        return null;
    }

    private string? Stem(string stem, WordRole role) =>
        Known(stem + "e", role) ?? Known(stem, role) ?? (stem.Length > 2 && stem[^1] == stem[^2] ? Known(stem[..^1], role) : null);

    private string? Plural(string? stem) => stem is not { Length: > 0 } ? null : stem[^1] switch
    {
        'p' or 't' or 'k' or 'f' or 'θ' => stem + "s",
        's' or 'z' or 'ʃ' or 'ʒ' or 'ʧ' or 'ʤ' => stem + Light + "z",
        _ => stem + "z"
    };

    private string PastOf(string stem) => stem[^1] switch
    {
        'p' or 'k' or 'f' or 'θ' or 'ʃ' or 's' or 'ʧ' => stem + "t",
        'd' => stem + Light + "d",
        't' when !_isBritish && stem.Length > 1 && TapVowels.Contains(stem[^2]) => stem[..^1] + "ɾᵻd",
        't' => stem + Light + "d",
        _ => stem + "d"
    };

    private string Going(string stem) => !_isBritish && stem.Length > 1 && stem[^1] == 't' && TapVowels.Contains(stem[^2]) ? stem[..^1] + "ɾɪŋ" : stem + "ɪŋ";

    private char Light => _isBritish ? 'ɪ' : 'ᵻ';

    private void Add(Stream stream)
    {
        using var file = JsonDocument.Parse(stream);
        var names = new Dictionary<string, string>();
        foreach (var entry in file.RootElement.EnumerateObject())
        {
            var isLower = entry.Name.Equals(entry.Name.ToLowerInvariant(), StringComparison.Ordinal);
            Keep(entry.Name, entry.Value);
            if (!isLower && entry.Name.Length > 1 && entry.Name[1..].Equals(entry.Name[1..].ToLowerInvariant(), StringComparison.Ordinal)) names.TryAdd(entry.Name.ToLowerInvariant(), entry.Name);
        }
        foreach (var (lower, name) in names)
        {
            if (_plain.ContainsKey(lower) || _byRole.ContainsKey(lower)) continue;
            if (_plain.TryGetValue(name, out var sounds)) _plain[lower] = sounds;
            else if (_byRole.TryGetValue(name, out var roles)) _byRole[lower] = roles;
        }
    }

    private void Keep(string word, JsonElement value)
    {
        if (_plain.ContainsKey(word) || _byRole.ContainsKey(word)) return;
        if (value.ValueKind == JsonValueKind.String) _plain[word] = value.GetString() ?? "";
        else if (value.ValueKind == JsonValueKind.Object) _byRole[word] = value.EnumerateObject().ToDictionary(role => role.Name, role => role.Value.GetString());
    }
}
