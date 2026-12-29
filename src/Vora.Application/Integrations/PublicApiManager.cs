using Vora.Application.Discovery;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Updates;
using Vora.Application.Watchlist;
using Vora.Domain.Enums;

namespace Vora.Application.Integrations;

public interface IPublicApiManager
{
    Task<ApiServerVM> GetServerAsync(string keyName, IReadOnlyList<string> scopes);

    Task<List<ApiSessionVM>> GetActivityAsync();

    Task<ApiPage<ApiHistoryEntryVM>> GetHistoryAsync(ApiPaging paging, Guid? profileId, DateTime? since);

    Task<bool> StopStreamAsync(Guid sessionId, string? message);

    Task<ApiPage<ApiRequestVM>> GetRequestsAsync(RequestStatus? status, ApiPaging paging);

    Task<ApiRequestVM?> GetRequestAsync(Guid id);

    Task<ApiCreateRequestResultVM> CreateRequestAsync(Guid profileId, Guid accountId, MediaAccessFilter access, ApiCreateRequest request, CancellationToken cancellationToken = default);

    Task<List<ApiContinueWatchingVM>> GetContinueWatchingAsync(Guid profileId, MediaAccessFilter access, int limit);

    Task<ApiWatchedOutcome> SetWatchedAsync(Guid profileId, Guid itemId, MediaAccessFilter access, bool watched);
}

public enum ApiWatchedOutcome
{
    Done,
    NotFound,
    NotAVideo
}

