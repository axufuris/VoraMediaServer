using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.AniList;

public sealed class AniListDiscoveryProvider : IDiscoveryProvider
{
    public const string PluginId = "anilist_discovery";
    public const string HttpClientName = "AniList";
    private const string Address = "https://graphql.anilist.co";
    private const int PageSize = 24;
    private const int SearchSize = 20;
    private const int LongestQuery = 200;
    private const string Source = "AniList";
    private const string Trending = "TRENDING_DESC";
    private const string Popular = "POPULARITY_DESC";
    private const string Rated = "SCORE_DESC";
    private const string ItemFields = "id title { romaji english } startDate { year } coverImage { large } staff(perPage: 6) { edges { role node { id name { full } } } }";
    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromSeconds(1)));
    private static readonly string[] AuthorRoles = ["Story & Art", "Story", "Art", "Original Story", "Original Creator"];

    private static readonly string ListQuery = $$"""
        query ($page: Int, $size: Int, $sort: [MediaSort], $search: String) {
          Page(page: $page, perPage: $size) {
            media(type: MANGA, format_in: [MANGA, ONE_SHOT], isAdult: false, sort: $sort, search: $search) { {{ItemFields}} }
          }
        }
        """;

    private static readonly string DetailsQuery = $$"""
        query ($id: Int) {
          Media(id: $id, type: MANGA, isAdult: false) { {{ItemFields}} bannerImage description(asHtml: true) genres averageScore siteUrl }
        }
        """;

    private static readonly string PersonQuery = $$"""
        query ($id: Int) {
          Staff(id: $id) {
            id name { full } description(asHtml: true) image { large } homeTown
            staffMedia(type: MANGA, sort: POPULARITY_DESC, perPage: 25) { nodes { isAdult format {{ItemFields}} } }
          }
        }
        """;

    private static readonly (string Row, string Name, string Sort)[] Rows =
    [
        ("anilist_trending", "Trending manga", Trending),
        ("anilist_popular", "Popular manga", Popular),
        ("anilist_top", "Highest rated manga", Rated)
    ];

    private readonly CatalogClient _client;
    private readonly CatalogShelf _shelf;

    public string Id => PluginId;
    public string Name => "AniList Discover";
    public string ProviderName => Source;
    public string Version => "1.0.0";
    public string Description => "Trending, popular and highest rated manga for the Comics tab of Discover, from AniList. No account or key.";
    public bool IsSystemPlugin => true;
    public string Type => "Discovery";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://docs.anilist.co";
    public IReadOnlyList<string> Sections { get; } = [DiscoverySections.Comic];

    public AniListDiscoveryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, IMemoryCache cache, ILogger<AniListDiscoveryProvider> logger)
        : this(httpClientFactory, scopeFactory, cache, logger, SharedGate)
    {
    }

    internal AniListDiscoveryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, IMemoryCache cache, ILogger<AniListDiscoveryProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Source, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
        _shelf = new CatalogShelf(PluginId, Source, cache);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => _client.IsSwitchedOnAsync();

    public async Task<IEnumerable<DiscoveryRowDefinitionDto>> GetAvailableRowsAsync(CancellationToken cancellationToken = default) =>
        await _client.IsSwitchedOnAsync()
            ? Rows.Select(row => new DiscoveryRowDefinitionDto { Id = row.Row, Name = row.Name, ProviderId = Id, Section = DiscoverySections.Comic, IsOnByDefault = true })
            : [];

    public async Task<IEnumerable<DiscoveryItemDto>> GetRowItemsAsync(string rowId, int page = 1, CancellationToken cancellationToken = default) =>
        Rows.FirstOrDefault(row => row.Row == rowId) is { Sort: { } sort }
            ? await ListAsync($"row:{rowId}:{page}", new { page, size = PageSize, sort = new[] { sort } }, cancellationToken)
            : [];

    public async Task<DiscoveryItemDetailsDto?> GetItemDetailsAsync(string externalId, string type, CancellationToken cancellationToken = default)
    {
        if (!Sections.Contains(type) || Number(externalId) is not { } id) return null;
        return await _shelf.GetAsync($"manga:{id}", async () =>
        {
            var answer = await AskAsync(DetailsQuery, new { id }, cancellationToken);
            return answer.Map(json => json.Root.Child("data")?.Child("Media") is { } media ? ReadDetails(media) : null);
        }, cancellationToken);
    }

    public async Task<DiscoveryActorDto?> GetActorDetailsAsync(string externalId, CancellationToken cancellationToken = default)
    {
        if (Number(externalId) is not { } id) return null;
        return await _shelf.GetAsync($"person:{id}", async () =>
        {
            var answer = await AskAsync(PersonQuery, new { id }, cancellationToken);
            return answer.Map(json => json.Root.Child("data")?.Child("Staff") is { } person ? ReadPerson(person) : null);
        }, cancellationToken);
    }

    public async Task<IEnumerable<DiscoveryItemDto>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var words = query.Trim();
        if (words.Length is 0 or > LongestQuery) return [];
        return await ListAsync($"search:{words.ToLowerInvariant()}", new { page = 1, size = SearchSize, search = words, sort = new[] { "SEARCH_MATCH" } }, cancellationToken);
    }

    private async Task<IReadOnlyList<DiscoveryItemDto>> ListAsync(string key, object variables, CancellationToken cancellationToken) =>
        await _shelf.GetAsync<IReadOnlyList<DiscoveryItemDto>>(key, async () =>
        {
            var answer = await AskAsync(ListQuery, variables, cancellationToken);
            return answer.Map(json => (json.Root.Child("data")?.Child("Page") is { } page ? page.Items("media") : [])
                .Select(ReadItem)
                .OfType<DiscoveryItemDto>()
                .ToList() as IReadOnlyList<DiscoveryItemDto>);
        }, cancellationToken) ?? [];

    private Task<CatalogAnswer<CatalogJson>> AskAsync(string query, object variables, CancellationToken cancellationToken) =>
        _client.GetAsync(new CatalogRequest(Address, "anilist")
        {
            Prepare = message =>
            {
                message.Method = HttpMethod.Post;
                message.Content = JsonContent.Create(new { query, variables });
            }
        }, cancellationToken);

    private DiscoveryItemDto? ReadItem(JsonElement media) => Fill(new DiscoveryItemDto(), media);

    private DiscoveryItemDetailsDto? ReadDetails(JsonElement media)
    {
        var details = Fill(new DiscoveryItemDetailsDto(), media);
        if (details == null) return null;
        details.BackgroundUrl = media.Text("bannerImage");
        details.Overview = CatalogText.FromHtml(media.Text("description"));
        details.Genres = media.Texts("genres").ToList();
        details.Rating = media.Decimal("averageScore") is { } score ? Math.Round((decimal)score / 10, 1) : null;
        details.SourceName = Source;
        details.SourceUrl = media.Text("siteUrl");
        return details;
    }

    private DiscoveryActorDto? ReadPerson(JsonElement person)
    {
        if (person.Text("id") is not { } id || person.Child("name")?.Text("full") is not { } name) return null;
        return new DiscoveryActorDto
        {
            ExternalId = id,
            ProviderId = Id,
            Name = name,
            Biography = CatalogText.FromHtml(person.Text("description")),
            PlaceOfBirth = person.Text("homeTown"),
            ProfileImageUrl = person.Child("image")?.Text("large"),
            Filmography = (person.Child("staffMedia") is { } works ? works.Items("nodes") : [])
                .Where(work => work.Flag("isAdult") != true && work.Text("format") is "MANGA" or "ONE_SHOT")
                .Select(ReadItem)
                .OfType<DiscoveryItemDto>()
                .ToList()
        };
    }

    private T? Fill<T>(T item, JsonElement media) where T : DiscoveryItemDto
    {
        var title = media.Child("title");
        if (media.Text("id") is not { } id || (title?.Text("english") ?? title?.Text("romaji")) is not { } name) return null;
        item.ExternalId = id;
        item.ProviderId = Id;
        item.Type = DiscoverySections.Comic;
        item.Title = name;
        item.Year = media.Child("startDate")?.Whole("year");
        item.PosterUrl = media.Child("coverImage")?.Text("large");
        item.Authors = (media.Child("staff") is { } staff ? staff.Items("edges") : [])
            .Where(edge => edge.Text("role") is { } role && AuthorRoles.Contains(role))
            .Select(edge => edge.Child("node"))
            .Where(node => node?.Child("name")?.Text("full") != null)
            .Select(node => new DiscoveryCreatorDto(node?.Child("name")?.Text("full") ?? string.Empty, node?.Text("id")))
            .DistinctBy(creator => creator.Name)
            .ToList();
        return item;
    }

    private static int? Number(string id) =>
        int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
}
