using System.Text.Json.Serialization;
using Vora.Application.Media;

namespace Vora.Application.Integrations;

public interface IPublicMediaQueries
{
    Task<List<ApiMediaVM>> GetAsync(IReadOnlyCollection<Guid> ids, MediaAccessFilter? access = null);

    Task<List<ApiMediaVM>> FindByExternalIdAsync(ApiExternalIdKind kind, string value, MediaAccessFilter access);

    Task<ApiPage<ApiMediaVM>> RecentlyAddedAsync(MediaAccessFilter access, Guid? libraryId, ApiMediaType? type, ApiPaging paging);

    Task<ApiPage<ApiMediaVM>> SearchAsync(string text, MediaAccessFilter access, ApiPaging paging);

    Task<List<ApiLibraryVM>> GetLibrariesAsync(MediaAccessFilter access);

    Task<ApiPage<ApiMediaVM>?> LibraryItemsAsync(Guid libraryId, MediaAccessFilter access, ApiMediaType? type, ApiPaging paging);

    Task<List<ApiMediaVM>?> ChildrenAsync(Guid itemId, MediaAccessFilter access);

    Task<ApiWatchStateVM?> WatchStateAsync(Guid profileId, Guid itemId, MediaAccessFilter access);

    Task<List<ApiProfileVM>> GetProfilesAsync();

    Task<bool> LibraryHasTitlesAsync(Guid libraryId);

    Task<AddedTitles> AddedSinceAsync(Guid libraryId, DateTime since, Guid? onlyLineageOf);
}

public enum ApiExternalIdKind
{
    Tmdb,
    Tvdb,
    Imdb
}

public enum ApiMediaType
{
    Movie,
    TvShow,
    Season,
    Episode,
    Track
}

public static class ApiTmdbIds
{
    public static bool TryNormalize(string tmdbId, out string normalized)
    {
        normalized = tmdbId.TrimStart('0');
        return tmdbId.All(char.IsAsciiDigit) && normalized.Length is > 0 and <= PublicApiManager.MostTmdbIdDigits;
    }
}

public static class ApiMediaTypes
{
    private static readonly (ApiMediaType Type, string[] Names)[] Names =
    [
        (ApiMediaType.Movie, ["movie", "movies"]),
        (ApiMediaType.TvShow, ["show", "shows", "tvshow", "tvshows", "tv", "series"]),
        (ApiMediaType.Season, ["season", "seasons"]),
        (ApiMediaType.Episode, ["episode", "episodes"]),
        (ApiMediaType.Track, ["track", "tracks", "song", "songs"])
    ];

    public static string Accepted { get; } = string.Join("; ", Names.Select(entry => string.Join(", ", entry.Names)));

    public static IReadOnlyList<string> Canonical { get; } = Enum.GetNames<ApiMediaType>();

    public static ApiMediaType? Parse(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        foreach (var (type, names) in Names)
        {
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase)) return type;
        }
        return null;
    }

    public static ApiMediaType? FromQuery(string? value) =>
        Parse(value) ?? (int.TryParse(value?.Trim(), out var number) && Enum.IsDefined((ApiMediaType)number) ? (ApiMediaType)number : null);
}

