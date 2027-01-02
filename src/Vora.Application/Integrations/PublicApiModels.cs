using System.ComponentModel;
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
    [Description("The title's id on this server. Use it wherever a call asks for an itemId.")]
    public Guid Id { get; set; }
    [Description("What kind of title it is.")]
    public ApiMediaType Type { get; set; }
    [Description("The title's name. For an episode, the episode's own name.")]
    public string Title { get; set; } = string.Empty;
    [Description("The year it came out.")]
    public int? Year { get; set; }
    [Description("The day it came out or first aired.")]
    public DateOnly? ReleaseDate { get; set; }
    [Description("Its age rating, such as PG-13 or TV-MA.")]
    public string? ContentRating { get; set; }
    [Description("A short description of the story.")]
    public string? Overview { get; set; }
    [Description("The id of the library it is in.")]
    public Guid LibraryId { get; set; }
    [Description("The name of the library it is in.")]
    public string LibraryName { get; set; } = string.Empty;
    [Description("Its ids on TMDB, TVDB and IMDb.")]
    public MediaExternalIds Ids { get; set; } = new();
    [Description("For a season or an episode, the show's id on this server.")]
    public Guid? ShowId { get; set; }
    [Description("For a season or an episode, the show's name.")]
    public string? ShowTitle { get; set; }
    [Description("For a season or an episode, the show's ids on TMDB, TVDB and IMDb.")]
    public MediaExternalIds? ShowIds { get; set; }
    [Description("The season's number. 0 is specials.")]
    public int? SeasonNumber { get; set; }
    [Description("The episode's number in its season.")]
    public int? EpisodeNumber { get; set; }
    [Description("The last episode's number when one file holds several episodes.")]
    public int? EndEpisodeNumber { get; set; }
    [Description("For a song, who performs it.")]
    public string? Artist { get; set; }
    [Description("For a song, the album it is on.")]
    public string? Album { get; set; }
    [Description("How long it is, in seconds.")]
    public double? DurationSeconds { get; set; }
    [Description("Its poster: a full web address, or a path on this server that starts with a slash.")]
    public string? PosterUrl { get; set; }
    [Description("When it was added to the library.")]
    public DateTime AddedAt { get; set; }
}

public class ApiLibraryVM
{
    [Description("The library's id. Use it wherever a call asks for a libraryId.")]
    public Guid Id { get; set; }
    [Description("The library's name.")]
    public string Name { get; set; } = string.Empty;
    [Description("What the library holds: Movie, TvShow, Music, HomeVideo (shown as Other Videos) or LiveTv.")]
    public string Type { get; set; } = string.Empty;
    [Description("How many movies the key's profile can open in it.")]
    public int Movies { get; set; }
    [Description("How many shows the key's profile can open in it.")]
    public int Shows { get; set; }
    [Description("How many seasons the key's profile can open in it.")]
    public int Seasons { get; set; }
    [Description("How many episodes the key's profile can open in it.")]
    public int Episodes { get; set; }
    [Description("How many albums are in it.")]
    public int Albums { get; set; }
    [Description("How many songs the key's profile can open in it.")]
    public int Tracks { get; set; }
    [Description("When a title was last added to it.")]
    public DateTime? LastAddedAt { get; set; }
}

public class ApiServerVM
{
    [Description("The server's name.")]
    public string Name { get; set; } = "Vora";
    [Description("The Vora version the server runs.")]
    public string Version { get; set; } = string.Empty;
    [Description("An id that stays the same for this server.")]
    public string ServerId { get; set; } = string.Empty;
    [Description("The version of this API.")]
    public string ApiVersion { get; set; } = PublicApi.Version;
    [Description("The name of the key that asked.")]
    public string KeyName { get; set; } = string.Empty;
    [Description("The ids of the permissions the key has.")]
    public List<string> Scopes { get; set; } = new();
    [Description("How many videos are playing. Empty unless the key has activity:read.")]
    public int? ActiveStreams { get; set; }
    [Description("A newer Vora version, when the server knows of one.")]
    public string? UpdateAvailable { get; set; }
}

public class ApiSessionVM
{
    [Description("The stream's id. Use it to stop the stream.")]
    public Guid SessionId { get; set; }
    [Description("The title that is playing.")]
    public ApiMediaVM? Media { get; set; }
    [Description("The id of the profile that is watching.")]
    public Guid? ProfileId { get; set; }
    [Description("The name of the profile that is watching.")]
    public string ProfileName { get; set; } = string.Empty;
    [Description("The name of the account the profile is on.")]
    public string? AccountName { get; set; }
    [Description("The app it plays in.")]
    public string Client { get; set; } = string.Empty;
    [Description("The device's name.")]
    public string Device { get; set; } = string.Empty;
    [Description("What kind of device it is.")]
    public string DeviceType { get; set; } = string.Empty;
    [Description("The network address the device connects from.")]
    public string? Address { get; set; }
    [Description("How it is sent: DirectPlay (the file as it is), Remux (repackaged) or Transcode (converted).")]
    public string PlayMethod { get; set; } = string.Empty;
    [Description("What happens to the video: DirectPlay, DirectStream (copied) or Transcode (converted).")]
    public string? VideoDecision { get; set; }
    [Description("What happens to the sound: DirectPlay, DirectStream (copied) or Transcode (converted).")]
    public string? AudioDecision { get; set; }
    [Description("The file's resolution.")]
    public string? SourceResolution { get; set; }
    [Description("The file's HDR format.")]
    public string? SourceHdr { get; set; }
    [Description("The resolution that is sent.")]
    public string? OutputResolution { get; set; }
    [Description("The HDR format that is sent.")]
    public string? OutputHdr { get; set; }
    [Description("The video's format, such as hevc.")]
    public string? VideoCodec { get; set; }
    [Description("The sound's format, such as eac3.")]
    public string? AudioCodec { get; set; }
    [Description("How much bandwidth the stream is expected to use, in kilobits a second.")]
    public int BandwidthKbps { get; set; }
    [Description("Where the viewer is, in seconds from the start.")]
    public double PositionSeconds { get; set; }
    [Description("How long the title is, in seconds.")]
    public double DurationSeconds { get; set; }
    [Description("Whether it is paused.")]
    public bool IsPaused { get; set; }
}

