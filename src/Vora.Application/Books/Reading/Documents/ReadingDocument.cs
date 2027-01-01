using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vora.Application.Books.Reading.Documents;

public sealed record ReadingDocument
{
    public const string MediaType = "application/vnd.vora.reading-document+json";
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public int Version { get; init; } = CurrentVersion;
    public required string Href { get; init; }
    public string? Language { get; init; }
    public bool IsRightToLeft { get; init; }
    public IReadOnlyList<string>? Scripts { get; init; }
    public required IReadOnlyList<ReadingBlock> Blocks { get; init; }
    public IReadOnlyList<ReadingNote>? Notes { get; init; }
    public IReadOnlyList<ReadingAnchor>? Anchors { get; init; }

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Json);
}

public enum ReadingBlockKind
{
    Paragraph,
    Heading,
    Preformatted,
    Image,
    Table,
    Rule
}

public enum ReadingAlignment
{
    Start,
    Center,
    End
}

public enum ReadingRaise
{
    None,
    Superscript,
    Subscript
}

public sealed record ReadingBlock
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required ReadingBlockKind Kind { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public double At { get; init; }

    public int Level { get; init; }
    public int Quote { get; init; }
    public int Indent { get; init; }
    public string? Marker { get; init; }
    public bool IsCaption { get; init; }
    public bool StartsPage { get; init; }
    public bool HasGapBefore { get; init; }
    public ReadingAlignment Align { get; init; }
    public string? Language { get; init; }
    public bool? IsRightToLeft { get; init; }
    public IReadOnlyList<ReadingSentence>? Sentences { get; init; }
    public ReadingImage? Image { get; init; }
    public IReadOnlyList<IReadOnlyList<ReadingCell>>? Rows { get; init; }
}

public sealed record ReadingSentence(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int Id,
    IReadOnlyList<ReadingRun> Runs);

public sealed record ReadingRun
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required string Text { get; init; }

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
    public string? Ruby { get; init; }
    public ReadingImage? Image { get; init; }
}

public sealed record ReadingImage
{
    public string? Href { get; init; }
    public string? Type { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? Alt { get; init; }
}

public sealed record ReadingCell(IReadOnlyList<ReadingSentence> Sentences)
{
    public bool IsHeader { get; init; }
    public int Columns { get; init; }
    public int Rows { get; init; }
    public ReadingAlignment Align { get; init; }
}

public sealed record ReadingNote(string Id, IReadOnlyList<ReadingBlock> Blocks);

public sealed record ReadingAnchor(
    string Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int Block)
{
    public int? Sentence { get; init; }
    public int? LastSentence { get; init; }
}
