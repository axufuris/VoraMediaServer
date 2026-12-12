using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.LastFm;

public class LastFmListeningDataProvider : IWebAuthScrobblingProvider, IArtistPopularityProvider, ISimilarArtistProvider, IPluginConnectionTest
{
    public const string PluginId = "lastfm_listening";
    public const string Source = "LastFm";
    public const string HttpClientName = "LastFmHttpClient";
    public const string ProRequiredProblem = "Last.fm needs a Pro subscription for this API key.";
    private const string BaseUrl = "https://ws.audioscrobbler.com/2.0/";
    private const string AuthUrlTemplate = "https://www.last.fm/api/auth/?api_key={0}&token={1}";
    private const int LastFmErrorInvalidParameters = 6;
    private const int LastFmErrorProRequired = 33;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly LastFmProGate _proGate;
    private readonly ILogger<LastFmListeningDataProvider> _logger;

    public string Id => PluginId;
    public string Name => "Last.fm";
    public string ProviderName => "Last.fm";
    public string Version => "2.0.0";
    public string Description => "Optional. Scrobbles plays to Last.fm for profiles that link an account, and fills in popularity where ListenBrainz has none. Last.fm now asks for a paid Pro subscription to create or keep an API key: a key without Pro can still scrobble, and Vora uses ListenBrainz and MusicBrainz for everything else.";
    public bool IsSystemPlugin => true;
    public string Type => "ListeningData";
    public string DeveloperName => "Andy Xufuris";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Music };
    public string PopularitySource => Source;
    public string SimilaritySource => "lastfm";

    public LastFmListeningDataProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, LastFmProGate proGate, ILogger<LastFmListeningDataProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
        _proGate = proGate;
        _logger = logger;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions()
    {
        return new List<PluginSettingDefinitionDto>
        {
            new PluginSettingDefinitionDto
            {
                Key = "api_key",
                Label = "Last.fm API Key",
                Type = "password",
                DefaultValue = string.Empty,
                Required = false,
                Placeholder = "Paste your Last.fm API key",
                Description = "Only needed to scrobble to Last.fm. Last.fm now asks for a paid Pro subscription to create an API key (https://www.last.fm/api/account/create). A key made before that still scrobbles without Pro; popularity and similar artists come from ListenBrainz either way."
            },
            new PluginSettingDefinitionDto
            {
                Key = "api_secret",
                Label = "Last.fm API Secret",
                Type = "password",
                DefaultValue = string.Empty,
                Required = false,
                Placeholder = "Paste your Last.fm shared secret",
                Description = "The Shared Secret Last.fm shows beside your API key. Scrobbling and Now Playing need both."
            }
        };
    }

    public async Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default)
    {
        if (!settings.TryGetValue("api_key", out var apiKey) || string.IsNullOrWhiteSpace(apiKey))
        {
            return PluginConnectionTestResult.Fail("Enter an API key first.");
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);
        var response = await client.GetAsync($"{BaseUrl}?method=auth.getToken&api_key={Uri.EscapeDataString(apiKey.Trim())}&format=json", cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode && !body.Contains("\"error\"", StringComparison.OrdinalIgnoreCase))
        {
            return PluginConnectionTestResult.Ok("Last.fm accepted the API key. Without a Pro subscription it can scrobble, but not look up popularity.");
        }
        return PluginConnectionTestResult.Fail("Last.fm rejected the API key.");
    }

    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken)
    {
        var (key, _) = await GetCredentialsAsync();
        return key != null;
    }

    private async Task<(string? Key, string? Secret)> GetCredentialsAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IPluginSettingsProvider>();
        var key = await settings.GetSettingAsync(Id, "api_key");
        var secret = await settings.GetSettingAsync(Id, "api_secret");
        return (string.IsNullOrWhiteSpace(key) ? null : key.Trim(), string.IsNullOrWhiteSpace(secret) ? null : secret.Trim());
    }

    public async Task<string?> GetAuthTokenAsync(CancellationToken cancellationToken)
    {
        var (apiKey, apiSecret) = await GetCredentialsAsync();
        if (apiKey == null || apiSecret == null) return null;

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["api_key"] = apiKey,
            ["method"] = "auth.getToken"
        };
        Sign(parameters, apiSecret);

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(BaseUrl + "?" + ToQuery(parameters) + "&format=json", cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Last.fm auth.getToken failed");
            return null;
        }
    }

    public async Task<string> BuildAuthUrlAsync(string token, CancellationToken cancellationToken)
    {
        var (apiKey, _) = await GetCredentialsAsync();
        if (apiKey == null) return string.Empty;
        return string.Format(AuthUrlTemplate, Uri.EscapeDataString(apiKey), Uri.EscapeDataString(token));
    }

    public async Task<ListeningSession?> ExchangeTokenForSessionAsync(string token, CancellationToken cancellationToken)
    {
        var (apiKey, apiSecret) = await GetCredentialsAsync();
        if (apiKey == null || apiSecret == null) return null;

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["api_key"] = apiKey,
            ["method"] = "auth.getSession",
            ["token"] = token
        };
        Sign(parameters, apiSecret);

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(BaseUrl + "?" + ToQuery(parameters) + "&format=json", cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("session", out var session)) return null;
            var sk = session.TryGetProperty("key", out var skEl) ? skEl.GetString() : null;
            var name = session.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
            if (string.IsNullOrEmpty(sk) || string.IsNullOrEmpty(name)) return null;
            return new ListeningSession { SessionKey = sk, Username = name };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Last.fm auth.getSession failed");
            return null;
        }
    }

    public async Task<bool> ScrobbleAsync(string credential, ScrobbleTrack track, DateTime playedAt, CancellationToken cancellationToken)
    {
        var (apiKey, apiSecret) = await GetCredentialsAsync();
        if (apiKey == null || apiSecret == null) return false;
        if (string.IsNullOrWhiteSpace(track.Artist) || string.IsNullOrWhiteSpace(track.Title)) return false;

        var parameters = TrackParameters(apiKey, credential, "track.scrobble", track);
        parameters["timestamp"] = new DateTimeOffset(playedAt.ToUniversalTime()).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        Sign(parameters, apiSecret);
        return await PostAsync(parameters, cancellationToken);
    }

    public async Task<bool> UpdateNowPlayingAsync(string credential, ScrobbleTrack track, CancellationToken cancellationToken)
    {
        var (apiKey, apiSecret) = await GetCredentialsAsync();
        if (apiKey == null || apiSecret == null) return false;
        if (string.IsNullOrWhiteSpace(track.Artist) || string.IsNullOrWhiteSpace(track.Title)) return false;

        var parameters = TrackParameters(apiKey, credential, "track.updateNowPlaying", track);
        Sign(parameters, apiSecret);
        return await PostAsync(parameters, cancellationToken);
    }

    private static SortedDictionary<string, string> TrackParameters(string apiKey, string sessionKey, string method, ScrobbleTrack track)
    {
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["api_key"] = apiKey,
            ["artist"] = track.Artist,
            ["method"] = method,
            ["sk"] = sessionKey,
            ["track"] = track.Title
        };
        if (!string.IsNullOrWhiteSpace(track.Album)) parameters["album"] = track.Album;
        if (track.DurationSeconds is > 0) parameters["duration"] = track.DurationSeconds.Value.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(track.RecordingMusicBrainzId)) parameters["mbid"] = track.RecordingMusicBrainzId;
        return parameters;
    }

    private async Task<bool> PostAsync(SortedDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            var body = new FormUrlEncodedContent(parameters.Concat(new[] { new KeyValuePair<string, string>("format", "json") }));
            using var response = await client.PostAsync(BaseUrl, body, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogDebug("Last.fm POST {Method} failed: {Status} {Body}", parameters["method"], response.StatusCode, err);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Last.fm POST {Method} threw", parameters.TryGetValue("method", out var m) ? m : "?");
            return false;
        }
    }

    private static void Sign(SortedDictionary<string, string> parameters, string apiSecret)
    {
        var sb = new StringBuilder();
        foreach (var kv in parameters) sb.Append(kv.Key).Append(kv.Value);
        sb.Append(apiSecret);
        parameters["api_sig"] = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static string ToQuery(IEnumerable<KeyValuePair<string, string>> parameters)
    {
        return string.Join('&', parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
    }

    public async Task<IReadOnlyList<SimilarArtistResult>> GetSimilarArtistsAsync(ArtistQuery artist, int limit, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(artist.Name)) return Array.Empty<SimilarArtistResult>();
        var (apiKey, _) = await GetCredentialsAsync();
        if (apiKey == null) return Array.Empty<SimilarArtistResult>();

        var result = await GetReadJsonAsync("artist.getSimilar", artist.Name, apiKey, limit, cancellationToken);
        if (result.Outcome != PopularityLookupOutcome.Found || result.Document == null) return Array.Empty<SimilarArtistResult>();

        using (result.Document)
        {
            return ReadSimilarArtists(result.Document.RootElement);
        }
    }

    internal static IReadOnlyList<SimilarArtistResult> ReadSimilarArtists(JsonElement root)
    {
        if (!root.TryGetProperty("similarartists", out var sa)) return Array.Empty<SimilarArtistResult>();
        if (!sa.TryGetProperty("artist", out var arr) || arr.ValueKind != JsonValueKind.Array) return Array.Empty<SimilarArtistResult>();

        var results = new List<SimilarArtistResult>();
        foreach (var item in arr.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name)) continue;
            var mbid = item.TryGetProperty("mbid", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
            results.Add(new SimilarArtistResult
            {
                Name = name,
                MusicBrainzId = string.IsNullOrWhiteSpace(mbid) ? null : mbid,
                Score = ReadDouble(item, "match")
            });
        }
        return results;
    }

    private static double ReadDouble(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var m)) return 0;
        if (m.ValueKind == JsonValueKind.Number) return m.GetDouble();
        return m.ValueKind == JsonValueKind.String && double.TryParse(m.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
    }

    public async Task<ArtistPopularity> GetArtistPopularityAsync(ArtistQuery artist, int trackLimit, int albumLimit, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(artist.Name)) return ArtistPopularity.NotFound;

        var (apiKey, _) = await GetCredentialsAsync();
        if (apiKey == null) return ArtistPopularity.UnavailableBecause("Last.fm has no API key.");
        if (_proGate.IsClosed(DateTime.UtcNow)) return ArtistPopularity.UnavailableBecause(ProRequiredProblem);

        var info = await GetReadJsonAsync("artist.getInfo", artist.Name, apiKey, null, cancellationToken);
        if (info.Outcome != PopularityLookupOutcome.Found || info.Document == null)
        {
            if (info.Outcome == PopularityLookupOutcome.NotFound) return ArtistPopularity.NotFound;
            return info.ProRequired ? ArtistPopularity.UnavailableBecause(ProRequiredProblem) : ArtistPopularity.Unavailable;
        }

        long? listeners = null;
        long? plays = null;
        IReadOnlyList<string> tags = Array.Empty<string>();
        string? biography = null;
        using (info.Document)
        {
            if (info.Document.RootElement.TryGetProperty("artist", out var found))
            {
                if (found.TryGetProperty("stats", out var stats))
                {
                    listeners = ReadCount(stats, "listeners");
                    plays = ReadCount(stats, "playcount");
                }
                tags = ReadTagNames(found);
                biography = ReadBiography(found);
            }
        }

        var tracks = await ReadNamedListAsync("artist.getTopTracks", artist.Name, apiKey, trackLimit, "toptracks", "track", cancellationToken);
        var albums = await ReadNamedListAsync("artist.getTopAlbums", artist.Name, apiKey, albumLimit, "topalbums", "album", cancellationToken);

        return new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = listeners,
            Plays = plays,
            TopTracks = tracks,
            TopAlbums = albums,
            Tags = tags,
            Biography = biography,
        };
    }

    private static readonly Regex ReadMoreLink = new(
        @"<a\s[^>]*>\s*Read more on Last\.fm\s*</a>.*$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex HtmlTag = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex ExtraBlankLines = new(@"\n{3,}", RegexOptions.Compiled);

    internal static string? ReadBiography(JsonElement artist)
    {
        if (!artist.TryGetProperty("bio", out var bio) || bio.ValueKind != JsonValueKind.Object) return null;

        var text = (bio.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String ? content.GetString() : null)
            ?? (bio.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.String ? summary.GetString() : null);
        if (string.IsNullOrWhiteSpace(text)) return null;

        text = ReadMoreLink.Replace(text, string.Empty);
        text = HtmlTag.Replace(text, string.Empty);
        text = System.Net.WebUtility.HtmlDecode(text).Replace("\r\n", "\n").Trim();
        text = ExtraBlankLines.Replace(text, "\n\n");
        return text.Length == 0 ? null : text;
    }

    internal static IReadOnlyList<string> ReadTagNames(JsonElement artist)
    {
        if (!artist.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) return Array.Empty<string>();
        if (!tags.TryGetProperty("tag", out var tag)) return Array.Empty<string>();

        var items = tag.ValueKind switch
        {
            JsonValueKind.Array => tag.EnumerateArray().ToList(),
            JsonValueKind.Object => new List<JsonElement> { tag },
            _ => new List<JsonElement>()
        };

        return items
            .Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n) ? n.GetString()?.Trim() : null)
            .OfType<string>()
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<IReadOnlyList<NamedPopularity>> ReadNamedListAsync(
        string method, string artistName, string apiKey, int limit, string containerName, string itemName, CancellationToken cancellationToken)
    {
        var result = await GetReadJsonAsync(method, artistName, apiKey, limit, cancellationToken);
        if (result.Outcome != PopularityLookupOutcome.Found || result.Document == null) return Array.Empty<NamedPopularity>();

        using (result.Document)
        {
            if (!result.Document.RootElement.TryGetProperty(containerName, out var container)) return Array.Empty<NamedPopularity>();
            if (!container.TryGetProperty(itemName, out var items) || items.ValueKind != JsonValueKind.Array) return Array.Empty<NamedPopularity>();

            var list = new List<NamedPopularity>();
            foreach (var item in items.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (string.IsNullOrWhiteSpace(name)) continue;
                list.Add(new NamedPopularity
                {
                    Name = name,
                    Listeners = ReadCount(item, "listeners"),
                    Plays = ReadCount(item, "playcount"),
                });
            }
            return list;
        }
    }

    private sealed record ReadResult(PopularityLookupOutcome Outcome, JsonDocument? Document, bool ProRequired = false);

    private async Task<ReadResult> GetReadJsonAsync(string method, string artistName, string apiKey, int? limit, CancellationToken cancellationToken)
    {
        if (_proGate.IsClosed(DateTime.UtcNow)) return new ReadResult(PopularityLookupOutcome.Unavailable, null, true);

        var url = $"{BaseUrl}?method={method}&artist={Uri.EscapeDataString(artistName)}&autocorrect=1"
            + (limit.HasValue ? $"&limit={limit.Value}" : string.Empty)
            + $"&api_key={Uri.EscapeDataString(apiKey)}&format=json";

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(url, cancellationToken);
            var json = await response.Content.ReadAsStringAsync(cancellationToken);

            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch (JsonException) { return new ReadResult(PopularityLookupOutcome.Unavailable, null); }

            if (doc.RootElement.TryGetProperty("error", out var error))
            {
                var code = error.ValueKind == JsonValueKind.Number ? error.GetInt32() : 0;
                doc.Dispose();
                if (code == LastFmErrorProRequired)
                {
                    NoteProRequired(method);
                    return new ReadResult(PopularityLookupOutcome.Unavailable, null, true);
                }
                return new ReadResult(code == LastFmErrorInvalidParameters ? PopularityLookupOutcome.NotFound : PopularityLookupOutcome.Unavailable, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                doc.Dispose();
                return new ReadResult(PopularityLookupOutcome.Unavailable, null);
            }

            return new ReadResult(PopularityLookupOutcome.Found, doc);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Last.fm {Method} failed for {Artist}", method, artistName);
            return new ReadResult(PopularityLookupOutcome.Unavailable, null);
        }
    }

    private void NoteProRequired(string method)
    {
        if (_proGate.Close(DateTime.UtcNow))
        {
            _logger.LogInformation(
                "Last.fm answered {Method} with error 33: this API key needs a Last.fm Pro subscription for anything but scrobbling. Vora takes popularity and similar artists from ListenBrainz and asks Last.fm again in {Hours} hours. Scrobbling to Last.fm is not affected.",
                method, (int)LastFmProGate.RetryAfter.TotalHours);
        }
        else
        {
            _logger.LogDebug("Last.fm answered {Method} with error 33 (Pro required).", method);
        }
    }

    internal static long? ReadCount(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var n) => n,
            JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
    }
}
