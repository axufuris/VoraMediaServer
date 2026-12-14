using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.TheIntroDb;

public class TheIntroDbMarkerProvider : IMarkerProvider, IPluginConnectionTest
{
    public const string HttpClientName = "TheIntroDb";
    public const string PluginId = "theintrodb_markers";
    public const string BaseUrl = "https://api.theintrodb.org/v4/";

    public const string ApiKeySetting = "api_key";
    public const string MinimumConfidenceSetting = "min_confidence";
    public const string AllowSharingSetting = "allow_sharing";
    public const string ShareDetectedSetting = "share_detected";
    public const string PrioritySetting = "priority";
    public const string RefreshDaysSetting = "refresh_days";
    public const string SyncTimeSetting = "sync_time";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TheIntroDbMarkerProvider> _logger;

    public string Id => PluginId;
    public string Name => "TheIntroDB";
    public string Version => "1.0.0";
    public string Description => "Community intro, recap, credits and preview markers from TheIntroDB.org, looked up by TMDB, TVDB or IMDb id.";
    public bool IsSystemPlugin => true;
    public string Type => "SkipMarkers";
    public string DeveloperName => "TheIntroDB";
    public string DocumentationUrl => "https://theintrodb.org/docs";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Movie, LibraryKind.TvShow };
    public bool IsPaused => TheIntroDbRateGate.IsParked(DateTime.UtcNow);

    public TheIntroDbMarkerProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<TheIntroDbMarkerProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() =>
    [
        new PluginSettingDefinitionDto
        {
            Key = ApiKeySetting,
            Label = "API Key",
            Type = "password",
            Placeholder = "Optional",
            Description = "Optional for looking markers up, required for sharing. A key raises the limits from 30 to 120 requests per 10 seconds and from 5,000 to 100,000 lookups a day, and returns your own submissions while they wait for review. Create one at https://theintrodb.org.",
        },
        new PluginSettingDefinitionDto
        {
            Key = AllowSharingSetting,
            Label = "Allow sharing markers with this provider",
            Type = "boolean",
            DefaultValue = "false",
            Description = "Sends intros, recaps, credits and previews an admin edits by hand in Edit markers. Needs an API key.",
        },
        new PluginSettingDefinitionDto
        {
            Key = ShareDetectedSetting,
            Label = "Automatically share detected intros and credits",
            Type = "boolean",
            DefaultValue = "false",
            Description = "Also sends intros and credits this server found from chapters, audio fingerprints or silence and black frames. Only with sharing allowed.",
        },
        new PluginSettingDefinitionDto
        {
            Key = PrioritySetting,
            Label = "Provider priority",
            Type = "number",
            DefaultValue = "100",
            Description = "When several marker providers answer, the lower number is asked first and its markers win.",
        },
        new PluginSettingDefinitionDto
        {
            Key = MinimumConfidenceSetting,
            Label = "Minimum confidence to use markers (%)",
            Type = "number",
            DefaultValue = "0",
            Description = "Ignore markers TheIntroDB is less sure of, so another provider or this server's detection can take over. 0 uses all markers.",
        },
        new PluginSettingDefinitionDto
        {
            Key = RefreshDaysSetting,
            Label = "Refresh after (days)",
            Type = "number",
            DefaultValue = "30",
            Description = "How often the Sync online markers task asks again about a title, to pick up corrected submissions. 0 never asks again.",
        },
        new PluginSettingDefinitionDto
        {
            Key = SyncTimeSetting,
            Label = "Sync time",
            Type = "text",
            DefaultValue = "03:00",
            Placeholder = "03:00",
            Description = "When the daily Sync online markers task runs, in the server's schedule time zone. It fetches missing markers and shares markers waiting to be sent.",
        },
    ];

    public async Task<MarkerLookupResult> FindMarkersAsync(MarkerLookupQuery query, CancellationToken cancellationToken = default)
    {
        var address = TheIntroDbRequests.MediaAddress(query);
        if (address == null) return MarkerLookupResult.NotFound();
        if (TheIntroDbRateGate.IsParked(DateTime.UtcNow)) return MarkerLookupResult.Unavailable();

        var apiKey = await GetSettingAsync(ApiKeySetting);
        var minimumConfidence = ParsePercent(await GetSettingAsync(MinimumConfidenceSetting));

        try
        {
            await TheIntroDbRateGate.WaitTurnAsync(!string.IsNullOrWhiteSpace(apiKey), cancellationToken);
            using var client = CreateClient(apiKey);
            using var response = await client.GetAsync(address, cancellationToken);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var until = TheIntroDbRateGate.Park(response.Headers, DateTime.UtcNow);
                _logger.LogWarning("TheIntroDB is rate-limiting this server; no lookups until {Until} UTC.", until);
                return MarkerLookupResult.Unavailable();
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return MarkerLookupResult.NotFound();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("TheIntroDB lookup failed ({Status}) for {Address}.", (int)response.StatusCode, address);
                return MarkerLookupResult.Unavailable();
            }

            var body = await response.Content.ReadFromJsonAsync<TheIntroDbMediaResponse>(Json, cancellationToken);
            return MarkerLookupResult.Found(TheIntroDbRequests.Segments(body, minimumConfidence));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TheIntroDB lookup threw for {Address}.", address);
            return MarkerLookupResult.Unavailable();
        }
    }

    public async Task<MarkerSharing> GetSharingAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(await GetSettingAsync(ApiKeySetting))) return MarkerSharing.Off;
        if (!IsOn(await GetSettingAsync(AllowSharingSetting))) return MarkerSharing.Off;
        return IsOn(await GetSettingAsync(ShareDetectedSetting)) ? MarkerSharing.HandEditedAndDetected : MarkerSharing.HandEdited;
    }

    public async Task<MarkerShareStatus> ShareMarkerAsync(MarkerShareRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = await GetSettingAsync(ApiKeySetting);
        if (string.IsNullOrWhiteSpace(apiKey)) return MarkerShareStatus.Unavailable;

        var payload = TheIntroDbRequests.Submission(request);
        if (payload == null) return MarkerShareStatus.Refused;
        if (TheIntroDbRateGate.IsParked(DateTime.UtcNow)) return MarkerShareStatus.Unavailable;

        try
        {
            await TheIntroDbRateGate.WaitTurnAsync(authenticated: true, cancellationToken);
            using var client = CreateClient(apiKey);
            using var response = await client.PostAsJsonAsync("submit", payload, cancellationToken);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                TheIntroDbRateGate.Park(response.Headers, DateTime.UtcNow);
                return MarkerShareStatus.Unavailable;
            }

            if (response.IsSuccessStatusCode) return MarkerShareStatus.Shared;

            var reason = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity)
            {
                _logger.LogInformation("TheIntroDB refused a {Segment} submission ({Status}): {Reason}", payload.Segment, (int)response.StatusCode, Shorten(reason));
                return MarkerShareStatus.Refused;
            }

            _logger.LogWarning("TheIntroDB submission failed ({Status}): {Reason}", (int)response.StatusCode, Shorten(reason));
            return MarkerShareStatus.Unavailable;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TheIntroDB submission threw.");
            return MarkerShareStatus.Unavailable;
        }
    }

    public async Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
    {
        settings.TryGetValue(ApiKeySetting, out var apiKey);
        try
        {
            using var client = CreateClient(apiKey);
            using var response = await client.GetAsync("media?tmdb_id=1399&season=1&episode=1", cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return string.IsNullOrWhiteSpace(apiKey)
                    ? PluginConnectionTestResult.Ok("TheIntroDB answered. Without an API key lookups use the anonymous limits and nothing can be shared.")
                    : PluginConnectionTestResult.Ok("TheIntroDB answered and accepted the API key.");
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return PluginConnectionTestResult.Fail("TheIntroDB rejected the API key.");
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return PluginConnectionTestResult.Fail("TheIntroDB is rate-limiting this server right now. Try again later.");
            }
            return PluginConnectionTestResult.Fail($"TheIntroDB answered with HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex)
        {
            return PluginConnectionTestResult.Fail($"Could not reach TheIntroDB: {ex.Message}");
        }
    }

    private HttpClient CreateClient(string? apiKey)
    {
        var client = _httpClientFactory.CreateClient(HttpClientName);
        client.BaseAddress = new Uri(BaseUrl);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }
        return client;
    }

    private static bool IsOn(string? value) => string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private static double ParsePercent(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? Math.Clamp(parsed, 0, 100) : 0;

    private static string Shorten(string text) => text.Length > 300 ? text[..300] : text;

    private async Task<string?> GetSettingAsync(string key)
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>();
        return await settings.GetSettingAsync(PluginId, key);
    }
}

