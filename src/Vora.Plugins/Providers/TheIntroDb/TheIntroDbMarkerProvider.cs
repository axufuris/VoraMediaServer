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

public class TheIntroDbMarkerProvider : IMarkerProvider, IMarkerSharing, IPluginConnectionTest
{
    public const string HttpClientName = "TheIntroDb";
    public const string PluginId = "theintrodb_markers";
    public const string BaseUrl = "https://api.theintrodb.org/v4/";

    public const string ApiKeySetting = "api_key";
    public const string MinimumConfidenceSetting = "min_confidence";
    public const string AllowSharingSetting = "allow_sharing";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TheIntroDbMarkerProvider> _logger;

    public string Id => PluginId;
    public string Name => "TheIntroDB";
    public string Version => "1.0.0";
    public string Description => "Community intro, recap, credits and preview markers from TheIntroDB.org, looked up by TMDB, TVDB or IMDb id. Used only by libraries whose Marker source in Manage Library is set to an online choice, which new movie and TV libraries start on. A lookup sends the title's ids, season and episode numbers and the file's length, never file names.";
    public bool IsSystemPlugin => true;
    public string Type => "SkipMarkers";
    public string DeveloperName => "TheIntroDB";
    public string DocumentationUrl => "https://theintrodb.org/docs";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Movie, LibraryKind.TvShow };
    public bool IsPaused => TheIntroDbRateGate.IsParked(DateTime.UtcNow) || TheIntroDbRateGate.HasRefusedKey;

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
            Description = "Optional for looking markers up, required for sharing. Without a key TheIntroDB answers 30 requests every 10 seconds and 2,000 title lookups a day; a key raises both and returns your own submissions while they wait for review. Create one at https://theintrodb.org.",
        },
        new PluginSettingDefinitionDto
        {
            Key = AllowSharingSetting,
            Label = "Allow sharing markers with this provider",
            Type = "boolean",
            DefaultValue = "false",
            Description = "Sends the intros, recaps, credits and previews you correct by hand in Edit markers, in libraries whose markers come online, so other servers get them too. Each goes with the title's TMDB, TVDB or IMDb id, its season and episode numbers and the file's length. Markers this server finds are never sent. Needs an API key.",
        },
        new PluginSettingDefinitionDto
        {
            Key = MinimumConfidenceSetting,
            Label = "Minimum confidence to use markers (%)",
            Type = "number",
            DefaultValue = "0",
            Description = "Ignore markers TheIntroDB is less sure of, so another provider or this server's detection can take over. 0 uses all markers.",
        },
    ];

    public async Task<MarkerLookupResult> FindMarkersAsync(MarkerLookupQuery query, CancellationToken cancellationToken = default)
    {
        var address = TheIntroDbRequests.MediaAddress(query);
        if (address == null) return MarkerLookupResult.NotFound();
        if (TheIntroDbRateGate.IsParked(DateTime.UtcNow)) return MarkerLookupResult.Unavailable();

        var settings = await GetSettingsAsync(ApiKeySetting, MinimumConfidenceSetting);
        var apiKey = settings[0];
        var minimumConfidence = ParsePercent(settings[1]);
        if (TheIntroDbRateGate.IsRefused(apiKey)) return MarkerLookupResult.Unavailable();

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

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                TheIntroDbRateGate.RefuseKey(apiKey);
                _logger.LogWarning("TheIntroDB refused this server's {Credential} ({Status}); no lookups until the API key is changed on the Plugins page.",
                    string.IsNullOrWhiteSpace(apiKey) ? "anonymous requests" : "API key", (int)response.StatusCode);
                return MarkerLookupResult.Unavailable();
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
                TheIntroDbRateGate.Answered();
                return MarkerLookupResult.NotFound();
            }

            if (!response.IsSuccessStatusCode)
            {
                Failed($"HTTP {(int)response.StatusCode}", null);
                return MarkerLookupResult.Unavailable();
            }

            var body = await response.Content.ReadFromJsonAsync<TheIntroDbMediaResponse>(Json, cancellationToken);
            TheIntroDbRateGate.Answered();
            return MarkerLookupResult.Found(TheIntroDbRequests.Segments(body, minimumConfidence));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Failed(ex.GetType().Name, ex);
            return MarkerLookupResult.Unavailable();
        }
    }

    public async Task<bool> IsSharingAsync(CancellationToken cancellationToken = default)
    {
        var settings = await GetSettingsAsync(AllowSharingSetting, ApiKeySetting);
        return IsOn(settings[0]) && !string.IsNullOrWhiteSpace(settings[1]);
    }

    public async Task<MarkerShareStatus> ShareMarkerAsync(MarkerShareRequest request, CancellationToken cancellationToken = default)
    {
        var apiKey = (await GetSettingsAsync(ApiKeySetting))[0];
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

            if (response.IsSuccessStatusCode)
            {
                TheIntroDbRateGate.Answered();
                return MarkerShareStatus.Shared;
            }

            var reason = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _logger.LogWarning("TheIntroDB refused this server's API key for sharing ({Status}): {Reason}", (int)response.StatusCode, Shorten(reason));
                return MarkerShareStatus.Unavailable;
            }
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity)
            {
                _logger.LogInformation("TheIntroDB refused a {Segment} submission ({Status}): {Reason}", payload.Segment, (int)response.StatusCode, Shorten(reason));
                return MarkerShareStatus.Refused;
            }

            _logger.LogWarning("TheIntroDB submission failed ({Status}): {Reason}", (int)response.StatusCode, Shorten(reason));
            TheIntroDbRateGate.Failed(DateTime.UtcNow);
            return MarkerShareStatus.Unavailable;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "TheIntroDB submission threw.");
            TheIntroDbRateGate.Failed(DateTime.UtcNow);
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

            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound)
            {
                TheIntroDbRateGate.Recovered();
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

    private void Failed(string reason, Exception? ex)
    {
        if (TheIntroDbRateGate.Failed(DateTime.UtcNow) is { } until)
        {
            _logger.LogWarning(ex, "TheIntroDB failed {Count} lookups in a row (last: {Reason}); no lookups until {Until} UTC.", TheIntroDbRateGate.FailuresBeforePark, reason, until);
            return;
        }
        _logger.LogInformation("TheIntroDB lookup failed: {Reason}.", ex?.Message ?? reason);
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

    private async Task<string?[]> GetSettingsAsync(params string[] keys)
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>();
        var values = new string?[keys.Length];
        for (var i = 0; i < keys.Length; i++) values[i] = await settings.GetSettingAsync(PluginId, keys[i]);
        return values;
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
