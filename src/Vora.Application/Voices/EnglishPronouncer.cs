using System.Text;
using System.Text.RegularExpressions;

namespace Vora.Application.Voices;

internal sealed partial class EnglishPronouncer(EnglishWords words, IWordSounder? sounder, string language)
{
    private const int LongestInitials = 3;

    private static readonly HashSet<string> BeforeVerbs = ["to", "can", "will", "must", "should", "would", "could", "may", "might", "shall", "don't", "didn't", "doesn't", "won't", "can't", "couldn't", "let's", "i", "you", "we", "they", "please", "i'll", "you'll", "we'll", "they'll", "he'll", "she'll"];
    private static readonly HashSet<string> BeforeNouns = ["the", "a", "an", "this", "these", "those", "my", "your", "his", "her", "its", "our", "their", "no", "some", "any", "every", "each", "of", "another"];
    private static readonly HashSet<string> BeforePast = ["have", "has", "had", "was", "were", "been", "be", "is", "are", "i've", "you've", "we've", "they've", "having"];
    private static readonly HashSet<string> AfterVerbs = ["the", "a", "an", "my", "your", "his", "her", "its", "our", "their", "me", "him", "it", "them", "us", "this", "that"];

    private sealed class Piece(int start, int length, string word)
    {
        public int Start { get; } = start;
        public int Length { get; } = length;
        public string Word { get; } = word;
        public bool IsMark { get; init; }
        public bool IsShouted { get; init; }
        public bool JoinsPrevious { get; init; }
        public string? Sounds { get; set; }
    }

    public async Task<PronouncedText> PronounceAsync(string text, CancellationToken cancellationToken)
    {
        var pieces = Split(text);
        var unknown = new HashSet<string>();
        string? next = null;
        for (var at = pieces.Count - 1; at >= 0; at--)
        {
            var piece = pieces[at];
            if (piece.IsMark)
            {
                if (piece.Sounds is not ("“" or "”")) next = null;
                continue;
            }
            piece.Sounds = Spoken(pieces, at, next);
            if (piece.Sounds == null) unknown.Add(piece.Word);
            next = piece.Sounds ?? "k";
        }
        if (unknown.Count > 0)
        {
            var found = sounder == null ? null : await sounder.SoundOutAsync(unknown, language, cancellationToken);
            foreach (var piece in pieces.Where(piece => piece.Sounds == null)) piece.Sounds = found?.GetValueOrDefault(piece.Word) is { Length: > 0 } sounds ? sounds : LetterSounds.SoundOut(piece.Word);
        }
        return Joined(pieces);
    }

    private List<Piece> Split(string text)
    {
        var pieces = new List<Piece>();
        var isShouting = text.Count(char.IsLower) < text.Count(char.IsLetter) * 0.3;
        int end = 0, quotes = 0;
        foreach (Match match in Pieces().Matches(text))
        {
            var joins = match.Index == end || (match.Index == end + 1 && end > 0 && text[end] == '-');
            end = match.Index + match.Length;
            if (match.Groups["thought"].Success)
            {
                if (ThoughtMarks.Compared(text, match.Index, match.Length) is { } compared)
                {
                    pieces.AddRange(compared.Select(word => new Piece(match.Index, match.Length, word)));
                    end = 0;
                }
                else pieces.Add(new Piece(match.Index, match.Length, match.Value) { IsMark = true, Sounds = ThoughtMarks.AsQuote(match.Value) });
            }
            else if (match.Groups["mark"].Success)
            {
                if (match.Value == "\"") quotes++;
                var mark = match.Value switch { "\"" => quotes % 2 == 1 ? "“" : "”", "--" or "—" or "–" or "-" => "—", "..." or "…" => "…", ['!' or '?', ..] many => many.Contains('?') ? "?" : "!", ['.', ..] => ".", _ => match.Value };
                pieces.Add(new Piece(match.Index, match.Length, match.Value) { IsMark = true, Sounds = mark });
            }
            else if (match.Groups["number"].Success)
            {
                var said = NumberWords.Say(match.Value).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                pieces.AddRange(said.Select(word => new Piece(match.Index, match.Length, word)));
            }
            else
            {
                var word = match.Value.Replace('’', '\'').Replace('‘', '\'');
                if (word is "St." or "St") word = SaintAhead().IsMatch(text, end) ? "saint" : "street";
                var isUpper = word.Any(char.IsLetter) && !word.Any(char.IsLower);
                if (isUpper && word.Length > 1 && !isShouting && words.Find(word, WordRole.Any) is { } known)
                {
                    pieces.Add(new Piece(match.Index, match.Length, word) { Sounds = known, IsShouted = true });
                    continue;
                }
                pieces.Add(new Piece(match.Index, match.Length, isUpper && word.Contains('.') ? word : word.ToLowerInvariant())
                {
                    IsShouted = isUpper && word.Length > 1 && !isShouting,
                    JoinsPrevious = joins && pieces is [.., { IsMark: false }]
                });
                if (word == "street" && match.Value.EndsWith('.') && string.IsNullOrWhiteSpace(text[end..])) pieces.Add(new Piece(end - 1, 1, ".") { IsMark = true, Sounds = "." });
            }
        }
        return pieces;
    }

