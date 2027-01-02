using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.OpenLibrary;

public sealed partial class OpenLibraryBookProvider : IBookMetadataProvider, IPluginConnectionTest
{
    public const string PluginId = "openlibrary_books";
    public const string HttpClientName = "OpenLibrary";
    public const string BaseUrl = "https://openlibrary.org/";
    public const int MaxTags = 30;
    private const int SearchLimit = 20;
    private const int FewRatings = 5;
    internal const string SearchFields = "key,title,subtitle,author_name,author_key,first_publish_year,cover_i,number_of_pages_median,ratings_average,ratings_count,series_key,series_name,series_position";
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "MMMM d, yyyy", "MMM d, yyyy", "MMM dd, yyyy", "d MMMM yyyy", "d MMM yyyy", "yyyy/MM/dd"];
    internal static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromMilliseconds(1100)));

    private readonly CatalogClient _client;

    public string Id => PluginId;
    public string Name => "Open Library";
    public string Version => "1.0.0";
    public string Description => "Titles, authors, descriptions, series, subjects, ratings and covers for books and audiobooks from Open Library, the Internet Archive's open book catalogue. Looks a book up by its ISBN, else by title and author. No account or key; Vora asks at most once a second.";
    public bool IsSystemPlugin => true;
    public string Type => "BookMetadata";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://openlibrary.org/developers/api";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.EBook, LibraryKind.Audiobook];

    public OpenLibraryBookProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<OpenLibraryBookProvider> logger)
        : this(httpClientFactory, scopeFactory, logger, SharedGate)
    {
    }

    internal OpenLibraryBookProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<OpenLibraryBookProvider> logger, CatalogGate gate, string switchedBy = PluginId)
    {
        _client = new CatalogClient(switchedBy, Name, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public async Task<CatalogAnswer<BookMetadata>> FindBookAsync(BookQuery query, CancellationToken cancellationToken = default)
    {
        if (query.ProviderId != null)
        {
            return WorkId().IsMatch(query.ProviderId)
                ? await LoadWorkAsync(query.ProviderId, null, null, cancellationToken)
                : CatalogAnswer<BookMetadata>.NotFound();
        }

        if (query.Title != null) query = query with { Title = CatalogNames.WithoutEdition(query.Title) };
        BookMetadata? titledOtherwise = null;
        if (Isbns.Clean(query.Isbn) is { } isbn)
        {
            var byIsbn = await FindByIsbnAsync(isbn, cancellationToken);
            if (byIsbn.Status == CatalogStatus.Unavailable) return byIsbn;
            if (byIsbn.Value is { } book && BookMatcher.Agrees(query, book))
            {
                if (BookMatcher.TitlesAgree(query, book)) return byIsbn;
                titledOtherwise = book;
            }
        }

        var found = await SearchBooksAsync(query, cancellationToken);
        if (found.Status == CatalogStatus.Unavailable) return found.Without<IReadOnlyList<BookMetadata>, BookMetadata>();
        var match = found.Value == null ? null : BookMatcher.Pick(query, found.Value);
        if ((match?.RatingCount ?? 0) < FewRatings)
        {
            var known = await FindByOtherTitleAsync(query, cancellationToken);
            if (known.Status == CatalogStatus.Unavailable) return known;
            match = known.Value ?? match;
        }
        if (match != null) return await LoadWorkAsync(match.ProviderId, null, match, cancellationToken);
        return titledOtherwise != null ? CatalogAnswer<BookMetadata>.Found(titledOtherwise) : CatalogAnswer<BookMetadata>.NotFound();
    }

    public async Task<CatalogAnswer<IReadOnlyList<BookMetadata>>> SearchBooksAsync(BookQuery query, CancellationToken cancellationToken = default)
    {
        foreach (var title in new[] { query.Title, CatalogNames.MainTitle(query.Title) }.Select(CatalogNames.SearchWords).Where(words => words.Length > 0).Distinct())
        {
            var address = $"{BaseUrl}search.json?title={Uri.EscapeDataString(title)}";
            if (!string.IsNullOrWhiteSpace(query.Author)) address += $"&author={Uri.EscapeDataString(query.Author.Trim())}";
            var answer = await GetAsync($"{address}&limit={SearchLimit}&fields={SearchFields}", cancellationToken);
            if (answer.Status == CatalogStatus.Unavailable) return answer.Without<CatalogJson, IReadOnlyList<BookMetadata>>();

            var books = answer.Value?.Root.Items("docs").Select(ReadSearchResult).OfType<BookMetadata>().ToList();
            if (books is { Count: > 0 }) return CatalogAnswer<IReadOnlyList<BookMetadata>>.Found(books);
        }
        return CatalogAnswer<IReadOnlyList<BookMetadata>>.NotFound();
    }

    public async Task<CatalogAnswer<BookAuthorMetadata>> GetAuthorAsync(string providerId, string? region = null, CancellationToken cancellationToken = default)
    {
        if (!AuthorId().IsMatch(providerId)) return CatalogAnswer<BookAuthorMetadata>.NotFound();
        var answer = await GetRecordAsync($"/authors/{providerId}", cancellationToken);
        return answer.Map(json => ReadAuthor(json.Root));
    }

    public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default) =>
        _client.TestAsync(new CatalogRequest($"{BaseUrl}search.json?q=key:%2Fworks%2FOL102749W&limit=1&fields=key", "openlibrary"), cancellationToken);

    private async Task<CatalogAnswer<BookMetadata>> FindByIsbnAsync(string isbn, CancellationToken cancellationToken)
    {
        var answer = await GetAsync($"{BaseUrl}isbn/{isbn}.json", cancellationToken);
        if (answer.Value == null) return answer.Without<CatalogJson, BookMetadata>();
        var edition = answer.Value.Root;
        var work = edition.Items("works").Select(item => LastPart(item.Text("key"))).FirstOrDefault(id => id != null && WorkId().IsMatch(id));
        return work == null ? CatalogAnswer<BookMetadata>.NotFound() : await LoadWorkAsync(work, edition, null, cancellationToken);
    }

    private async Task<CatalogAnswer<BookMetadata>> FindByOtherTitleAsync(BookQuery query, CancellationToken cancellationToken)
    {
        var title = CatalogNames.SearchWords(query.Title);
        var author = CatalogNames.SearchWords(query.Author);
        if (title.Length == 0 || author.Length == 0) return CatalogAnswer<BookMetadata>.NotFound();

        var words = $"edition.title:\"{title}\" author:({author})";
        var answer = await GetAsync($"{BaseUrl}search.json?q={Uri.EscapeDataString(words)}&limit={SearchLimit}&fields={SearchFields},editions,editions.key,editions.title", cancellationToken);
        return answer.Map(json => json.Root.Items("docs")
            .Where(doc => doc.Child("editions")?.Items("docs").Any(edition => CatalogNames.Match(query.Title, edition.Text("title")) == TitleMatch.Whole) ?? false)
            .Select(ReadSearchResult)
            .OfType<BookMetadata>()
            .Where(book => book.RatingCount >= FewRatings && CatalogNames.AnyPersonMatches(query.Author ?? string.Empty, book.Authors.Select(a => a.Name)))
            .MaxBy(book => book.RatingCount));
    }

    private async Task<CatalogAnswer<BookMetadata>> LoadWorkAsync(string workId, JsonElement? edition, BookMetadata? searched, CancellationToken cancellationToken)
    {
        var answer = await GetRecordAsync($"/works/{workId}", cancellationToken);
        if (answer.Value == null) return answer.Without<CatalogJson, BookMetadata>();
        var work = answer.Value.Root;
        workId = LastPart(work.Text("key")) ?? workId;

        if (searched == null)
        {
            var summary = await GetAsync($"{BaseUrl}search.json?q={Uri.EscapeDataString($"key:/works/{workId}")}&limit=1&fields={SearchFields}", cancellationToken);
            if (summary.Status == CatalogStatus.Unavailable) return summary.Without<CatalogJson, BookMetadata>();
            searched = summary.Value?.Root.Items("docs").Select(ReadSearchResult).OfType<BookMetadata>().FirstOrDefault();
        }

        return Combine(workId, work, edition, searched) is { } book ? CatalogAnswer<BookMetadata>.Found(book) : CatalogAnswer<BookMetadata>.NotFound();
    }

    private async Task<CatalogAnswer<CatalogJson>> GetRecordAsync(string path, CancellationToken cancellationToken)
    {
        var answer = await GetAsync($"{BaseUrl}{path.TrimStart('/')}.json", cancellationToken);
        if (answer.Value?.Root is not { } record) return answer;
        switch (LastPart(record.Child("type")?.Text("key")))
        {
            case "redirect":
                var folder = path[..(path.LastIndexOf('/') + 1)];
                return record.Text("location") is { } location && location.StartsWith(folder, StringComparison.Ordinal) && RecordId().IsMatch(location[folder.Length..])
                    ? await GetAsync($"{BaseUrl}{location.TrimStart('/')}.json", cancellationToken)
                    : CatalogAnswer<CatalogJson>.NotFound();
            case "delete":
                return CatalogAnswer<CatalogJson>.NotFound();
            default:
                return answer;
        }
    }

    private Task<CatalogAnswer<CatalogJson>> GetAsync(string address, CancellationToken cancellationToken) =>
        _client.GetAsync(new CatalogRequest(address, "openlibrary"), cancellationToken);

    private static BookMetadata? Combine(string workId, JsonElement work, JsonElement? edition, BookMetadata? searched)
    {
        var title = edition?.Text("title") ?? searched?.Title ?? work.Text("title");
        if (title == null) return null;
        var published = edition?.Text("publish_date");
        var subjects = work.Texts("subjects").Where(subject => !subject.Contains(':') && !subject.Contains('_') && !subject.Contains('='));
        return new BookMetadata
        {
            ProviderId = workId,
            EditionId = LastPart(edition?.Text("key")),
            Title = title,
            Subtitle = edition != null ? edition.Value.Text("subtitle") : searched?.Subtitle ?? work.Text("subtitle"),
            Authors = searched?.Authors ?? [],
            Series = searched?.Series ?? [],
            Description = Prose(edition, "description") ?? Prose(work, "description"),
            Publisher = edition?.Texts("publishers").FirstOrDefault(),
            PublishedOn = FullDate(published),
            PublishedYear = YearIn(published),
            FirstPublishedYear = searched?.FirstPublishedYear ?? YearIn(work.Text("first_publish_date")),
            Language = LastPart(edition?.Items("languages").FirstOrDefault().Text("key")),
            Isbns = edition == null ? [] : edition.Value.Texts("isbn_13").Concat(edition.Value.Texts("isbn_10")).Select(Isbns.Clean).OfType<string>().Distinct().ToList(),
            Tags = subjects.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxTags).ToList(),
            PageCount = edition != null ? edition.Value.Whole("number_of_pages") : searched?.PageCount,
            Rating = searched?.Rating,
            RatingCount = searched?.RatingCount,
            CoverUrl = CoverUrl(edition, "b") ?? searched?.CoverUrl ?? CoverUrl(work, "b"),
            PageUrl = $"{BaseUrl}works/{workId}",
        };
    }

    internal static BookMetadata? ReadSearchResult(JsonElement doc)
    {
        var id = LastPart(doc.Text("key"));
        var title = doc.Text("title");
        if (id == null || title == null || !WorkId().IsMatch(id)) return null;

        var authorIds = doc.Texts("author_key").ToList();
        var seriesIds = doc.Texts("series_key").ToList();
        var positions = doc.Items("series_position").Select(position => position.AsText()).ToList();
        return new BookMetadata
        {
            ProviderId = id,
            Title = title,
            Subtitle = doc.Text("subtitle"),
            Authors = doc.Texts("author_name").Select((name, i) => new BookPerson(name, authorIds.ElementAtOrDefault(i))).ToList(),
            Series = doc.Texts("series_name").Select((name, i) => new BookSeriesPlace(name, positions.ElementAtOrDefault(i), seriesIds.ElementAtOrDefault(i))).ToList(),
            FirstPublishedYear = doc.Whole("first_publish_year") is > 0 and var year ? year : null,
            PageCount = doc.Whole("number_of_pages_median"),
            Rating = doc.Decimal("ratings_average") is { } rating ? Math.Round(rating, 2) : null,
            RatingCount = doc.Whole("ratings_count"),
            CoverUrl = CoverAddress("b", doc.Whole("cover_i")),
            PageUrl = $"{BaseUrl}works/{id}",
        };
    }

    private static BookAuthorMetadata? ReadAuthor(JsonElement author)
    {
        var id = LastPart(author.Text("key"));
        var name = author.Text("name") ?? author.Text("personal_name");
        if (id == null || name == null) return null;
        return new BookAuthorMetadata
        {
            ProviderId = id,
            Name = name,
            OtherNames = author.Texts("alternate_names").Where(other => other != name).Distinct().ToList(),
            Biography = Prose(author, "bio"),
            Born = author.Text("birth_date"),
            Died = author.Text("death_date"),
            ImageUrl = CoverAddress("a", author.Items("photos").Select(AsId).FirstOrDefault(photo => photo > 0)),
            PageUrl = $"{BaseUrl}authors/{id}",
        };
    }

    private static string? Prose(JsonElement? record, string name)
    {
        if (record?.Child(name) is not { } child) return null;
        return CatalogText.FromMarkdown(child.ValueKind == JsonValueKind.Object ? child.Text("value") : child.AsText());
    }

    private static string? CoverUrl(JsonElement? record, string kind) =>
        CoverAddress(kind, record?.Items("covers").Select(AsId).FirstOrDefault(cover => cover > 0));

    private static string? CoverAddress(string kind, int? id) =>
        id is > 0 ? $"https://covers.openlibrary.org/{kind}/id/{id.Value.ToString(CultureInfo.InvariantCulture)}-L.jpg" : null;

    private static int? AsId(JsonElement element) => element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var id) ? id : null;

    private static DateOnly? FullDate(string? text) =>
        DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static int? YearIn(string? text) =>
        text != null && Year().Match(text) is { Success: true } match ? int.Parse(match.Value, CultureInfo.InvariantCulture) : null;

    private static string? LastPart(string? key) => key?[(key.LastIndexOf('/') + 1)..];

    [GeneratedRegex(@"^OL\d+W\z")]
    private static partial Regex WorkId();

    [GeneratedRegex(@"^OL\d+A\z")]
    private static partial Regex AuthorId();

    [GeneratedRegex(@"^OL\d+[AWM]\z")]
    private static partial Regex RecordId();

    [GeneratedRegex(@"\b(1[4-9]|20)[0-9]{2}\b")]
    private static partial Regex Year();
}