public class ApiMediaVM
{
    public Guid Id { get; set; }
    public ApiMediaType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public int? Year { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public string? ContentRating { get; set; }
    public string? Overview { get; set; }
    public Guid LibraryId { get; set; }
    public string LibraryName { get; set; } = string.Empty;
    public MediaExternalIds Ids { get; set; } = new();
    public Guid? ShowId { get; set; }
    public string? ShowTitle { get; set; }
    public MediaExternalIds? ShowIds { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public int? EndEpisodeNumber { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public double? DurationSeconds { get; set; }
    public string? PosterUrl { get; set; }
    public DateTime AddedAt { get; set; }
}

public class ApiLibraryVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public int Movies { get; set; }
    public int Shows { get; set; }
    public int Seasons { get; set; }
    public int Episodes { get; set; }
    public int Albums { get; set; }
    public int Tracks { get; set; }
    public DateTime? LastAddedAt { get; set; }
}

public class ApiServerVM
{
    public string Name { get; set; } = "Vora";
    public string Version { get; set; } = string.Empty;
    public string ServerId { get; set; } = string.Empty;
    public string ApiVersion { get; set; } = PublicApi.Version;
    public string KeyName { get; set; } = string.Empty;
    public List<string> Scopes { get; set; } = new();
    public int? ActiveStreams { get; set; }
    public string? UpdateAvailable { get; set; }
}

public class ApiSessionVM
{
    public Guid SessionId { get; set; }
    public ApiMediaVM? Media { get; set; }
    public Guid? ProfileId { get; set; }
    public string ProfileName { get; set; } = string.Empty;
    public string? AccountName { get; set; }
    public string Client { get; set; } = string.Empty;
    public string Device { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string PlayMethod { get; set; } = string.Empty;
    public string? VideoDecision { get; set; }
    public string? AudioDecision { get; set; }
    public string? SourceResolution { get; set; }
    public string? SourceHdr { get; set; }
    public string? OutputResolution { get; set; }
    public string? OutputHdr { get; set; }
    public string? VideoCodec { get; set; }
    public string? AudioCodec { get; set; }
    public int BandwidthKbps { get; set; }
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public bool IsPaused { get; set; }
}

public class ApiHistoryEntryVM
{
    public Guid SessionId { get; set; }
    public ApiMediaVM? Media { get; set; }
    public Guid? ProfileId { get; set; }
    public string ProfileName { get; set; } = string.Empty;
    public string? AccountName { get; set; }
    public string Client { get; set; } = string.Empty;
    public string Device { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Location { get; set; }
    public string PlayMethod { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime StoppedAt { get; set; }
    public int WatchedMinutes { get; set; }
    public int PausedMinutes { get; set; }
    public int PercentComplete { get; set; }
}

public class ApiPage<T>
{
    public List<T> Items { get; set; } = new();
    public int Offset { get; set; }
    public int Limit { get; set; }
    public int Total { get; set; }
}

public readonly record struct ApiPaging(int Offset, int Limit)
{
    public const int DefaultLimit = 25;
    public const int MaxLimit = 100;

    public static ApiPaging From(int? offset, int? limit) =>
        new(Math.Max(0, offset ?? 0), Math.Clamp(limit is > 0 ? limit.Value : DefaultLimit, 1, MaxLimit));

    public ApiPage<T> Page<T>(List<T> items, int total) => new() { Items = items, Offset = Offset, Limit = Limit, Total = total };
}

public class ApiProfileVM
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
}

public class ApiWatchStateVM
{
    public Guid MediaId { get; set; }
    public bool IsWatched { get; set; }
    public double PositionSeconds { get; set; }
    public double? DurationSeconds { get; set; }
    public DateTime? LastPlayedAt { get; set; }
    public int? WatchedEpisodes { get; set; }
    public int? TotalEpisodes { get; set; }
}

public class ApiContinueWatchingVM
{
    public ApiMediaVM Media { get; set; } = new();
    public double PositionSeconds { get; set; }
    public double? DurationSeconds { get; set; }
}

public class ApiRequestVM
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? TmdbId { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool AutoApproved { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<string> RequestedBy { get; set; } = new();
    public string? PosterUrl { get; set; }
}

public class ApiCreateRequest
{
    [JsonConverter(typeof(StringOrNumberJsonConverter))]
    public string TmdbId { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;
}

public enum ApiRequestOutcome
{
    Requested,
    AlreadyRequested,
    Declined,
    InLibrary,
    NotAllowed,
    NoServer,
    NotFound,
    Invalid
}

public class ApiCreateRequestResultVM
{
    public ApiRequestOutcome Outcome { get; set; }
    public string Message { get; set; } = string.Empty;
    public ApiRequestVM? Request { get; set; }
    public Guid? MediaId { get; set; }
}

public class ApiStopStreamRequest
{
    public string? Message { get; set; }
}

public static class PublicApi
{
    public const string Version = "1";
    public const string BasePath = "/api/v1";
}