    private string? Spoken(List<Piece> pieces, int at, string? next)
    {
        var piece = pieces[at];
        if (piece.Sounds != null) return piece.Sounds;
        var word = piece.Word;
        var before = at > 0 && !pieces[at - 1].IsMark ? pieces[at - 1].Word : "";
        var after = at + 1 < pieces.Count && !pieces[at + 1].IsMark ? pieces[at + 1].Word : "";
        switch (word)
        {
            case "a" when next != null: return "ɐ";
            case "an" when next != null: return "ɐn";
            case "i": return "ˌI";
            case "am" when next != null && before != "": return "ɐm";
            case "the": return next != null && EnglishWords.StartsWithVowel(next) ? "ði" : "ðə";
            case "to" when next != null: return EnglishWords.StartsWithVowel(next) ? "tʊ" : "tə";
            case "in" when next != null: return "ɪn";
            case "used": return words.Find(word, after == "to" ? WordRole.Past : WordRole.Any);
            case "&": return words.Find("and", WordRole.Any);
        }
        if (word.Contains('.')) return words.Find(word, WordRole.Any) ?? words.Spelled(word);

        var role = next == null && at == pieces.Count - 1 || (next == null && after == "") ? WordRole.Last : RoleOf(before, after);
        var sounds = words.Find(word, role == WordRole.Last && RoleOf(before, after) is var inside && inside != WordRole.Any ? inside : role);
        if (sounds == null && Squeezed(word) is { } shorter) sounds = words.Find(shorter, role);
        if (sounds == null && word.Length <= LongestInitials && word.All(char.IsAsciiLetter) && (piece.IsShouted || !word.Any("aeiouy".Contains))) return words.Spelled(word);
        return sounds != null && piece.IsShouted ? EnglishWords.Stressed(sounds) : sounds;
    }

    private static WordRole RoleOf(string before, string after) =>
        BeforePast.Contains(before) ? WordRole.Past
        : BeforeNouns.Contains(before) ? WordRole.Noun
        : BeforeVerbs.Contains(before) || AfterVerbs.Contains(after) ? WordRole.Verb
        : WordRole.Any;

    private static string? Squeezed(string word)
    {
        var shorter = LongRuns().Replace(word, "$1");
        return shorter.Length == word.Length ? null : shorter;
    }

    private static PronouncedText Joined(List<Piece> pieces)
    {
        var sounds = new StringBuilder();
        var spoken = new List<PronouncedWord>();
        for (var at = 0; at < pieces.Count; at++)
        {
            var piece = pieces[at];
            var said = piece.Sounds ?? "";
            if (said.Length == 0) continue;
            if (piece.IsMark)
            {
                if (said is "—" && at + 1 < pieces.Count && pieces[at + 1].IsMark) continue;
                if (said is "“" or "—" && sounds.Length > 0 && sounds[^1] != ' ') sounds.Append(' ');
                if (sounds.Length == 0 && said is not "“") continue;
                sounds.Append(said);
                if (said is "—") sounds.Append(' ');
                continue;
            }
            if (piece.JoinsPrevious) said = EnglishWords.Unstressed(said);
            else if (sounds.Length > 0 && sounds[^1] is not ('“' or ' ')) sounds.Append(' ');
            var plain = said.Replace('ɾ', 'T').Replace('ʔ', 't');
            if (spoken is [.., var last] && last.TextStart == piece.Start) spoken[^1] = last with { SoundLength = sounds.Length + plain.Length - last.SoundStart };
            else spoken.Add(new PronouncedWord(piece.Start, piece.Length, sounds.Length, plain.Length));
            sounds.Append(plain);
        }
        return new PronouncedText(sounds.ToString(), spoken);
    }

    [GeneratedRegex(@"(?<number>[$£€]?\d[\d,]*(?:\.\d+)?(?:%|(?:st|nd|rd|th|['’]?s)\b)?|[$£€]?\.\d+)|(?<word>(?:\p{L}\.){2,}|(?:St|Mr|Mrs|Ms|Dr|Prof|Jr|Sr|MR|MRS|MS|DR|PROF|JR|SR)\.|\p{L}[\p{L}\p{M}]*(?:['’‘]\p{L}[\p{L}\p{M}]*)*(?:(?<=[sS])['’](?=\s|$)|(?<=[iI][nN])['’])?|&)|(?<thought>[<>]=|[<＜]+|[>＞]+|[≤≥«»‹›⟨⟩⟪⟫〈〉《》{}])|(?<mark>\.{3,}|…|--+|[—–]|[!?]+|(?<=\s)-(?=\s)|[.,;:“”""()])")]
    private static partial Regex Pieces();

    [GeneratedRegex(@"\G\s+\p{Lu}")]
    private static partial Regex SaintAhead();

    [GeneratedRegex(@"(\p{L})\1{2,}")]
    private static partial Regex LongRuns();
}
