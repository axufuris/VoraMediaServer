using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.OpenLibrary;

public sealed class OpenLibraryDiscoveryProvider : IDiscoveryProvider
{
    public const string PluginId = "openlibrary_discovery";
    private const int PageSize = 24;
    private const int SearchSize = 20;
    private const int AuthorWorks = 40;
    private const int LongestQuery = 200;
    private const int WantedByEnoughReaders = 200;
    private const string Source = "Open Library";
    private const string TrendingRow = "openlibrary_trending";
    private const string NewRow = "openlibrary_new";

    private static readonly (string Row, string Name, string Subject)[] Genres =
    [
        ("openlibrary_fantasy", "Popular fantasy", "fantasy"),
        ("openlibrary_science_fiction", "Popular science fiction", "science_fiction"),
        ("openlibrary_mystery", "Popular mysteries", "mystery"),
        ("openlibrary_romance", "Popular romance", "romance"),
        ("openlibrary_history", "Popular history", "history"),
        ("openlibrary_biography", "Popular biographies", "biography")
    ];

    private readonly CatalogClient _client;
    private readonly CatalogShelf _shelf;
    private readonly OpenLibraryBookProvider _books;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _time;

    public string Id => PluginId;
    public string Name => "Open Library Discover";
    public string ProviderName => Source;
    public string Version => "1.0.0";
    public string Description => "Trending, new and popular books for the Books tab of Discover, from Open Library, the Internet Archive's open book catalogue. No account or key.";
    public bool IsSystemPlugin => true;
    public string Type => "Discovery";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://openlibrary.org/developers/api";
    public IReadOnlyList<string> Sections { get; } = [DiscoverySections.EBook];

    public OpenLibraryDiscoveryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, IMemoryCache cache, ILogger<OpenLibraryBookProvider> logger)
        : this(httpClientFactory, scopeFactory, cache, logger, OpenLibraryBookProvider.SharedGate, TimeProvider.System)
    {
    }

    internal OpenLibraryDiscoveryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, IMemoryCache cache, ILogger<OpenLibraryBookProvider> logger, CatalogGate gate, TimeProvider time)
    {
        _client = new CatalogClient(PluginId, Source, OpenLibraryBookProvider.HttpClientName, httpClientFactory, scopeFactory, logger, gate);
        _shelf = new CatalogShelf(PluginId, Source, cache);
        _books = new OpenLibraryBookProvider(httpClientFactory, scopeFactory, logger, gate, PluginId);
        _scopeFactory = scopeFactory;
        _time = time;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => _client.IsSwitchedOnAsync();

    public async Task<IEnumerable<DiscoveryRowDefinitionDto>> GetAvailableRowsAsync(CancellationToken cancellationToken = default)
    {
        if (!await _client.IsSwitchedOnAsync()) return [];
        return [Row(TrendingRow, "Trending books"), Row(NewRow, "New books"), .. Genres.Select(genre => Row(genre.Row, genre.Name))];
    }

    public async Task<IEnumerable<DiscoveryItemDto>> GetRowItemsAsync(string rowId, int page = 1, CancellationToken cancellationToken = default)
    {
        var language = await LanguageAsync();
        var address = rowId switch
        {
            TrendingRow => $"{OpenLibraryBookProvider.BaseUrl}trending/daily.json?limit={PageSize}&page={page}&fields={OpenLibraryBookProvider.SearchFields}",
            NewRow => Search($"{language} first_publish_year:[{_time.GetUtcNow().Year - 1} TO {_time.GetUtcNow().Year}] cover_i:*", "trending", PageSize, page),
            _ when Genres.FirstOrDefault(genre => genre.Row == rowId) is { Subject: { } subject } =>
                Search($"{language} subject_key:{subject} readinglog_count:[{WantedByEnoughReaders} TO *]", "trending", PageSize, page),
            _ => null
        };
        return address == null ? [] : await ListAsync($"row:{rowId}:{page}:{language}", address, rowId == TrendingRow ? "works" : "docs", cancellationToken);
    }

    public async Task<DiscoveryItemDetailsDto?> GetItemDetailsAsync(string externalId, string type, CancellationToken cancellationToken = default)
    {
        if (!Sections.Contains(type)) return null;
        var book = await _shelf.GetAsync($"book:{externalId}", () => _books.FindBookAsync(new BookQuery { ProviderId = externalId, Title = string.Empty }, cancellationToken), cancellationToken);
        if (book == null) return null;

        var series = book.Series.FirstOrDefault();
        return new DiscoveryItemDetailsDto
        {
            ExternalId = book.ProviderId,
            ProviderId = Id,
            Type = DiscoverySections.EBook,
            Title = book.Title,
            Year = book.FirstPublishedYear,
            PosterUrl = book.CoverUrl,
            Authors = Creators(book),
            Overview = book.Description,
            Genres = book.Tags.Take(6).ToList(),
            SeriesName = series?.Name,
            SeriesNumber = series?.Position,
            PageCount = book.PageCount,
            Rating = book.Rating is { } rating ? Math.Round((decimal)rating * 2, 1) : null,
            SourceName = Source,
            SourceUrl = book.PageUrl
        };
    }

    public async Task<DiscoveryActorDto?> GetActorDetailsAsync(string externalId, CancellationToken cancellationToken = default)
    {
        var author = await _shelf.GetAsync($"author:{externalId}", () => _books.GetAuthorAsync(externalId, null, cancellationToken), cancellationToken);
        if (author == null) return null;

        return new DiscoveryActorDto
        {
            ExternalId = author.ProviderId,
            ProviderId = Id,
            Name = author.Name,
            Biography = author.Biography,
            Birthday = author.Born,
            Deathday = author.Died,
            ProfileImageUrl = author.ImageUrl,
            Filmography = (await ListAsync($"works:{author.ProviderId}", Search($"author_key:{author.ProviderId} cover_i:*", "readinglog", AuthorWorks), "docs", cancellationToken)).ToList()
        };
    }

    public async Task<IEnumerable<DiscoveryItemDto>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var words = CatalogNames.SearchWords(query);
        if (words.Length is 0 or > LongestQuery) return [];
        return await ListAsync($"search:{words.ToLowerInvariant()}", Search(words, null, SearchSize), "docs", cancellationToken);
    }

    public async Task<IEnumerable<DiscoveryItemDto>> GetByAuthorAsync(string author, CancellationToken cancellationToken = default)
    {
        var words = CatalogNames.SearchWords(author);
        if (words.Length is 0 or > LongestQuery) return [];
        var language = await LanguageAsync();
        return await ListAsync($"by:{words.ToLowerInvariant()}:{language}", Search($"{language} author:\"{words}\" cover_i:*", "readinglog", PageSize), "docs", cancellationToken);
    }

    private async Task<IReadOnlyList<DiscoveryItemDto>> ListAsync(string key, string address, string list, CancellationToken cancellationToken) =>
        await _shelf.GetAsync<IReadOnlyList<DiscoveryItemDto>>(key, async () =>
        {
            var answer = await _client.GetAsync(new CatalogRequest(address, "openlibrary"), cancellationToken);
            return answer.Map(json => json.Root.Items(list)
                .Select(OpenLibraryBookProvider.ReadSearchResult)
                .OfType<BookMetadata>()
                .DistinctBy(book => book.ProviderId)
                .Select(Item)
                .ToList() as IReadOnlyList<DiscoveryItemDto>);
        }, cancellationToken) ?? [];

    private DiscoveryItemDto Item(BookMetadata book) => new()
    {
        ExternalId = book.ProviderId,
        ProviderId = Id,
        Type = DiscoverySections.EBook,
        Title = book.Title,
        Year = book.FirstPublishedYear,
        PosterUrl = book.CoverUrl,
        Authors = Creators(book)
    };

    private DiscoveryRowDefinitionDto Row(string id, string name) =>
        new() { Id = id, Name = name, ProviderId = Id, Section = DiscoverySections.EBook, IsOnByDefault = true };

    private async Task<string> LanguageAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var language = await scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>().GetMetadataLanguageAsync();
        return $"language:{MetadataLanguageCodes.ToBibliographic(language)}";
    }

    private static List<DiscoveryCreatorDto> Creators(BookMetadata book) =>
        book.Authors.Select(author => new DiscoveryCreatorDto(author.Name, author.Id)).ToList();

    private static string Search(string query, string? sort, int limit, int page = 1) =>
        $"{OpenLibraryBookProvider.BaseUrl}search.json?q={Uri.EscapeDataString(query)}{(sort == null ? string.Empty : $"&sort={sort}")}&limit={limit}&page={page}&fields={OpenLibraryBookProvider.SearchFields}";
}
