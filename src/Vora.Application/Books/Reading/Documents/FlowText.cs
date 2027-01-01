using System.Text;

namespace Vora.Application.Books.Reading.Documents;

internal sealed record TextFormat
{
    public static readonly TextFormat Plain = new();

    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strike { get; init; }
    public bool Mono { get; init; }
    public bool Capitals { get; init; }
    public ReadingRaise Raise { get; init; }
    public string? Href { get; init; }
    public string? Web { get; init; }
    public bool IsNote { get; init; }
}

internal sealed class FlowText
{
    public const char Picture = '\uFFFC';

    private readonly StringBuilder _text = new();
    private readonly List<Piece> _pieces = [];

    private sealed record Piece(int Start, TextFormat Format, string? Ruby, ReadingImage? Image);

    public int Length => _text.Length;

    public bool HasPictures => _pieces.Any(piece => piece.Image is not null);

    public IEnumerable<ReadingImage> Pictures => _pieces.Select(piece => piece.Image).OfType<ReadingImage>();

    public bool HasWords => _text.ToString().Any(character => character != Picture && !char.IsWhiteSpace(character));

    public void Add(string text, TextFormat format, bool isPreformatted)
    {
        var clean = new StringBuilder(text.Length);
        var wasSpace = EndsWithSpace;
        foreach (var character in text)
        {
            if (character is '\u00AD' or '\u200B' or '\u2060' or '\uFEFF' or Picture or '\r') continue;
            if (character is ' ' or '\t' or '\n' or '\f')
            {
                if (isPreformatted && character == '\n' && _text.Length + clean.Length == 0) continue;
                if (isPreformatted) clean.Append(character);
                else if (!wasSpace) clean.Append(' ');
                wasSpace = true;
                continue;
            }
            clean.Append(character);
            wasSpace = false;
        }
        Append(clean.ToString(), format, null, null);
    }

    public void AddRuby(string text, string ruby, TextFormat format) => Append(text, format, ruby, null);

    public void AddPicture(ReadingImage image, TextFormat format) => Append(Picture.ToString(), format, null, image);

    public void AddLine(TextFormat format)
    {
        if (_text.Length == 0) return;
        if (_text[^1] == ' ' && _pieces[^1].Start < _text.Length - 1) _text.Length--;
        Append("\n", format, null, null);
    }

    public void EndLine()
    {
        if (_text.Length > 0 && _text[^1] != '\n') AddLine(TextFormat.Plain);
    }

    public void Clear()
    {
        _text.Clear();
        _pieces.Clear();
    }

    public IReadOnlyList<(int Start, IReadOnlyList<ReadingRun> Runs)> Sentences()
    {
        var text = _text.ToString().TrimEnd(' ', '\n', '\t');
        var starts = SentenceSplitter.Starts(text);
        var sentences = new List<(int, IReadOnlyList<ReadingRun>)>(starts.Count);
        var piece = 0;
        for (var index = 0; index < starts.Count; index++)
        {
            var end = index + 1 < starts.Count ? starts[index + 1] : text.Length;
            var at = starts[index];
            var runs = new List<ReadingRun>();
            while (at < end)
            {
                while (piece + 1 < _pieces.Count && _pieces[piece + 1].Start <= at) piece++;
                var stop = piece + 1 < _pieces.Count ? Math.Min(end, _pieces[piece + 1].Start) : end;
                runs.Add(Run(_pieces[piece], text[at..stop], at));
                at = stop;
            }
            sentences.Add((starts[index], runs));
        }
        return sentences;
    }

    private bool EndsWithSpace => _text.Length == 0 || _text[^1] is ' ' or '\n';

    private static ReadingRun Run(Piece piece, string text, int at) => new()
    {
        Text = piece.Image is null ? text : "",
        Bold = piece.Format.Bold,
        Italic = piece.Format.Italic,
        Underline = piece.Format.Underline,
        Strike = piece.Format.Strike,
        Mono = piece.Format.Mono,
        Capitals = piece.Format.Capitals,
        Raise = piece.Format.Raise,
        Href = piece.Format.Href,
        Web = piece.Format.Web,
        IsNote = piece.Format.IsNote,
        Ruby = at == piece.Start ? piece.Ruby : null,
        Image = piece.Image
    };

    private void Append(string text, TextFormat format, string? ruby, ReadingImage? image)
    {
        if (text.Length == 0) return;
        if (ruby is not null || image is not null || _pieces.Count == 0 || _pieces[^1] is not { Ruby: null, Image: null } last || last.Format != format)
        {
            _pieces.Add(new Piece(_text.Length, format, ruby, image));
        }
        _text.Append(text);
    }
}
