using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.ListenBrainz;

public class ListenBrainzListeningDataProvider : IUserTokenScrobblingProvider, IArtistPopularityProvider, ISimilarArtistProvider
{
    public const string PluginId = "listenbrainz_listening";
    public const string Source = "ListenBrainz";
    public const string HttpClientName = "ListenBrainzHttpClient";
    public const string ReadTokenSettingKey = "read_token";
    public const string ApiRoot = "https://api.listenbrainz.org";
    public const string LabsRoot = "https://labs.api.listenbrainz.org";
    public const string SimilarArtistsAlgorithm = "session_based_days_7500_session_300_contribution_5_threshold_10_limit_100_filter_True_skip_30";
    public const string SubmissionClient = "Vora";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ListenBrainzListeningDataProvider> _logger;

    public string Id => PluginId;
    public string Name => "ListenBrainz";
    public string ProviderName => "ListenBrainz";
    public string Version => "1.0.0";
    public string Description => "Artist, song and album popularity, similar artists, and scrobbling for profiles that link a ListenBrainz account. Open data from the MetaBrainz Foundation and no key needed: every song and album with MusicBrainz ids in its tags gets its own figure. An optional user token adds the artist's top songs and albums, which also fills ones without ids by name. Vora asks it at most once a second.";
    public bool IsSystemPlugin => true;
    public string Type => "ListeningData";
    public string DeveloperName => "Andy Xufuris";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => new[] { LibraryKind.Music };
    public string PopularitySource => Source;
    public string SimilaritySource => "listenbrainz";

    public ListenBrainzListeningDataProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<ListenBrainzListeningDataProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions()
    {
        return new List<PluginSettingDefinitionDto>
        {
            new PluginSettingDefinitionDto
            {
                Key = ReadTokenSettingKey,
                Label = "ListenBrainz user token (optional)",
                Type = "password",
                DefaultValue = string.Empty,
                Required = false,
                Placeholder = "Leave empty to use a linked profile's token",
                Description = "ListenBrainz answers an artist's top songs and albums only to a signed-in user. Paste the token from https://listenbrainz.org/settings/ here, or leave it empty and Vora uses the token of a profile that linked ListenBrainz. Without either, artists still get their listener counts, and songs and albums with MusicBrainz ids in their tags still get theirs; songs and albums without ids do not."
            }
        };
    }

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public async Task<UserTokenCheck> ValidateTokenAsync(string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token)) return UserTokenCheck.Invalid;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiRoot}/1/validate-token");
            Authorize(request, token.Trim());
            using var response = await Client().SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return UserTokenCheck.Invalid;
            if (!response.IsSuccessStatusCode) return UserTokenCheck.Unavailable;

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            return ReadTokenCheck(json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "ListenBrainz validate-token failed");
            return UserTokenCheck.Unavailable;
        }
    }

    internal static UserTokenCheck ReadTokenCheck(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var valid = root.TryGetProperty("valid", out var v) && v.ValueKind == JsonValueKind.True;
            var user = root.TryGetProperty("user_name", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (!valid || string.IsNullOrWhiteSpace(user)) return UserTokenCheck.Invalid;
            return new UserTokenCheck { Outcome = UserTokenOutcome.Valid, UserName = user };
        }
        catch (JsonException)
        {
            return UserTokenCheck.Unavailable;
        }
    }

    public Task<bool> ScrobbleAsync(string credential, ScrobbleTrack track, DateTime playedAt, CancellationToken cancellationToken) =>
        SubmitAsync(credential, BuildSubmitBody("single", track, playedAt), cancellationToken);

    public Task<bool> UpdateNowPlayingAsync(string credential, ScrobbleTrack track, CancellationToken cancellationToken) =>
        SubmitAsync(credential, BuildSubmitBody("playing_now", track, null), cancellationToken);

    internal static string BuildSubmitBody(string listenType, ScrobbleTrack track, DateTime? playedAt)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("listen_type", listenType);
            writer.WriteStartArray("payload");
            writer.WriteStartObject();
            if (playedAt.HasValue)
            {
                writer.WriteNumber("listened_at", UnixSeconds(playedAt.Value));
            }
            writer.WriteStartObject("track_metadata");
            writer.WriteString("artist_name", track.Artist);
            writer.WriteString("track_name", track.Title);
            if (!string.IsNullOrWhiteSpace(track.Album)) writer.WriteString("release_name", track.Album);
            writer.WriteStartObject("additional_info");
            if (track.DurationSeconds is > 0) writer.WriteNumber("duration_ms", track.DurationSeconds.Value * 1000L);
            writer.WriteString("submission_client", SubmissionClient);
            writer.WriteString("submission_client_version", ClientVersion);
            if (IsMbid(track.RecordingMusicBrainzId)) writer.WriteString("recording_mbid", track.RecordingMusicBrainzId);
            if (IsMbid(track.ReleaseGroupMusicBrainzId)) writer.WriteString("release_group_mbid", track.ReleaseGroupMusicBrainzId);
            if (IsMbid(track.ArtistMusicBrainzId))
            {
                writer.WriteStartArray("artist_mbids");
                writer.WriteStringValue(track.ArtistMusicBrainzId);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    internal static long UnixSeconds(DateTime moment) =>
        new DateTimeOffset(moment.Kind == DateTimeKind.Local ? moment.ToUniversalTime() : DateTime.SpecifyKind(moment, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static string ClientVersion =>
        typeof(ListenBrainzListeningDataProvider).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private static bool IsMbid(string? value) => !string.IsNullOrWhiteSpace(value) && Guid.TryParse(value, out _);

    private async Task<bool> SubmitAsync(string token, string body, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/1/submit-listens")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            Authorize(request, token);
            using var response = await Client().SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode) return true;

            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogDebug("ListenBrainz submit-listens failed: {Status} {Body}", (int)response.StatusCode, error);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "ListenBrainz submit-listens threw");
            return false;
        }
    }

    public async Task<ArtistPopularity> GetArtistPopularityAsync(ArtistQuery artist, int trackLimit, int albumLimit, CancellationToken cancellationToken)
    {
        if (artist.MusicBrainzId is not { } raw || !IsMbid(raw)) return ArtistPopularity.NotFound;
        var mbid = raw.Trim().ToLowerInvariant();

        var totals = await ReadArtistTotalsAsync(mbid, cancellationToken);
        if (totals.Outcome != PopularityLookupOutcome.Found) return totals;

        // Songs and albums the library has MusicBrainz ids for are looked up one by
        // one, which needs no token and has no top-list cut-off. The artist's top
        // lists, which need a user token, add the rest by name.
        var token = await ReadTokenAsync(cancellationToken);
        var tracks = await ReadByIdAsync("recording", artist.RecordingMusicBrainzIds, token, cancellationToken);
        var albums = await ReadByIdAsync("release-group", artist.ReleaseGroupMusicBrainzIds, token, cancellationToken);
        if (token != null)
        {
            tracks = tracks.Concat(await ReadListAsync($"{ApiRoot}/1/popularity/top-recordings-for-artist/{mbid}", token, ReadTopRecordings, trackLimit, cancellationToken)).ToList();
            albums = albums.Concat(await ReadListAsync($"{ApiRoot}/1/popularity/top-release-groups-for-artist/{mbid}", token, ReadTopReleaseGroups, albumLimit, cancellationToken)).ToList();
        }

        return new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = totals.Listeners,
            Plays = totals.Plays,
            TopTracks = tracks,
            TopAlbums = albums,
        };
    }

    // ListenBrainz takes at most this many ids in one popularity request.
    public const int MaxIdsPerRequest = 1000;

    // kind is "recording" or "release-group": POST /1/popularity/{kind} with
    // {"{kind}_mbids": [...]} answers [{"{kind}_mbid", "total_listen_count",
    // "total_user_count"}], nulls for an id it has no listens for.
    private async Task<IReadOnlyList<NamedPopularity>> ReadByIdAsync(string kind, IReadOnlyList<string> ids, string? token, CancellationToken cancellationToken)
    {
        var wanted = ids.Where(IsMbid).Select(id => id.Trim().ToLowerInvariant()).Distinct().ToList();
        if (wanted.Count == 0) return Array.Empty<NamedPopularity>();

        var property = kind.Replace('-', '_') + "_mbid";
        var found = new List<NamedPopularity>();
        foreach (var batch in wanted.Chunk(MaxIdsPerRequest))
        {
            var url = $"{ApiRoot}/1/popularity/{kind}";
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(BuildIdsBody(property + "s", batch), Encoding.UTF8, "application/json")
                };
                if (token != null) Authorize(request, token);
                using var response = await Client().SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogDebug("ListenBrainz answered {Status} for {Url}", (int)response.StatusCode, url);
                    continue;
                }
                found.AddRange(ReadById(await response.Content.ReadAsStringAsync(cancellationToken), property));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "ListenBrainz popularity lookup failed for {Url}", url);
            }
        }
        return found;
    }

    private static string BuildIdsBody(string property, IEnumerable<string> ids)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(property);
            foreach (var id in ids) writer.WriteStringValue(id);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // An id-only figure has no name: it matches a song or album by its id alone.
    internal static IReadOnlyList<NamedPopularity> ReadById(string json, string idProperty)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<NamedPopularity>();
            var list = new List<NamedPopularity>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var id = ReadString(item, idProperty);
                var listeners = ReadLong(item, "total_user_count");
                var plays = ReadLong(item, "total_listen_count");
                if (!IsMbid(id) || (listeners == null && plays == null)) continue;
                list.Add(new NamedPopularity { Name = string.Empty, MusicBrainzId = id, Listeners = listeners, Plays = plays });
            }
            return list;
        }
        catch (JsonException)
        {
            return Array.Empty<NamedPopularity>();
        }
    }

    private async Task<ArtistPopularity> ReadArtistTotalsAsync(string mbid, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/1/popularity/artist")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { artist_mbids = new[] { mbid } }), Encoding.UTF8, "application/json")
            };
            using var response = await Client().SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("ListenBrainz popularity/artist answered {Status} for {Mbid}", (int)response.StatusCode, mbid);
                return ArtistPopularity.UnavailableBecause($"ListenBrainz answered {(int)response.StatusCode}.");
            }
            return ReadArtistTotals(await response.Content.ReadAsStringAsync(cancellationToken), mbid);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "ListenBrainz popularity/artist failed for {Mbid}", mbid);
            return ArtistPopularity.UnavailableBecause("ListenBrainz did not answer.");
        }
    }

    internal static ArtistPopularity ReadArtistTotals(string json, string mbid)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return ArtistPopularity.Unavailable;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var id = ReadString(item, "artist_mbid");
                if (!string.Equals(id, mbid, StringComparison.OrdinalIgnoreCase)) continue;
                var listeners = ReadLong(item, "total_user_count");
                var plays = ReadLong(item, "total_listen_count");
                if (listeners == null && plays == null) return ArtistPopularity.NotFound;
                return new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = listeners, Plays = plays };
            }
            return ArtistPopularity.NotFound;
        }
        catch (JsonException)
        {
            return ArtistPopularity.Unavailable;
        }
    }

    private async Task<IReadOnlyList<NamedPopularity>> ReadListAsync(
        string url, string? token, Func<JsonElement, int, IReadOnlyList<NamedPopularity>> read, int limit, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (token != null) Authorize(request, token);
            using var response = await Client().SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("ListenBrainz answered {Status} for {Url}", (int)response.StatusCode, url);
                return Array.Empty<NamedPopularity>();
            }
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            return read(doc.RootElement, limit);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "ListenBrainz list failed for {Url}", url);
            return Array.Empty<NamedPopularity>();
        }
    }

    internal static IReadOnlyList<NamedPopularity> ReadTopRecordings(JsonElement root, int limit)
    {
        if (root.ValueKind != JsonValueKind.Array) return Array.Empty<NamedPopularity>();
        var list = new List<NamedPopularity>();
        foreach (var item in root.EnumerateArray())
        {
            var name = ReadString(item, "recording_name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            list.Add(new NamedPopularity
            {
                Name = name,
                MusicBrainzId = ReadString(item, "recording_mbid"),
                Listeners = ReadLong(item, "total_user_count"),
                Plays = ReadLong(item, "total_listen_count"),
            });
            if (list.Count >= limit) break;
        }
        return list;
    }

    internal static IReadOnlyList<NamedPopularity> ReadTopReleaseGroups(JsonElement root, int limit)
    {
        if (root.ValueKind != JsonValueKind.Array) return Array.Empty<NamedPopularity>();
        var list = new List<NamedPopularity>();
        foreach (var item in root.EnumerateArray())
        {
            var name = item.TryGetProperty("release_group", out var group) && group.ValueKind == JsonValueKind.Object
                ? ReadString(group, "name")
                : null;
            if (string.IsNullOrWhiteSpace(name)) continue;
            list.Add(new NamedPopularity
            {
                Name = name,
                MusicBrainzId = ReadString(item, "release_group_mbid"),
                Listeners = ReadLong(item, "total_user_count"),
                Plays = ReadLong(item, "total_listen_count"),
            });
            if (list.Count >= limit) break;
        }
        return list;
    }

    public async Task<IReadOnlyList<SimilarArtistResult>> GetSimilarArtistsAsync(ArtistQuery artist, int limit, CancellationToken cancellationToken)
    {
        if (artist.MusicBrainzId is not { } raw || !IsMbid(raw)) return Array.Empty<SimilarArtistResult>();
        var mbid = raw.Trim().ToLowerInvariant();
        var url = $"{LabsRoot}/similar-artists/json?artist_mbids={mbid}&algorithm={SimilarArtistsAlgorithm}";

        try
        {
            using var response = await Client().GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("ListenBrainz similar-artists answered {Status} for {Mbid}", (int)response.StatusCode, mbid);
                return Array.Empty<SimilarArtistResult>();
            }
            return ReadSimilarArtists(await response.Content.ReadAsStringAsync(cancellationToken), mbid, limit);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "ListenBrainz similar-artists failed for {Mbid}", mbid);
            return Array.Empty<SimilarArtistResult>();
        }
    }

    internal static IReadOnlyList<SimilarArtistResult> ReadSimilarArtists(string json, string referenceMbid, int limit)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<SimilarArtistResult>();

            var rows = new List<(string Name, string? Mbid, double Score)>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var name = ReadString(item, "name");
                var id = ReadString(item, "artist_mbid");
                if (string.IsNullOrWhiteSpace(name) || string.Equals(id, referenceMbid, StringComparison.OrdinalIgnoreCase)) continue;
                var score = item.TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 0;
                rows.Add((name, id, score));
            }

            var top = rows.Count == 0 ? 0 : rows.Max(r => r.Score);
            return rows
                .OrderByDescending(r => r.Score)
                .Take(Math.Max(0, limit))
                .Select(r => new SimilarArtistResult { Name = r.Name, MusicBrainzId = r.Mbid, Score = top > 0 ? r.Score / top : 0 })
                .ToList();
        }
        catch (JsonException)
        {
            return Array.Empty<SimilarArtistResult>();
        }
    }

    private async Task<string?> ReadTokenAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetService<IPluginSettingsProvider>();
        var configured = settings == null ? null : await settings.GetSettingAsync(Id, ReadTokenSettingKey);
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();

        var linked = scope.ServiceProvider.GetService<IListeningTokenSource>();
        var token = linked == null ? null : await linked.GetLinkedTokenAsync(Id, cancellationToken);
        return string.IsNullOrWhiteSpace(token) ? null : token.Trim();
    }

    private HttpClient Client() => _httpClientFactory.CreateClient(HttpClientName);

    private static void Authorize(HttpRequestMessage request, string token) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", token);

    private static string? ReadString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? ReadLong(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : null;
}
