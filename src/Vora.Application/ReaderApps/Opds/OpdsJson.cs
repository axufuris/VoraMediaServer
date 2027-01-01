using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vora.Application.ReaderApps.Opds;

public static class OpdsJson
{
    public const string FeedType = "application/opds+json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static byte[] Write(OpdsFeed feed, OpdsAddresses addresses)
    {
        var links = new List<Link>
        {
            new(addresses.Feed(feed.Path, feed.Page), FeedType, "self"),
            new(addresses.Feed(string.Empty), FeedType, "start"),
            new(addresses.Feed("search") + "{?query}", FeedType, "search") { Templated = true }
        };
        if (feed.HasMore) links.Add(new Link(addresses.Feed(feed.Path, feed.Page + 1), FeedType, "next"));
        if (feed.Page > 1) links.Add(new Link(addresses.Feed(feed.Path, feed.Page - 1), FeedType, "previous"));

        return JsonSerializer.SerializeToUtf8Bytes(new Feed(
            new FeedMetadata(feed.Title)
            {
                Modified = DateTime.SpecifyKind(feed.Updated, DateTimeKind.Utc),
                NumberOfItems = feed.Total,
                ItemsPerPage = feed.Total is null ? null : OpdsCatalog.PageSize,
                CurrentPage = feed.Total is null ? null : feed.Page
            },
            links,
            feed.Doors.Count == 0 && feed.Publications.Count > 0 ? null : feed.Doors.Select(door => Describe(door, addresses)).ToList(),
            feed.Publications.Count == 0 && feed.Doors.Count > 0 ? null : feed.Publications.Select(publication => Describe(publication, addresses)).ToList()), Json);
    }

    private static Link Describe(OpdsDoor door, OpdsAddresses addresses) => new(addresses.Feed(door.Path), FeedType, "subsection")
    {
        Title = door.Title,
        Properties = door.Count is { } count ? new LinkProperties { NumberOfItems = count } : null
    };

    private static Publication Describe(OpdsPublication publication, OpdsAddresses addresses) => new(
        new PublicationMetadata("http://schema.org/Book", publication.Title, "urn:uuid:" + publication.Id)
        {
            Author = publication.Authors.Count == 0 ? null : publication.Authors.Select(name => new Person(name)).ToList(),
            Language = publication.Language,
            Publisher = publication.Publisher,
            Published = publication.Issued,
            Modified = DateTime.SpecifyKind(publication.Updated, DateTimeKind.Utc),
            Description = publication.Summary,
            BelongsTo = publication.SeriesName is { } series ? new Belonging(new Series(series, publication.SeriesPosition)) : null
        },
        publication.Files.Select(file => new Link(addresses.Shared(file.Path), file.MediaType, OpdsRelations.Acquisition) { Title = file.Title })
            .Concat(publication.Stream is { } stream
                ? [new Link(addresses.Shared(stream.Path), "image/jpeg", OpdsRelations.Stream) { Templated = true, Properties = new LinkProperties { NumberOfItems = stream.Pages } }]
                : [])
            .ToList(),
        publication.CoverUrl is { } cover
            ? [new Link(addresses.Picture(cover, 780), "image/jpeg", OpdsRelations.Image), new Link(addresses.Picture(cover, 200), "image/jpeg", OpdsRelations.Thumbnail)]
            : null);

    private sealed record Feed(FeedMetadata Metadata, IReadOnlyList<Link> Links, IReadOnlyList<Link>? Navigation, IReadOnlyList<Publication>? Publications);

    private sealed record FeedMetadata(string Title)
    {
        public DateTime Modified { get; init; }
        public int? NumberOfItems { get; init; }
        public int? ItemsPerPage { get; init; }
        public int? CurrentPage { get; init; }
    }

    private sealed record Link(string Href, string Type, string Rel)
    {
        public string? Title { get; init; }
        public bool? Templated { get; init; }
        public LinkProperties? Properties { get; init; }
    }

    private sealed record LinkProperties
    {
        public int? NumberOfItems { get; init; }
    }

    private sealed record Publication(PublicationMetadata Metadata, IReadOnlyList<Link> Links, IReadOnlyList<Link>? Images);

    private sealed record PublicationMetadata([property: JsonPropertyName("@type")] string Type, string Title, string Identifier)
    {
        public IReadOnlyList<Person>? Author { get; init; }
        public string? Language { get; init; }
        public string? Publisher { get; init; }
        public string? Published { get; init; }
        public DateTime Modified { get; init; }
        public string? Description { get; init; }
        public Belonging? BelongsTo { get; init; }
    }

    private sealed record Person(string Name);

    private sealed record Belonging(Series Series);

    private sealed record Series(string Name, decimal? Position);
}