public class TheIntroDbMediaResponse
{
    public List<TheIntroDbSegment>? Intro { get; set; }
    public List<TheIntroDbSegment>? Recap { get; set; }
    public List<TheIntroDbSegment>? Credits { get; set; }
    public List<TheIntroDbSegment>? Preview { get; set; }
}

public class TheIntroDbSegment
{
    [JsonPropertyName("start_ms")]
    public long? StartMs { get; set; }

    [JsonPropertyName("end_ms")]
    public long? EndMs { get; set; }

    [JsonPropertyName("confidence")]
    public double? Confidence { get; set; }
}

public class TheIntroDbSubmission
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "movie";

    [JsonPropertyName("segment")]
    public string Segment { get; set; } = "intro";

    [JsonPropertyName("tvdb_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TvdbId { get; set; }

    [JsonPropertyName("tmdb_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TmdbId { get; set; }

    [JsonPropertyName("imdb_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ImdbId { get; set; }

    [JsonPropertyName("season")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Season { get; set; }

    [JsonPropertyName("episode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Episode { get; set; }

    [JsonPropertyName("tvdb_episode_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TvdbEpisodeId { get; set; }

    [JsonPropertyName("video_duration_ms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? VideoDurationMs { get; set; }

    [JsonPropertyName("start_ms")]
    public long? StartMs { get; set; }

    [JsonPropertyName("end_ms")]
    public long? EndMs { get; set; }
}
