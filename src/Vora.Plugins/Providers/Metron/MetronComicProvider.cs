using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.Metron;

public sealed partial class MetronComicProvider : IComicMetadataProvider, IPluginConnectionTest
{
    public const string PluginId = "metron_comics";
    public const string HttpClientName = "Metron";
    public const string BaseUrl = "https://metron.cloud/api/";
    public const string ApiTokenSetting = "api_token";
    public const int MaxPages = 50;
    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromSeconds(3)));

    private readonly CatalogClient _client;

    public string Id => PluginId;
    public string Name => "Metron";
    public string Version => "1.0.0";
    public string Description => "Series, issues, creators, characters, story arcs, covers and age ratings for comics from Metron, a community-run comic database. Needs a free metron.cloud account. Metron answers about 20 requests a minute and 5,000 a day, so a large library takes a while to fill in.";
    public bool IsSystemPlugin => true;
    public string Type => "ComicMetadata";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://metron.cloud";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Comic];
    public CatalogCredit Credit { get; } = new("Data from Metron (CC BY-SA 4.0)", "https://metron.cloud");

    public MetronComicProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<MetronComicProvider> logger)
        : this(httpClientFactory, scopeFactory, logger, SharedGate)
    {
    }

    internal MetronComicProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<MetronComicProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Name, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() =>
    [
        new PluginSettingDefinitionDto
        {
            Key = ApiTokenSetting,
            Label = "API token",
            Type = "password",
            Required = true,
            Placeholder = "Paste your Metron API token",
            Description = "Free. Create an account at https://metron.cloud, open your account page and add a token under API Tokens. Metron's data is shared under CC BY-SA 4.0.",
        },
    ];

    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => await _client.SettingAsync(ApiTokenSetting) != null;

    public async Task<CatalogAnswer<ComicSeriesMetadata>> FindSeriesAsync(ComicSeriesQuery query, CancellationToken cancellationToken = default)
    {
        if (query.ProviderId != null) return await GetSeriesAsync(query.ProviderId, cancellationToken);

        if (ComicIds.Clean(query.ComicVineId) is { } comicVineId)
        {
            var byId = await ListSeriesAsync($"cv_id={comicVineId}", cancellationToken);
            if (byId.Status == CatalogStatus.Unavailable) return byId.Without<IReadOnlyList<ComicSeriesMetadata>, ComicSeriesMetadata>();
            if (byId.Value is { Count: > 0 } known) return await GetSeriesAsync(known[0].ProviderId, cancellationToken);
        }

        var words = CatalogNames.SearchWords(query.Name);
        if (words.Length == 0) return CatalogAnswer<ComicSeriesMetadata>.NotFound();

        var filters = new List<string>();
        if (query.YearBegan is { } year) filters.Add($"q={Uri.EscapeDataString(words)}&year_began={year}");
        filters.Add($"q={Uri.EscapeDataString(words)}");
        foreach (var filter in filters)
        {
            var found = await ListSeriesAsync(filter, cancellationToken);
            if (found.Status == CatalogStatus.Unavailable) return found.Without<IReadOnlyList<ComicSeriesMetadata>, ComicSeriesMetadata>();
            if (found.Value != null && ComicMatcher.Pick(query, found.Value) is { } match) return await GetSeriesAsync(match.ProviderId, cancellationToken);
        }
        return CatalogAnswer<ComicSeriesMetadata>.NotFound();
    }

    public Task<CatalogAnswer<IReadOnlyList<ComicSeriesMetadata>>> SearchSeriesAsync(ComicSeriesQuery query, CancellationToken cancellationToken = default)
    {
        var words = CatalogNames.SearchWords(query.Name);
        if (words.Length == 0) return Task.FromResult(CatalogAnswer<IReadOnlyList<ComicSeriesMetadata>>.NotFound());
        var filter = $"q={Uri.EscapeDataString(words)}";
        if (query.YearBegan is { } year) filter += $"&year_began={year}";
        return ListSeriesAsync(filter, cancellationToken);
    }

    public async Task<CatalogAnswer<IReadOnlyList<ComicIssueSummary>>> GetSeriesIssuesAsync(string seriesProviderId, CancellationToken cancellationToken = default)
    {
        if (ComicIds.Clean(seriesProviderId) is not { } id) return CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.NotFound();
        var issues = new List<ComicIssueSummary>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var answer = await GetAsync($"series/{id}/issue_list/?page={page}", cancellationToken);
            if (answer.Status == CatalogStatus.NotFound && page > 1) break;
            if (answer.Value == null) return answer.Without<CatalogJson, IReadOnlyList<ComicIssueSummary>>();
            issues.AddRange(answer.Value.Root.Items("results").Select(ReadIssueSummary).OfType<ComicIssueSummary>().Select(issue => issue with { SeriesProviderId = issue.SeriesProviderId ?? id }));
            if (answer.Value.Root.Text("next") == null) break;
        }
        return CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.Found(issues.DistinctBy(issue => issue.ProviderId).ToList());
    }

    public async Task<CatalogAnswer<ComicIssueMetadata>> FindIssueAsync(ComicIssueQuery query, CancellationToken cancellationToken = default)
    {
        if (query.ProviderId != null) return await GetIssueAsync(query.ProviderId, cancellationToken);

        var filters = new List<string>();
        if (ComicIds.Clean(query.ComicVineId) is { } comicVineId) filters.Add($"cv_id={comicVineId}");
        if (ComicIds.Clean(query.SeriesProviderId) is { } seriesId && ComicMatcher.IssueNumber(query.Number) is { } number)
        {
            filters.Add($"series_id={seriesId}&number={Uri.EscapeDataString(number)}");
        }
        foreach (var filter in filters)
        {
            var answer = await GetAsync($"issue/?{filter}", cancellationToken);
            if (answer.Status == CatalogStatus.Unavailable) return answer.Without<CatalogJson, ComicIssueMetadata>();
            var ids = answer.Value?.Root.Items("results").Select(issue => issue.Text("id")).OfType<string>().Take(2).ToList();
            if (ids is { Count: 1 }) return await GetIssueAsync(ids[0], cancellationToken);
        }
        return CatalogAnswer<ComicIssueMetadata>.NotFound();
    }

    public async Task<CatalogAnswer<IReadOnlyList<ComicPicture>>> GetPicturesAsync(ComicPictureKind kind, IReadOnlyList<string> providerIds, CancellationToken cancellationToken = default)
    {
        var resource = kind switch
        {
            ComicPictureKind.StoryArc => "arc",
            ComicPictureKind.Character => "character",
            ComicPictureKind.Team => "team",
            _ => "creator",
        };
        if (providerIds.Select(ComicIds.Clean).OfType<string>().FirstOrDefault() is not { } id) return CatalogAnswer<IReadOnlyList<ComicPicture>>.NotFound();
        var answer = await GetAsync($"{resource}/{id}/", cancellationToken);
        return answer.Map(json => (IReadOnlyList<ComicPicture>)[new ComicPicture(id, json.Root.Text("image"), json.Root.Text("resource_url"))]);
    }

    public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
    {
        var token = settings.GetValueOrDefault(ApiTokenSetting)?.Trim();
        return string.IsNullOrEmpty(token)
            ? Task.FromResult(PluginConnectionTestResult.Fail("Enter your Metron API token first."))
            : _client.TestAsync(Request("series_type/", token), cancellationToken);
    }

    private async Task<CatalogAnswer<IReadOnlyList<ComicSeriesMetadata>>> ListSeriesAsync(string filter, CancellationToken cancellationToken)
    {
        var answer = await GetAsync($"series/?{filter}", cancellationToken);
        return answer.Map(json => json.Root.Items("results").Select(ReadSeries).OfType<ComicSeriesMetadata>().ToList() is { Count: > 0 } series ? (IReadOnlyList<ComicSeriesMetadata>)series : null);
    }

    private async Task<CatalogAnswer<ComicSeriesMetadata>> GetSeriesAsync(string providerId, CancellationToken cancellationToken)
    {
        if (ComicIds.Clean(providerId) is not { } id) return CatalogAnswer<ComicSeriesMetadata>.NotFound();
        var answer = await GetAsync($"series/{id}/", cancellationToken);
        return answer.Map(json => ReadSeries(json.Root));
    }

    private async Task<CatalogAnswer<ComicIssueMetadata>> GetIssueAsync(string providerId, CancellationToken cancellationToken)
    {
        if (ComicIds.Clean(providerId) is not { } id) return CatalogAnswer<ComicIssueMetadata>.NotFound();
        var answer = await GetAsync($"issue/{id}/", cancellationToken);
        return answer.Map(json => ReadIssue(json.Root));
    }

    private async Task<CatalogAnswer<CatalogJson>> GetAsync(string path, CancellationToken cancellationToken) =>
        await _client.SettingAsync(ApiTokenSetting) is { } token
            ? await _client.GetAsync(Request(path, token), cancellationToken)
            : CatalogAnswer<CatalogJson>.Unavailable(CatalogProblem.NotConfigured);

    private static CatalogRequest Request(string path, string token) => new(BaseUrl + path, "metron")
    {
        Credential = token,
        Prepare = message => message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token),
    };

    private static ComicSeriesMetadata? ReadSeries(JsonElement series)
    {
        var id = series.Text("id");
        var name = series.Text("name") ?? (series.Text("series") is { } shown ? YearAtEnd().Replace(shown, string.Empty) : null);
        if (id == null || string.IsNullOrEmpty(name)) return null;
        return new ComicSeriesMetadata
        {
            ProviderId = id,
            ComicVineId = series.Text("cv_id"),
            GrandComicsDatabaseId = series.Text("gcd_id"),
            Name = name,
            SortName = series.Text("sort_name"),
            OtherNames = series.Texts("alt_names").ToList(),
            Volume = series.Whole("volume"),
            YearBegan = series.Whole("year_began"),
            YearEnded = series.Whole("year_end"),
            Publisher = series.Child("publisher")?.Text("name"),
            Imprint = series.Child("imprint")?.Text("name"),
            SeriesType = series.Child("series_type")?.Text("name"),
            Status = series.Text("status"),
            Language = series.Text("language"),
            Description = CatalogText.Tidy(series.Text("desc")),
            Genres = series.Items("genres").Select(genre => genre.Text("name")).OfType<string>().ToList(),
            IssueCount = series.Whole("issue_count"),
            PageUrl = series.Text("resource_url"),
            TextSources = TextSources(series),
        };
    }

    private static ComicIssueSummary? ReadIssueSummary(JsonElement issue)
    {
        var id = issue.Text("id");
        if (id == null) return null;
        return new ComicIssueSummary
        {
            ProviderId = id,
            SeriesProviderId = issue.Child("series")?.Text("id"),
            Number = issue.Text("number") ?? string.Empty,
            CoverDate = issue.Date("cover_date"),
            StoreDate = issue.Date("store_date"),
            CoverUrl = issue.Text("image"),
        };
    }

    private static ComicIssueMetadata? ReadIssue(JsonElement issue)
    {
        var id = issue.Text("id");
        if (id == null) return null;
        var stories = issue.Texts("name").ToList();
        var rating = issue.Child("rating")?.Text("name");
        return new ComicIssueMetadata
        {
            ProviderId = id,
            SeriesProviderId = issue.Child("series")?.Text("id"),
            ComicVineId = issue.Text("cv_id"),
            GrandComicsDatabaseId = issue.Text("gcd_id"),
            Number = issue.Text("number") ?? string.Empty,
            Title = issue.Text("title") ?? stories.FirstOrDefault(),
            StoryTitles = stories,
            CoverDate = issue.Date("cover_date"),
            StoreDate = issue.Date("store_date"),
            Description = CatalogText.Tidy(issue.Text("desc")),
            AgeRating = string.Equals(rating, "Unknown", StringComparison.OrdinalIgnoreCase) ? null : rating,
            PageCount = issue.Whole("page") ?? issue.Whole("page_count"),
            Isbn = issue.Text("isbn"),
            Upc = issue.Text("upc"),
            Credits = issue.Items("credits")
                .Where(credit => credit.Text("creator") != null)
                .Select(credit => new ComicCredit(credit.Text("creator")!, credit.Text("id"), credit.Items("role").Select(role => role.Text("name")).OfType<string>().ToList()))
                .ToList(),
            Characters = ComicIds.References(issue, "characters"),
            Teams = ComicIds.References(issue, "teams"),
            StoryArcs = ComicIds.References(issue, "arcs"),
            CoverUrl = issue.Text("image"),
            PageUrl = issue.Text("resource_url"),
            TextSources = TextSources(issue),
        };
    }

    private static List<CatalogCredit> TextSources(JsonElement record) =>
        record.Items("attribution")
            .Where(source => source.Text("source") != null && source.Text("url") != null)
            .Select(source => new CatalogCredit(source.Text("source")!, source.Text("url")!))
            .ToList();

    [GeneratedRegex(@"\s*\([0-9]{4}\)\z")]
    private static partial Regex YearAtEnd();
}
