using System.Text.Json.Serialization;

namespace Vora.Application.Books.Reading;

public sealed record EbookManifest(
    [property: JsonPropertyName("@context")] string Context,
    [property: JsonPropertyName("metadata")] EbookManifestMetadata Metadata,
    [property: JsonPropertyName("links")] IReadOnlyList<EbookLink> Links,
    [property: JsonPropertyName("readingOrder")] IReadOnlyList<EbookLink> ReadingOrder,
    [property: JsonPropertyName("resources")] IReadOnlyList<EbookLink> Resources,
    [property: JsonPropertyName("toc")] IReadOnlyList<EbookLink> Toc)
{
    public const string MediaType = "application/webpub+json";
}

public sealed record EbookManifestMetadata
{
    [JsonPropertyName("@type")]
    public string Type { get; init; } = "http://schema.org/Book";

    [JsonPropertyName("conformsTo")]
    public string ConformsTo { get; init; } = "https://readium.org/webpub-manifest/profiles/epub";

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("subtitle"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subtitle { get; init; }

    [JsonPropertyName("identifier"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Identifier { get; init; }

    [JsonPropertyName("author"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EbookPerson>? Authors { get; init; }

    [JsonPropertyName("publisher"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Publisher { get; init; }

    [JsonPropertyName("language"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Languages { get; init; }

    [JsonPropertyName("readingProgression"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReadingProgression { get; init; }

    [JsonPropertyName("layout"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Layout { get; init; }
}

public sealed record EbookPerson(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("sortAs"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SortAs);

public sealed record EbookLink
{
    [JsonPropertyName("href")]
    public required string Href { get; init; }

    [JsonPropertyName("type"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; init; }

    [JsonPropertyName("title"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }

    [JsonPropertyName("rel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rel { get; init; }

    [JsonPropertyName("properties"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EbookLinkProperties? Properties { get; init; }

    [JsonPropertyName("children"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EbookLink>? Children { get; init; }
}

public sealed record EbookLinkProperties
{
    [JsonPropertyName("page"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Page { get; init; }

    [JsonPropertyName("progression"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Progression { get; init; }
}

public sealed record EbookPositions(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("positions")] IReadOnlyList<EbookPosition> Positions)
{
    public const string MediaType = "application/vnd.readium.position-list+json";
}

public sealed record EbookPosition(
    [property: JsonPropertyName("href")] string Href,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("locations")] EbookLocations Locations);

public sealed record EbookLocations(
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("progression")] double Progression,
    [property: JsonPropertyName("totalProgression")] double TotalProgression);

public sealed record EbookNarrationPart(
    [property: JsonPropertyName("href")] string Href,
    [property: JsonPropertyName("audio")] string Audio,
    [property: JsonPropertyName("items")] IReadOnlyList<EbookNarrationItem> Items);

public sealed record EbookNarrationItem(
    [property: JsonPropertyName("fragment")] string Fragment,
    [property: JsonPropertyName("begin")] double Begin,
    [property: JsonPropertyName("end")] double End);

public sealed record EbookContent(byte[] Content, string ContentType);
