using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.Audnexus;

public sealed partial class AudnexusBookProvider : IBookMetadataProvider, IPluginConnectionTest
{
    public const string PluginId = "audnexus_books";
    public const string HttpClientName = "Audnexus";
    public const string BaseUrl = "https://api.audnex.us/";
    public const string RegionSetting = "region";
    public const string DefaultRegion = "us";
    private static readonly string[] Regions = ["us", "uk", "ca", "au", "de", "fr", "es", "it", "in", "jp"];
    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromMilliseconds(500)));

    private readonly CatalogClient _client;

    public string Id => PluginId;
    public string Name => "Audnexus";
    public string Version => "1.0.0";
    public string Description => "Narrators, length, series, chapters, covers and descriptions for audiobooks from Audnexus, a community service over Audible's catalogue. Looks an audiobook up by its ASIN, else by title and author. No account or key.";
    public bool IsSystemPlugin => true;
    public string Type => "BookMetadata";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://audnex.us";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Audiobook];
    public CatalogCredit Credit { get; } = new("Data from Audnexus", "https://audnex.us");

    public AudnexusBookProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<AudnexusBookProvider> logger)
        : this(httpClientFactory, scopeFactory, logger, SharedGate)
    {
    }

    internal AudnexusBookProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<AudnexusBookProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Name, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() =>
    [
        new PluginSettingDefinitionDto
        {
            Key = RegionSetting,
            Label = "Audible region",
            Type = "select",
            DefaultValue = DefaultRegion,
            Options = [.. Regions],
            Description = "The Audible store to look audiobooks up in. An audiobook sold only in another region isn't found.",
        },
    ];

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public async Task<CatalogAnswer<BookMetadata>> FindBookAsync(BookQuery query, CancellationToken cancellationToken = default)
    {
        if (query.ProviderId is { } id) return await GetBookAsync(id, query.Region, cancellationToken);

        if (query.Asin is { } asin)
        {
            var byAsin = await GetBookAsync(asin, query.Region, cancellationToken);
            if (byAsin.Status != CatalogStatus.NotFound) return byAsin;
        }

        var found = await SearchBooksAsync(query, cancellationToken);
        return found.Map(books => BookMatcher.Pick(query, books));
    }

    public async Task<CatalogAnswer<IReadOnlyList<BookMetadata>>> SearchBooksAsync(BookQuery query, CancellationToken cancellationToken = default)
    {
        if (CatalogNames.SearchWords(query.Title).Length == 0) return CatalogAnswer<IReadOnlyList<BookMetadata>>.NotFound();
        var words = $"{query.Title!.Trim()} {query.Author?.Trim()}".Trim();
        var answer = await GetAsync($"books/search?q={Uri.EscapeDataString(words)}", query.Region, cancellationToken);
        return answer.Map(json =>
        {
            var books = json.Root.ValueKind == JsonValueKind.Array ? json.Root.EnumerateArray().Select(ReadBook).OfType<BookMetadata>().ToList() : [];
            return books.Count > 0 ? (IReadOnlyList<BookMetadata>)books : null;
        });
    }

    public async Task<CatalogAnswer<BookAuthorMetadata>> GetAuthorAsync(string providerId, string? region = null, CancellationToken cancellationToken = default)
    {
        if (CleanAsin(providerId) is not { } asin) return CatalogAnswer<BookAuthorMetadata>.NotFound();
        var answer = await GetAsync($"authors/{asin}", region, cancellationToken);
        return answer.Map(json => ReadAuthor(json.Root));
    }

    public async Task<CatalogAnswer<BookChapterList>> GetChaptersAsync(string asin, string? region = null, CancellationToken cancellationToken = default)
    {
        if (CleanAsin(asin) is not { } clean) return CatalogAnswer<BookChapterList>.NotFound();
        var answer = await GetAsync($"books/{clean}/chapters", region, cancellationToken);
        return answer.Map(json => ReadChapters(json.Root, clean));
    }

    public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default) =>
        _client.TestAsync(new CatalogRequest($"{BaseUrl}books/search?q=Moby%20Dick&region={CleanRegion(settings.GetValueOrDefault(RegionSetting)) ?? DefaultRegion}", "audnexus"), cancellationToken);

    private async Task<CatalogAnswer<BookMetadata>> GetBookAsync(string id, string? region, CancellationToken cancellationToken)
    {
        if (CleanAsin(id) is not { } asin) return CatalogAnswer<BookMetadata>.NotFound();
        var answer = await GetAsync($"books/{asin}", region, cancellationToken);
        return answer.Map(json => ReadBook(json.Root));
    }

    private async Task<CatalogAnswer<CatalogJson>> GetAsync(string path, string? region, CancellationToken cancellationToken)
    {
        region = CleanRegion(region) ?? CleanRegion(await _client.SettingAsync(RegionSetting)) ?? DefaultRegion;
        var separator = path.Contains('?') ? '&' : '?';
        return await _client.GetAsync(new CatalogRequest($"{BaseUrl}{path}{separator}region={region}", "audnexus"), cancellationToken);
    }

    private static BookMetadata? ReadBook(JsonElement book)
    {
        var asin = book.Text("asin");
        var title = book.Text("title");
        if (asin == null || title == null) return null;
        var released = book.Date("releaseDate");
        return new BookMetadata
        {
            ProviderId = asin,
            Asin = asin,
            Region = book.Text("region"),
            Title = title,
            Subtitle = book.Text("subtitle"),
            Authors = People(book, "authors"),
            Narrators = People(book, "narrators"),
            Series = new[] { book.Child("seriesPrimary"), book.Child("seriesSecondary") }.Select(ReadSeries).OfType<BookSeriesPlace>().ToList(),
            Description = CatalogText.FromHtml(book.Text("summary")) ?? CatalogText.FromHtml(book.Text("description")),
            Publisher = book.Text("publisherName"),
            PublishedOn = released,
            PublishedYear = released?.Year,
            FirstPublishedYear = book.Whole("copyright"),
            Language = book.Text("language"),
            Isbns = Isbns.Clean(book.Text("isbn")) is { } isbn ? [isbn] : [],
            Genres = Names(book, "genre"),
            Tags = Names(book, "tag"),
            Duration = book.Whole("runtimeLengthMin") is > 0 and var minutes ? TimeSpan.FromMinutes(minutes) : null,
            IsAbridged = book.Text("formatType")?.ToLowerInvariant() switch { "abridged" => true, "unabridged" => false, _ => null },
            IsAdult = book.Flag("isAdult"),
            Rating = book.Decimal("rating") is > 0 and var rating ? rating : null,
            RatingCount = book.Child("ratings")?.Whole("numRatings"),
            CoverUrl = book.Text("image"),
        };
    }

    private static List<BookPerson> People(JsonElement book, string name) =>
        book.Items(name)
            .Select(person => (Name: person.Text("name"), Asin: person.Text("asin")))
            .Where(person => person.Name != null)
            .Select(person => new BookPerson(person.Name!, person.Asin))
            .DistinctBy(person => person.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static List<string> Names(JsonElement book, string type) =>
        book.Items("genres").Concat(book.Items("tags"))
            .Where(genre => genre.Text("type") == type)
            .Select(genre => genre.Text("name"))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static BookSeriesPlace? ReadSeries(JsonElement? series)
    {
        if (series?.Text("name") is not { } name) return null;
        var position = series.Value.Text("position");
        return new BookSeriesPlace(name, position != null && Position().Match(position) is { Success: true } match ? match.Value : position, series.Value.Text("asin"));
    }

    private static BookAuthorMetadata? ReadAuthor(JsonElement author)
    {
        var asin = author.Text("asin");
        var name = author.Text("name");
        if (asin == null || name == null) return null;
        return new BookAuthorMetadata
        {
            ProviderId = asin,
            Name = name,
            Biography = CatalogText.FromHtml(author.Text("description")),
            ImageUrl = author.Text("image"),
        };
    }

    private static BookChapterList? ReadChapters(JsonElement root, string asin)
    {
        var chapters = root.Items("chapters")
            .Select((chapter, i) => (
                Title: chapter.Text("title") ?? $"Chapter {(i + 1).ToString(CultureInfo.InvariantCulture)}",
                Start: chapter.Decimal("startOffsetMs"),
                Length: chapter.Decimal("lengthMs")))
            .Where(chapter => chapter.Start is >= 0 && chapter.Length is >= 0)
            .Select(chapter => new BookChapter(chapter.Title, Milliseconds(chapter.Start), Milliseconds(chapter.Length)))
            .OrderBy(chapter => chapter.Start)
            .ToList();
        if (chapters.Count == 0) return null;
        return new BookChapterList
        {
            Asin = root.Text("asin") ?? asin,
            Duration = Milliseconds(root.Decimal("runtimeLengthMs")),
            IsAccurate = root.Flag("isAccurate") ?? false,
            BrandIntro = Milliseconds(root.Decimal("brandIntroDurationMs")),
            BrandOutro = Milliseconds(root.Decimal("brandOutroDurationMs")),
            Chapters = chapters,
        };
    }

    private static TimeSpan Milliseconds(double? value) =>
        value is > 0 and < 1e10 ? TimeSpan.FromMilliseconds(value.Value) : TimeSpan.Zero;

    private static string? CleanRegion(string? region) =>
        region?.Trim().ToLowerInvariant() is { } clean && Regions.Contains(clean) ? clean : null;

    private static string? CleanAsin(string asin) =>
        asin.Trim().ToUpperInvariant() is var clean && Asin().IsMatch(clean) ? clean : null;

    [GeneratedRegex(@"^(B[0-9A-Z]{9}|[0-9]{9}[0-9X])\z")]
    private static partial Regex Asin();

    [GeneratedRegex(@"[0-9]+(\.[0-9]+)?(-[0-9]+(\.[0-9]+)?)?")]
    private static partial Regex Position();
}
