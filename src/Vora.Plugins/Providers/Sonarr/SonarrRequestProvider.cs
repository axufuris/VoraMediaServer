using System.Net.Http;
using System.Text.Json;
using System.Text;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.Sonarr;

public class SonarrRequestProvider : IRequestProvider
{
    private readonly HttpClient _httpClient;

    public string Id => "sonarr_requester";
    public string Name => "Sonarr";
    public string ProviderName => "Sonarr";
    public string Version => "1.0.0";
    public string Description => "Sends TV show requests directly to Sonarr.";
    public bool IsSystemPlugin => true;
    public string Type => "Request";
    public string ExternalConfigurationHint => "Add your Sonarr connection under Requests → Request Servers. This plugin only enables the integration.";
    public string[] SupportedMediaTypes => new[] { "TvShow" };
    public int DefaultPort => 8989;

    public SonarrRequestProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => new List<PluginSettingDefinitionDto>();

    private HttpClient CreateClient(string host, int port, bool useSsl, string urlBase, string apiKey)
    {
        var protocol = useSsl ? "https" : "http";
        var baseUrl = $"{protocol}://{host}:{port}/{urlBase.Trim('/')}";
        if (!baseUrl.EndsWith("/")) baseUrl += "/";

        var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    public async Task<IEnumerable<ProviderOptionDto>> GetQualityProfilesAsync(string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var client = CreateClient(host, port, useSsl, urlBase, apiKey);
        var response = await client.GetAsync("api/v3/qualityprofile", cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Provider returned {response.StatusCode} for Quality Profiles");

        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        var profiles = JsonSerializer.Deserialize<JsonElement>(content);

        return profiles.EnumerateArray().Select(p => new ProviderOptionDto
        {
            Id = p.GetProperty("id").GetInt32().ToString(),
            Name = p.GetProperty("name").GetString() ?? "Unknown"
        });
    }

    public async Task<IEnumerable<ProviderOptionDto>> GetRootFoldersAsync(string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var client = CreateClient(host, port, useSsl, urlBase, apiKey);
        var response = await client.GetAsync("api/v3/rootfolder", cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Provider returned {response.StatusCode} for Root Folders");

        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        var folders = JsonSerializer.Deserialize<JsonElement>(content);

        return folders.EnumerateArray().Select(p => new ProviderOptionDto
        {
            Id = p.GetProperty("path").GetString() ?? "",
            Name = p.GetProperty("path").GetString() ?? ""
        });
    }

    public async Task<bool> HasTitleAsync(string tmdbId, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var client = CreateClient(host, port, useSsl, urlBase, apiKey);
        var response = await client.GetAsync($"api/v3/series/lookup?term=tmdb:{Uri.EscapeDataString(tmdbId)}", cancellationToken);
        if (!response.IsSuccessStatusCode) return false;

        var matches = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(cancellationToken));
        return matches.ValueKind == JsonValueKind.Array && matches.GetArrayLength() > 0 && IsInSonarr(matches[0]);
    }

    public async Task<IReadOnlyList<SeasonHoldingDto>?> GetSeasonHoldingsAsync(string tmdbId, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var client = CreateClient(host, port, useSsl, urlBase, apiKey);
        var lookup = await client.GetAsync($"api/v3/series/lookup?term=tmdb:{Uri.EscapeDataString(tmdbId)}", cancellationToken);
        if (!lookup.IsSuccessStatusCode) return null;

        var matches = JsonSerializer.Deserialize<JsonElement>(await lookup.Content.ReadAsStringAsync(cancellationToken));
        if (matches.ValueKind != JsonValueKind.Array || matches.GetArrayLength() == 0 || !IsInSonarr(matches[0])) return [];

        var seriesId = matches[0].GetProperty("id").GetInt32();
        var episodesResponse = await client.GetAsync($"api/v3/episode?seriesId={seriesId}", cancellationToken);
        if (!episodesResponse.IsSuccessStatusCode) return null;
        var episodes = JsonSerializer.Deserialize<JsonElement>(await episodesResponse.Content.ReadAsStringAsync(cancellationToken));

        var queueResponse = await client.GetAsync($"api/v3/queue?seriesIds={seriesId}&pageSize=1000", cancellationToken);
        var queued = new HashSet<int>();
        if (queueResponse.IsSuccessStatusCode)
        {
            var queue = JsonSerializer.Deserialize<JsonElement>(await queueResponse.Content.ReadAsStringAsync(cancellationToken));
            if (queue.ValueKind == JsonValueKind.Object && queue.TryGetProperty("records", out var records) && records.ValueKind == JsonValueKind.Array)
            {
                foreach (var record in records.EnumerateArray())
                {
                    if (record.TryGetProperty("episodeId", out var episodeId) && episodeId.ValueKind == JsonValueKind.Number) queued.Add(episodeId.GetInt32());
                }
            }
        }

        return SeasonHoldings(episodes, queued);
    }

    internal static IReadOnlyList<SeasonHoldingDto> SeasonHoldings(JsonElement episodes, IReadOnlySet<int> queuedEpisodeIds)
    {
        var seasons = new SortedDictionary<int, SeasonHoldingDto>();
        if (episodes.ValueKind != JsonValueKind.Array) return [];

        foreach (var episode in episodes.EnumerateArray())
        {
            if (!episode.TryGetProperty("seasonNumber", out var seasonNumber) || seasonNumber.ValueKind != JsonValueKind.Number) continue;
            var number = seasonNumber.GetInt32();
            if (!seasons.TryGetValue(number, out var season))
            {
                season = new SeasonHoldingDto { SeasonNumber = number };
                seasons[number] = season;
            }

            var hasFile = episode.TryGetProperty("hasFile", out var file) && file.ValueKind == JsonValueKind.True;
            var id = episode.TryGetProperty("id", out var idValue) && idValue.ValueKind == JsonValueKind.Number ? idValue.GetInt32() : 0;
            if (hasFile) season.DownloadedEpisodes++;
            else if (queuedEpisodeIds.Contains(id)) season.QueuedEpisodes++;
        }

        return seasons.Values.ToList();
    }

    private static bool IsInSonarr(JsonElement series) =>
        series.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.GetInt32() > 0;

    public async Task<bool> SubmitRequestAsync(string tmdbId, string title, string host, int port, bool useSsl, string urlBase, string apiKey, string providerSettingsJson, CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<JsonElement>(providerSettingsJson);

            int qualityProfileId = settings.TryGetProperty("qualityProfileId", out var qp) ? qp.GetInt32() : 1;
            string rootFolderPath = settings.TryGetProperty("rootFolderPath", out var rf) ? rf.GetString() ?? "" : "";
            string seriesType = settings.TryGetProperty("seriesType", out var st) ? st.GetString() ?? "standard" : "standard";
            bool seasonFolder = settings.TryGetProperty("seasonFolders", out var sf) ? sf.GetBoolean() : true;
            bool searchOnAdd = settings.TryGetProperty("searchOnAdd", out var search) ? search.GetBoolean() : true;

            var client = CreateClient(host, port, useSsl, urlBase, apiKey);

            var lookupResponse = await client.GetAsync($"api/v3/series/lookup?term=tmdb:{tmdbId}", cancellationToken);
            if (!lookupResponse.IsSuccessStatusCode) return false;

            var lookupContent = await lookupResponse.Content.ReadAsStringAsync(cancellationToken);
            var lookupResult = JsonSerializer.Deserialize<JsonElement>(lookupContent);

            if (lookupResult.ValueKind != JsonValueKind.Array || lookupResult.GetArrayLength() == 0) return false;

            var seriesMatch = lookupResult[0];
            if (IsInSonarr(seriesMatch)) return true;
            int tvdbId = seriesMatch.GetProperty("tvdbId").GetInt32();

            var payload = new
            {
                title = title,
                tvdbId = tvdbId,
                qualityProfileId = qualityProfileId,
                rootFolderPath = rootFolderPath,
                seriesType = seriesType,
                seasonFolder = seasonFolder,
                monitored = true,
                addOptions = new
                {
                    searchForMissingEpisodes = searchOnAdd,
                    searchForCutoffUnmetEpisodes = false
                }
            };

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await client.PostAsync("api/v3/series", content, cancellationToken);
            if (response.IsSuccessStatusCode) return true;

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return response.StatusCode == System.Net.HttpStatusCode.BadRequest && body.Contains("SeriesExistsValidator", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
