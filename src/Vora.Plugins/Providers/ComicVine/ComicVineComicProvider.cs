using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.ComicVine;

public sealed class ComicVineComicProvider : IComicMetadataProvider, IPluginConnectionTest
{
    public const string PluginId = "comicvine_comics";
    public const string HttpClientName = "ComicVine";
    public const string BaseUrl = "https://comicvine.gamespot.com/api/";
    public const string ApiKeySetting = "api_key";
    public const int PageSize = 100;
    public const int MaxPages = 50;
    private const string VolumeType = "4050";
    private const string IssueType = "4000";
    private const string VolumeFields = "aliases,count_of_issues,deck,description,id,image,name,publisher,site_detail_url,start_year";
    private const string IssueListFields = "cover_date,id,image,issue_number,name,store_date,volume";
    private const string IssueFields = "character_credits,cover_date,deck,description,id,image,issue_number,name,person_credits,site_detail_url,store_date,story_arc_credits,team_credits,volume";

    private const string PictureFields = "id,image,site_detail_url";
    private static readonly string[] NoPicture = ["blank.png", "img_broken.png"];

    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromMilliseconds(1100))
    {
        RequestsPerResource = 200,
        ResourceWindow = TimeSpan.FromHours(1),
        DefaultPause = TimeSpan.FromMinutes(15),
    });

    private readonly CatalogClient _client;

    public string Id => PluginId;
    public string Name => "Comic Vine";
    public string Version => "1.0.0";
    public string Description => "Series, issues, creators, characters, story arcs and covers for comics from Comic Vine, GameSpot's comics wiki. Needs your own free API key. Comic Vine answers 200 requests an hour for each kind of lookup, so a large library takes a while to fill in.";
    public bool IsSystemPlugin => true;
    public string Type => "ComicMetadata";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://comicvine.gamespot.com/api/";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.Comic];
    public CatalogCredit Credit { get; } = new("Data from Comic Vine", "https://comicvine.gamespot.com");

    public ComicVineComicProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<ComicVineComicProvider> logger)
        : this(httpClientFactory, scopeFactory, logger, SharedGate)
    {
    }

    internal ComicVineComicProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<ComicVineComicProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Name, HttpClientName, httpClientFactory, scopeFactory, logger, gate, Judge);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() =>
    [
        new PluginSettingDefinitionDto
        {
            Key = ApiKeySetting,
            Label = "API key",
            Type = "password",
            Required = true,
            Placeholder = "Paste your Comic Vine API key",
            Description = "Free. Sign in at https://comicvine.gamespot.com/api/ to see your own key. Comic Vine's terms: the key is for non-commercial use only, and pages that show its data link back to Comic Vine.",
        },
    ];

    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => await _client.SettingAsync(ApiKeySetting) != null;

    public async Task<CatalogAnswer<ComicSeriesMetadata>> FindSeriesAsync(ComicSeriesQuery query, CancellationToken cancellationToken = default)
    {
        foreach (var id in new[] { query.ProviderId, query.ComicVineId }.Select(ComicIds.Clean).OfType<string>().Distinct())
        {
            var byId = await GetAsync($"volume/{VolumeType}-{id}/", "volume", $"field_list={VolumeFields}", cancellationToken);
            if (byId.Status != CatalogStatus.NotFound) return byId.Map(json => json.Root.Child("results") is { } volume ? ReadSeries(volume) : null);
        }
        if (query.ProviderId != null) return CatalogAnswer<ComicSeriesMetadata>.NotFound();

        var found = await SearchSeriesAsync(query, cancellationToken);
        return found.Map(series => ComicMatcher.Pick(query, series));
    }

    public async Task<CatalogAnswer<IReadOnlyList<ComicSeriesMetadata>>> SearchSeriesAsync(ComicSeriesQuery query, CancellationToken cancellationToken = default)
    {
        var words = CatalogNames.SearchWords(query.Name);
        if (words.Length == 0) return CatalogAnswer<IReadOnlyList<ComicSeriesMetadata>>.NotFound();
        var answer = await GetAsync("search/", "search", $"resources=volume&limit={PageSize}&query={Uri.EscapeDataString(words)}&field_list={VolumeFields}", cancellationToken);
        return answer.Map(json => json.Root.Items("results").Select(ReadSeries).OfType<ComicSeriesMetadata>().ToList() is { Count: > 0 } series ? (IReadOnlyList<ComicSeriesMetadata>)series : null);
    }

    public async Task<CatalogAnswer<IReadOnlyList<ComicIssueSummary>>> GetSeriesIssuesAsync(string seriesProviderId, CancellationToken cancellationToken = default)
    {
        if (ComicIds.Clean(seriesProviderId) is not { } id) return CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.NotFound();
        var issues = new List<ComicIssueSummary>();
        for (var page = 0; page < MaxPages; page++)
        {
            var answer = await GetAsync("issues/", "issues", $"filter=volume:{id}&sort=cover_date:asc&limit={PageSize}&offset={page * PageSize}&field_list={IssueListFields}", cancellationToken);
            if (answer.Status == CatalogStatus.NotFound && page > 0) break;
            if (answer.Value == null) return answer.Without<CatalogJson, IReadOnlyList<ComicIssueSummary>>();
            var results = answer.Value.Root.Items("results").ToList();
            issues.AddRange(results.Select(ReadIssueSummary).OfType<ComicIssueSummary>());
            if (results.Count == 0 || (page + 1) * PageSize >= (answer.Value.Root.Whole("number_of_total_results") ?? 0)) break;
        }
        return issues.Count == 0
            ? CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.NotFound()
            : CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.Found(issues.DistinctBy(issue => issue.ProviderId).ToList());
    }

    public async Task<CatalogAnswer<ComicIssueMetadata>> FindIssueAsync(ComicIssueQuery query, CancellationToken cancellationToken = default)
    {
        foreach (var id in new[] { query.ProviderId, query.ComicVineId }.Select(ComicIds.Clean).OfType<string>().Distinct())
        {
            var byId = await GetIssueAsync(id, cancellationToken);
            if (byId.Status != CatalogStatus.NotFound) return byId;
        }
        if (query.ProviderId != null) return CatalogAnswer<ComicIssueMetadata>.NotFound();
        if (ComicIds.Clean(query.SeriesProviderId) is not { } seriesId || ComicMatcher.IssueNumber(query.Number) is not { } number) return CatalogAnswer<ComicIssueMetadata>.NotFound();

        var answer = await GetAsync("issues/", "issues", $"filter=volume:{seriesId},issue_number:{Uri.EscapeDataString(number)}&limit={PageSize}&field_list={IssueListFields}", cancellationToken);
        if (answer.Value == null) return answer.Without<CatalogJson, ComicIssueMetadata>();
        var matches = answer.Value.Root.Items("results")
            .Select(ReadIssueSummary)
            .OfType<ComicIssueSummary>()
            .Where(issue => string.Equals(ComicMatcher.IssueNumber(issue.Number), number, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        return matches.Count == 1 ? await GetIssueAsync(matches[0].ProviderId, cancellationToken) : CatalogAnswer<ComicIssueMetadata>.NotFound();
    }

    public int PicturesPerRequest => PageSize;

    public async Task<CatalogAnswer<IReadOnlyList<ComicPicture>>> GetPicturesAsync(ComicPictureKind kind, IReadOnlyList<string> providerIds, CancellationToken cancellationToken = default)
    {
        var ids = providerIds.Select(ComicIds.Clean).OfType<string>().Distinct().Take(PageSize).ToList();
        if (ids.Count == 0) return CatalogAnswer<IReadOnlyList<ComicPicture>>.NotFound();

        var (list, single, type) = kind switch
        {
            ComicPictureKind.StoryArc => ("story_arcs", "story_arc", "4045"),
            ComicPictureKind.Character => ("characters", "character", "4005"),
            ComicPictureKind.Team => ("teams", "team", "4060"),
            _ => ("people", "person", "4040"),
        };
        var answer = await GetAsync($"{list}/", list, $"filter=id:{string.Join("%7C", ids)}&limit={PageSize}&field_list={PictureFields}", cancellationToken);
        if (answer.Status == CatalogStatus.Unavailable) return answer.Without<CatalogJson, IReadOnlyList<ComicPicture>>();

        var found = (answer.Value?.Root.Items("results") ?? []).Select(ReadPicture).OfType<ComicPicture>().ToList();
        if (found.TrueForAll(picture => ids.Contains(picture.ProviderId)))
        {
            return CatalogAnswer<IReadOnlyList<ComicPicture>>.Found(ids.ConvertAll(id => found.Find(picture => picture.ProviderId == id) ?? new ComicPicture(id, null, null)));
        }

        var pictures = new List<ComicPicture>();
        foreach (var id in ids)
        {
            var one = await GetAsync($"{single}/{type}-{id}/", single, $"field_list={PictureFields}", cancellationToken);
            if (one.Status == CatalogStatus.Unavailable)
            {
                if (pictures.Count == 0) return one.Without<CatalogJson, IReadOnlyList<ComicPicture>>();
                break;
            }
            pictures.Add((one.Value?.Root.Child("results") is { } record ? ReadPicture(record) : null) ?? new ComicPicture(id, null, null));
        }
        return CatalogAnswer<IReadOnlyList<ComicPicture>>.Found(pictures);
    }

    public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
    {
        var key = settings.GetValueOrDefault(ApiKeySetting)?.Trim();
        return string.IsNullOrEmpty(key)
            ? Task.FromResult(PluginConnectionTestResult.Fail("Enter your Comic Vine API key first."))
            : _client.TestAsync(Request("volumes/", "volumes", "limit=1&field_list=id", key), cancellationToken);
    }

    internal static CatalogVerdict Judge(HttpStatusCode status, JsonElement? body) => body?.Whole("status_code") switch
    {
        1 => CatalogVerdict.Answered,
        100 => CatalogVerdict.Refused,
        101 => CatalogVerdict.NotFound,
        107 => CatalogVerdict.RateLimited,
        null when (int)status is >= 200 and < 300 => CatalogVerdict.Failed,
        null => CatalogClient.JudgeByStatus(status, body),
        _ => CatalogVerdict.Failed,
    };

    private async Task<CatalogAnswer<ComicIssueMetadata>> GetIssueAsync(string id, CancellationToken cancellationToken)
    {
        var answer = await GetAsync($"issue/{IssueType}-{id}/", "issue", $"field_list={IssueFields}", cancellationToken);
        return answer.Map(json => json.Root.Child("results") is { } issue ? ReadIssue(issue) : null);
    }

    private async Task<CatalogAnswer<CatalogJson>> GetAsync(string path, string resource, string parameters, CancellationToken cancellationToken) =>
        await _client.SettingAsync(ApiKeySetting) is { } key
            ? await _client.GetAsync(Request(path, resource, parameters, key), cancellationToken)
            : CatalogAnswer<CatalogJson>.Unavailable(CatalogProblem.NotConfigured);

    private static CatalogRequest Request(string path, string resource, string parameters, string key) =>
        new($"{BaseUrl}{path}?{parameters}&format=json&api_key={Uri.EscapeDataString(key)}", resource) { Credential = key };

    private static ComicSeriesMetadata? ReadSeries(JsonElement volume)
    {
        var id = volume.Text("id");
        var name = volume.Text("name");
        if (id == null || name == null) return null;
        return new ComicSeriesMetadata
        {
            ProviderId = id,
            ComicVineId = id,
            Name = name,
            OtherNames = (volume.Text("aliases") ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            YearBegan = volume.Whole("start_year"),
            Publisher = volume.Child("publisher")?.Text("name"),
            Description = Prose(volume),
            IssueCount = volume.Whole("count_of_issues"),
            CoverUrl = Cover(volume),
            PageUrl = volume.Text("site_detail_url"),
        };
    }

    private static ComicIssueSummary? ReadIssueSummary(JsonElement issue)
    {
        var id = issue.Text("id");
        if (id == null) return null;
        return new ComicIssueSummary
        {
            ProviderId = id,
            SeriesProviderId = issue.Child("volume")?.Text("id"),
            Number = issue.Text("issue_number") ?? string.Empty,
            Title = issue.Text("name"),
            CoverDate = issue.Date("cover_date"),
            StoreDate = issue.Date("store_date"),
            CoverUrl = Cover(issue),
        };
    }

    private static ComicIssueMetadata? ReadIssue(JsonElement issue)
    {
        var id = issue.Text("id");
        if (id == null) return null;
        return new ComicIssueMetadata
        {
            ProviderId = id,
            SeriesProviderId = issue.Child("volume")?.Text("id"),
            ComicVineId = id,
            Number = issue.Text("issue_number") ?? string.Empty,
            Title = issue.Text("name"),
            CoverDate = issue.Date("cover_date"),
            StoreDate = issue.Date("store_date"),
            Description = Prose(issue),
            Credits = issue.Items("person_credits")
                .Where(person => person.Text("name") != null)
                .Select(person => new ComicCredit(person.Text("name")!, person.Text("id"), (person.Text("role") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                .ToList(),
            Characters = ComicIds.References(issue, "character_credits"),
            Teams = ComicIds.References(issue, "team_credits"),
            StoryArcs = ComicIds.References(issue, "story_arc_credits"),
            CoverUrl = Cover(issue),
            PageUrl = issue.Text("site_detail_url"),
        };
    }

    private static ComicPicture? ReadPicture(JsonElement record) =>
        record.Text("id") is { } id ? new ComicPicture(id, Cover(record) is { } url && !NoPicture.Any(url.EndsWith) ? url : null, record.Text("site_detail_url")) : null;

    private static string? Prose(JsonElement record) => CatalogText.FromHtml(record.Text("description")) ?? CatalogText.FromHtml(record.Text("deck"));

    private static string? Cover(JsonElement record) => record.Child("image") is { } image ? image.Text("super_url") ?? image.Text("original_url") : null;
}