public class ApiHistoryEntryVM
{
    [Description("The play's id.")]
    public Guid SessionId { get; set; }
    [Description("The title that was played. Empty when it is no longer on the server.")]
    public ApiMediaVM? Media { get; set; }
    [Description("The id of the profile that watched.")]
    public Guid? ProfileId { get; set; }
    [Description("The name of the profile that watched.")]
    public string ProfileName { get; set; } = string.Empty;
    [Description("The name of the account the profile is on.")]
    public string? AccountName { get; set; }
    [Description("The app it was played in.")]
    public string Client { get; set; } = string.Empty;
    [Description("The device's name.")]
    public string Device { get; set; } = string.Empty;
    [Description("The network address the device connected from.")]
    public string? Address { get; set; }
    [Description("Roughly where that address is, or Local Network.")]
    public string? Location { get; set; }
    [Description("How it was sent: DirectPlay, Remux or Transcode.")]
    public string PlayMethod { get; set; } = string.Empty;
    [Description("When it started.")]
    public DateTime StartedAt { get; set; }
    [Description("When it was last playing.")]
    public DateTime StoppedAt { get; set; }
    [Description("How many minutes were watched.")]
    public int WatchedMinutes { get; set; }
    [Description("How many minutes it was paused.")]
    public int PausedMinutes { get; set; }
    [Description("How far through the title the viewer got, from 0 to 100.")]
    public int PercentComplete { get; set; }
}

public class ApiPage<T>
{
    [Description("The entries on this page.")]
    public List<T> Items { get; set; } = new();
    [Description("How many entries were skipped before this page.")]
    public int Offset { get; set; }
    [Description("The most entries a page holds, as asked for.")]
    public int Limit { get; set; }
    [Description("How many entries match in all. There is another page while offset + limit is below it.")]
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
    [Description("The profile's id, as activity and history give it.")]
    public Guid Id { get; set; }
    [Description("The profile's name.")]
    public string Name { get; set; } = string.Empty;
    [Description("The name of the account it is on.")]
    public string AccountName { get; set; } = string.Empty;
}

public class ApiWatchStateVM
{
    [Description("The title's id.")]
    public Guid MediaId { get; set; }
    [Description("Whether it counts as watched. For a show or season, whether every episode is.")]
    public bool IsWatched { get; set; }
    [Description("Where the profile stopped, in seconds from the start.")]
    public double PositionSeconds { get; set; }
    [Description("How long the title is, in seconds.")]
    public double? DurationSeconds { get; set; }
    [Description("When the profile last played it.")]
    public DateTime? LastPlayedAt { get; set; }
    [Description("For a show or season, how many episodes are watched.")]
    public int? WatchedEpisodes { get; set; }
    [Description("For a show or season, how many episodes there are.")]
    public int? TotalEpisodes { get; set; }
}

public class ApiContinueWatchingVM
{
    [Description("The title to carry on with.")]
    public ApiMediaVM Media { get; set; } = new();
    [Description("Where the profile stopped, in seconds from the start.")]
    public double PositionSeconds { get; set; }
    [Description("How long the title is, in seconds.")]
    public double? DurationSeconds { get; set; }
}

public class ApiRequestVM
{
    [Description("The request's id.")]
    public Guid Id { get; set; }
    [Description("The requested title's name.")]
    public string Title { get; set; } = string.Empty;
    [Description("Movie or TvShow.")]
    public string Type { get; set; } = string.Empty;
    [Description("The title's TMDB id.")]
    public string? TmdbId { get; set; }
    [Description("Where the request is: Pending, Approved, Denied, Processing or Available.")]
    public string Status { get; set; } = string.Empty;
    [Description("Whether it was approved without waiting for the admin.")]
    public bool AutoApproved { get; set; }
    [Description("When it was made.")]
    public DateTime CreatedAt { get; set; }
    [Description("The names of the profiles that asked for it.")]
    public List<string> RequestedBy { get; set; } = new();
    [Description("The title's poster.")]
    public string? PosterUrl { get; set; }
}

public class ApiCreateRequest
{
    [JsonConverter(typeof(StringOrNumberJsonConverter))]
    public string TmdbId { get; set; } = string.Empty;

    [Description("movie or show.")]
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
    [Description("What came of it.")]
    public ApiRequestOutcome Outcome { get; set; }
    [Description("The same in a sentence a person can read.")]
    public string Message { get; set; } = string.Empty;
    [Description("The request, when there is one.")]
    public ApiRequestVM? Request { get; set; }
    [Description("The title's id on this server, when it is already there.")]
    public Guid? MediaId { get; set; }
}

public class ApiStopStreamRequest
{
    [Description("A message to show the viewer. Leave it out to show none.")]
    public string? Message { get; set; }
}

public static class PublicApi
{
    public const string Version = "1";
    public const string BasePath = "/api/v1";
}