public class PublicApiManager(
    IStreamManager streams,
    IPublicMediaQueries media,
    IRequestManager requests,
    IRequestRepository requestRepository,
    IWatchlistManager watchlist,
    IDiscoveryManager discovery,
    IUserMediaStateRepository mediaStates,
    IUserMediaStateManager watchState,
    IStreamCommandManager commands,
    ServerUpdateState updates,
    ISystemSettingsRepository settings) : IPublicApiManager
{
    public const int MaxContinueWatching = 50;

    public const string TmdbIdMustBeWhole = "tmdbId must be a positive whole number.";
    public const int MostTmdbIdDigits = 18;
    public const string TmdbIdPattern = "^0*[1-9][0-9]{0,17}$";
    public const long LargestTmdbId = 999_999_999_999_999_999;
    private const string TmdbDiscovery = "tmdb_discovery";
    private const string MovieType = "Movie";
    private const string ShowType = "TvShow";

    public async Task<ApiServerVM> GetServerAsync(string keyName, IReadOnlyList<string> scopes)
    {
        var server = await settings.GetSettingsAsync();
        int? activeStreams = scopes.Contains(ApiScopes.ActivityRead) ? (await streams.GetNowPlayingSessionsAsync()).Count : null;
        return new ApiServerVM
        {
            Name = server.ServerName,
            ServerId = server.ServerId.ToString(),
            Version = ServerVersion.Read(typeof(PublicApiManager).Assembly).Version,
            KeyName = keyName,
            Scopes = scopes.ToList(),
            ActiveStreams = activeStreams,
            UpdateAvailable = updates.NewerVersion
        };
    }

    public async Task<List<ApiSessionVM>> GetActivityAsync()
    {
        var sessions = await streams.GetNowPlayingSessionsAsync();
        var titles = await TitlesAsync(sessions.Select(s => s.MediaId));
        return sessions.Select(s => new ApiSessionVM
        {
            SessionId = s.SessionId,
            Media = titles.GetValueOrDefault(s.MediaId),
            ProfileId = s.ProfileId,
            ProfileName = s.UserName,
            AccountName = s.AccountName,
            Client = s.ClientName,
            Device = s.DeviceName,
            DeviceType = s.DeviceType,
            Address = NullIfBlank(s.IpAddress),
            PlayMethod = s.Strategy,
            VideoDecision = NullIfBlank(s.VideoStrategy),
            AudioDecision = NullIfBlank(s.AudioStrategy),
            SourceResolution = s.Resolution,
            SourceHdr = s.HdrType,
            OutputResolution = s.OutputResolution,
            OutputHdr = s.OutputHdrType,
            VideoCodec = NullIfBlank(s.VideoCodec),
            AudioCodec = NullIfBlank(s.AudioCodec),
            BandwidthKbps = s.BandwidthKbps,
            PositionSeconds = s.CurrentPosition,
            DurationSeconds = s.DurationSeconds,
            IsPaused = s.IsPaused
        }).ToList();
    }

    public async Task<ApiPage<ApiHistoryEntryVM>> GetHistoryAsync(ApiPaging paging, Guid? profileId, DateTime? since)
    {
        var (rows, total) = await streams.GetGroupedHistoryAsync(1, paging.Limit, string.Empty, profileId, since: since, offset: paging.Offset);
        var titles = await TitlesAsync(rows.Select(r => r.MediaId));
        return paging.Page(rows.Select(r => HistoryEntry(r, titles)).ToList(), total);
    }

    public Task<bool> StopStreamAsync(Guid sessionId, string? message) => commands.SendAsync(sessionId, StreamCommandManager.Stop, message);

    public async Task<ApiPage<ApiRequestVM>> GetRequestsAsync(RequestStatus? status, ApiPaging paging)
    {
        var matching = (await requests.GetAllRequestsAsync())
            .Where(r => status == null || r.Status == (int)status.Value)
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .ToList();
        return paging.Page(matching.Skip(paging.Offset).Take(paging.Limit).Select(Request).ToList(), matching.Count);
    }

    public async Task<ApiRequestVM?> GetRequestAsync(Guid id) =>
        await requestRepository.GetRequestViewAsync(id) is { } request ? Request(request) : null;

    public async Task<ApiCreateRequestResultVM> CreateRequestAsync(Guid profileId, Guid accountId, MediaAccessFilter access, ApiCreateRequest request, CancellationToken cancellationToken = default)
    {
        var tmdbId = request.TmdbId;
        var type = NormalizedType(request.Type);
        if (tmdbId.Length == 0 || type == null)
        {
            return Refused(ApiRequestOutcome.Invalid, "Send a TMDB id and a type of movie or show.");
        }
        var significant = tmdbId.TrimStart('0');
        if (!tmdbId.All(char.IsAsciiDigit) || significant.Length is 0 or > MostTmdbIdDigits)
        {
            return Refused(ApiRequestOutcome.Invalid, TmdbIdMustBeWhole);
        }
        tmdbId = significant;

        var wanted = type == MovieType ? ApiMediaType.Movie : ApiMediaType.TvShow;
        var visible = (await media.FindByExternalIdAsync(ApiExternalIdKind.Tmdb, tmdbId, access)).FirstOrDefault(m => m.Type == wanted);
        if (visible != null)
        {
            return new ApiCreateRequestResultVM { Outcome = ApiRequestOutcome.InLibrary, Message = "It is already on this server.", MediaId = visible.Id };
        }

        if (!await requests.CanRequestAsync(accountId))
        {
            return Refused(ApiRequestOutcome.NotAllowed, "The key's profile is on an account that can't request, or requests are turned off.");
        }

        var servers = await requests.GetAllServersAsync();
        if (!servers.Any(s => s.IsEnabled && s.MediaType.Equals(type, StringComparison.OrdinalIgnoreCase)))
        {
            return Refused(ApiRequestOutcome.NoServer, type == MovieType ? "No request server takes movies." : "No request server takes shows.");
        }

        var details = await discovery.GetItemDetailsAsync(TmdbDiscovery, tmdbId, type, cancellationToken);
        if (details == null)
        {
            return Refused(ApiRequestOutcome.NotFound, "TMDB has no " + (type == MovieType ? "movie" : "show") + " with that id.");
        }

        var expected = type == ShowType && details.NextAirDate != null ? details.NextAirDate : details.ReleaseDate;
        var earlier = await requestRepository.GetRequestAsync(details.ExternalId, type);
        if (!await watchlist.IsInWatchlistAsync(profileId, details.ExternalId, details.ProviderId, null))
        {
            await watchlist.ToggleAsync(profileId, new WatchlistRequest
            {
                ExternalId = details.ExternalId,
                ProviderId = details.ProviderId,
                Type = type,
                Title = details.Title,
                PosterUrl = details.PosterUrl,
                ExpectedReleaseDate = expected,
                ReleaseDate = details.ReleaseDate
            });
        }

        var outcome = await requests.ProcessWatchlistAdditionAsync(
            details.ExternalId, details.ProviderId, details.Title, type, details.PosterUrl ?? string.Empty, profileId, expected);
        if (outcome == null)
        {
            return Refused(ApiRequestOutcome.NotAllowed, "The request wasn't made.");
        }

        var saved = await requestRepository.GetRequestAsync(details.ExternalId, type);
        var result = saved == null ? null : await GetRequestAsync(saved.Id);
        if (earlier != null)
        {
            return earlier.Status == RequestStatus.Denied
                ? new ApiCreateRequestResultVM { Outcome = ApiRequestOutcome.Declined, Message = "This title was requested before and the request was declined.", Request = result }
                : new ApiCreateRequestResultVM { Outcome = ApiRequestOutcome.AlreadyRequested, Message = "It was already requested. The key's profile was added to the request.", Request = result };
        }

        return new ApiCreateRequestResultVM
        {
            Outcome = ApiRequestOutcome.Requested,
            Message = outcome.AutoApproved ? "Requested and sent to be downloaded." : "Requested. It waits for the admin to approve it.",
            Request = result
        };
    }

    public async Task<List<ApiContinueWatchingVM>> GetContinueWatchingAsync(Guid profileId, MediaAccessFilter access, int limit)
    {
        var rows = await mediaStates.GetContinueWatchingAsync(profileId, access, Math.Clamp(limit, 1, MaxContinueWatching));
        var titles = await TitlesAsync(rows.Select(r => r.Id));
        return rows
            .Where(r => titles.ContainsKey(r.Id))
            .Select(r => new ApiContinueWatchingVM { Media = titles[r.Id], PositionSeconds = r.ResumePositionSeconds, DurationSeconds = r.DurationSeconds })
            .ToList();
    }

    public async Task<ApiWatchedOutcome> SetWatchedAsync(Guid profileId, Guid itemId, MediaAccessFilter access, bool watched)
    {
        var item = (await media.GetAsync([itemId], access)).FirstOrDefault();
        if (item == null) return ApiWatchedOutcome.NotFound;
        if (item.Type == ApiMediaType.Track) return ApiWatchedOutcome.NotAVideo;

        await watchState.SetMediaPlayedStateAsync(itemId, profileId, watched);
        return ApiWatchedOutcome.Done;
    }

    private async Task<Dictionary<Guid, ApiMediaVM>> TitlesAsync(IEnumerable<Guid> ids)
    {
        var list = ids.Where(id => id != Guid.Empty).Distinct().ToList();
        return (await media.GetAsync(list)).ToDictionary(m => m.Id);
    }

    private static ApiHistoryEntryVM HistoryEntry(HistorySessionDto row, IReadOnlyDictionary<Guid, ApiMediaVM> titles) => new()
    {
        SessionId = Guid.TryParse(row.Id, out var id) ? id : Guid.Empty,
        Media = titles.GetValueOrDefault(row.MediaId),
        ProfileId = row.ProfileId,
        ProfileName = row.UserName,
        AccountName = row.AccountName,
        Client = row.Platform,
        Device = row.Player,
        Address = NullIfBlank(row.IpAddress),
        Location = row.Location,
        PlayMethod = row.Strategy,
        StartedAt = ParseDate(row.StartedAt),
        StoppedAt = ParseDate(row.StoppedAt),
        WatchedMinutes = row.DurationMinutes,
        PausedMinutes = row.PausedMinutes,
        PercentComplete = row.PercentComplete
    };

    private static ApiRequestVM Request(MediaRequestVM request) => new()
    {
        Id = request.Id,
        Title = request.Title,
        Type = request.Type,
        TmdbId = RequestFacts.TmdbId(request),
        Status = RequestFacts.Status(request),
        AutoApproved = request.AutoApproved,
        CreatedAt = request.CreatedAt,
        RequestedBy = RequestFacts.RequestedBy(request),
        PosterUrl = request.PosterUrl
    };

    private static ApiCreateRequestResultVM Refused(ApiRequestOutcome outcome, string message) =>
        new() { Outcome = outcome, Message = message };

    private static string? NormalizedType(string? type) => ApiMediaTypes.Parse(type) switch
    {
        ApiMediaType.Movie => MovieType,
        ApiMediaType.TvShow => ShowType,
        _ => null
    };

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed) ? parsed : default;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
