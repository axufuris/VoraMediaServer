using System.Globalization;
using System.Xml.Linq;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics;

public enum ComicReadingDirection
{
    Unknown,
    LeftToRight,
    RightToLeft
}

public sealed record ComicInfoPage(int Image, string? Type, bool IsDoublePage);

public sealed record ComicInfo
{
    public const string FileName = "ComicInfo.xml";
    private const int MaxListItems = 1_000;
    private const int MaxTextLength = 50_000;

    public string? Series { get; init; }
    public string? LocalizedSeries { get; init; }
    public string? Title { get; init; }
    public string? Number { get; init; }
    public int? Count { get; init; }
    public int? Volume { get; init; }
    public string? Summary { get; init; }
    public string? Notes { get; init; }
    public int? Year { get; init; }
    public int? Month { get; init; }
    public int? Day { get; init; }
    public string? Publisher { get; init; }
    public string? Imprint { get; init; }
    public string? Format { get; init; }
    public string? AgeRating { get; init; }
    public string? Language { get; init; }
    public string? ScanInformation { get; init; }
    public string? Gtin { get; init; }
    public double? CommunityRating { get; init; }
    public ComicReadingDirection Direction { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyList<string> Writers { get; init; } = [];
    public IReadOnlyList<string> Pencillers { get; init; } = [];
    public IReadOnlyList<string> Inkers { get; init; } = [];
    public IReadOnlyList<string> Colorists { get; init; } = [];
    public IReadOnlyList<string> Letterers { get; init; } = [];
    public IReadOnlyList<string> CoverArtists { get; init; } = [];
    public IReadOnlyList<string> Editors { get; init; } = [];
    public IReadOnlyList<string> Translators { get; init; } = [];
    public IReadOnlyList<string> Characters { get; init; } = [];
    public IReadOnlyList<string> Teams { get; init; } = [];
    public IReadOnlyList<string> Locations { get; init; } = [];
    public IReadOnlyList<string> StoryArcs { get; init; } = [];
    public IReadOnlyList<string> StoryArcNumbers { get; init; } = [];
    public IReadOnlyList<string> SeriesGroups { get; init; } = [];
    public IReadOnlyList<string> WebLinks { get; init; } = [];
    public IReadOnlyList<ComicInfoPage> Pages { get; init; } = [];

    public DateOnly? Date => Year is { } year && Month is { } month
        && DateOnly.TryParseExact($"{year:D4}-{month:D2}-{Day ?? 1:D2}", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    public static ComicInfo? Read(byte[] content, ComicLimits? limits = null)
    {
        var root = BookXml.Load(content, (limits ?? ComicLimits.Default).ForBookArchive(), FileName).Root;
        if (root == null || !root.Name.LocalName.Equals("ComicInfo", StringComparison.OrdinalIgnoreCase)) return null;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in root.Elements())
        {
            var text = element.Value.Trim();
            if (text.Length > 0 && !element.HasElements) values.TryAdd(element.Name.LocalName, text.Length > MaxTextLength ? text[..MaxTextLength] : text);
        }

        return new ComicInfo
        {
            Series = values.GetValueOrDefault("Series"),
            LocalizedSeries = values.GetValueOrDefault("LocalizedSeries"),
            Title = values.GetValueOrDefault("Title"),
            Number = values.GetValueOrDefault("Number"),
            Count = Whole("Count", 1),
            Volume = Whole("Volume", 0),
            Summary = values.GetValueOrDefault("Summary"),
            Notes = values.GetValueOrDefault("Notes"),
            Year = Whole("Year", 1000, 9999),
            Month = Whole("Month", 1, 12),
            Day = Whole("Day", 1, 31),
            Publisher = values.GetValueOrDefault("Publisher"),
            Imprint = values.GetValueOrDefault("Imprint"),
            Format = values.GetValueOrDefault("Format"),
            AgeRating = Known("AgeRating"),
            Language = values.GetValueOrDefault("LanguageISO"),
            ScanInformation = values.GetValueOrDefault("ScanInformation"),
            Gtin = values.GetValueOrDefault("GTIN"),
            CommunityRating = Rating(),
            Direction = values.GetValueOrDefault("Manga")?.ToLowerInvariant() switch
            {
                "yesandrighttoleft" => ComicReadingDirection.RightToLeft,
                "no" => ComicReadingDirection.LeftToRight,
                _ => ComicReadingDirection.Unknown
            },
            Genres = List("Genre"),
            Tags = List("Tags"),
            Writers = List("Writer"),
            Pencillers = List("Penciller"),
            Inkers = List("Inker"),
            Colorists = List("Colorist"),
            Letterers = List("Letterer"),
            CoverArtists = List("CoverArtist"),
            Editors = List("Editor"),
            Translators = List("Translator"),
            Characters = List("Characters"),
            Teams = List("Teams"),
            Locations = List("Locations"),
            StoryArcs = List("StoryArc"),
            StoryArcNumbers = List("StoryArcNumber"),
            SeriesGroups = List("SeriesGroup"),
            WebLinks = (values.GetValueOrDefault("Web") ?? string.Empty)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Where(IsWebAddress)
                .Take(MaxListItems)
                .ToList(),
            Pages = ReadPages(root)
        };

        int? Whole(string name, int least, int most = int.MaxValue) =>
            int.TryParse(values.GetValueOrDefault(name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number >= least && number <= most ? number : null;

        string? Known(string name) =>
            values.GetValueOrDefault(name) is { } value && !value.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? value : null;

        double? Rating() =>
            double.TryParse(values.GetValueOrDefault("CommunityRating"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rating) && rating is > 0 and <= 5 ? rating : null;

        List<string> List(string name) =>
            (values.GetValueOrDefault(name) ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxListItems)
                .ToList();
    }

    private static bool IsWebAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);

    private static List<ComicInfoPage> ReadPages(XElement root) =>
        root.Elements().Where(element => element.Name.LocalName == "Pages")
            .SelectMany(pages => pages.Elements())
            .Where(page => page.Name.LocalName == "Page")
            .Select(page => (Image: (string?)page.Attribute("Image"), Type: (string?)page.Attribute("Type"), Double: (string?)page.Attribute("DoublePage")))
            .Where(page => int.TryParse(page.Image, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Select(page => new ComicInfoPage(int.Parse(page.Image!, CultureInfo.InvariantCulture), page.Type, bool.TryParse(page.Double, out var isDouble) && isDouble))
            .Take(ComicLimits.Default.MaxPages)
            .ToList();
}
