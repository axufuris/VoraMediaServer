using Vora.Application.Integrations;
using Vora.Application.Media;

namespace Vora.Api.Endpoints;

public sealed record PublicApiExample(object? Response = null, object? Request = null)
{
    public IReadOnlyDictionary<string, object> Parameters { get; init; } = new Dictionary<string, object>();
    public IReadOnlyDictionary<int, string> Responses { get; init; } = new Dictionary<int, string>();
}

public static class PublicApiExamples
{
    private const string NoTitle = "No title has that id, or the key's profile can't open it.";
    private const string UnknownType = "The type isn't one this call knows.";

    private static readonly Guid LibraryId = Guid.Parse("5b0c6f0e-6a55-4a53-9d0c-0c3f3b1f7a10");
    private static readonly Guid MovieId = Guid.Parse("3f8b2c1d-7e4a-4b6f-8a1e-2d9c5e7f1a42");
    private static readonly Guid ShowId = Guid.Parse("8c2e4d6a-1b3f-4c5d-9e7a-6f8b0c2d4e61");
    private static readonly Guid ProfileId = Guid.Parse("c7d1a9e4-52f6-4e0b-b3a8-91f4d6c2e875");
    private static readonly Guid SessionId = Guid.Parse("e19f7b36-0d84-4c2a-a5e7-4b6c8d0f2a93");
    private static readonly Guid RequestId = Guid.Parse("a46d8f20-93b7-4e1c-8d5f-7c0e2b4a6d18");
    private static readonly DateTime Evening = new(2026, 11, 20, 19, 30, 0, DateTimeKind.Utc);

    private static readonly IReadOnlyDictionary<string, PublicApiExample> All = new Dictionary<string, PublicApiExample>
    {
        ["GetServer"] = new(new ApiServerVM
        {
            Name = "Living Room",
            Version = "1.7.0",
            ServerId = "0f6d2b84-3c1e-4a97-b5d8-7e9a1c3f5b20",
            KeyName = "Home Assistant",
            Scopes = [ApiScopes.ActivityRead, ApiScopes.LibraryRead],
            ActiveStreams = 1
        })
        {
            Responses = Answers((200, "The server and the key that asked."))
        },
        ["ListActivity"] = new(new List<ApiSessionVM> { Session() })
        {
            Responses = Answers((200, "The videos that are playing. An empty list when nothing is."))
        },
        ["StopPlayback"] = new(Request: new ApiStopStreamRequest { Message = "Dinner is ready." })
        {
            Parameters = Values(("sessionId", SessionId)),
            Responses = Answers((202, "The stream is being stopped."), (404, "No stream with that id is playing."))
        },
        ["ListHistory"] = new(Page(HistoryEntry(), 312))
        {
            Parameters = Values(("limit", 25), ("since", Evening.Date)),
            Responses = Answers((200, "A page of the history."))
        },
        ["ListProfiles"] = new(new List<ApiProfileVM> { new() { Id = ProfileId, Name = "Sam", AccountName = "Family" } })
        {
            Responses = Answers((200, "Every profile."))
        },
        ["ListVisibleLibraries"] = new(new List<ApiLibraryVM> { new() { Id = LibraryId, Name = "Movies", Type = "Movie", Movies = 842, LastAddedAt = Evening } })
        {
            Responses = Answers((200, "The libraries the key's profile can open."))
        },
        ["ListLibraryTitles"] = new(Page(Movie(), 842))
        {
            Parameters = Values(("libraryId", LibraryId), ("limit", 25)),
            Responses = Answers((200, "A page of the library's titles."), (400, UnknownType), (404, "No library has that id, or the key's profile can't open it."))
        },
        ["ScanLibrary"] = new()
        {
            Parameters = Values(("libraryId", LibraryId)),
            Responses = Answers((202, "The scan is queued."), (404, "No library has that id."))
        },
        ["ListRecentlyAdded"] = new(Page(Movie(), 842))
        {
            Parameters = Values(("type", nameof(ApiMediaType.Movie)), ("limit", 25)),
            Responses = Answers((200, "A page of the newest titles."), (400, UnknownType))
        },
        ["LookupItems"] = new(new List<ApiMediaVM> { Movie() })
        {
            Parameters = Values(("tmdbId", "438631")),
            Responses = Answers((200, "The titles with that id. An empty list when there are none."), (400, "Not exactly one id was sent, or the TMDB id isn't a whole number above zero."))
        },
        ["SearchItems"] = new(Page(Movie(), 1))
        {
            Parameters = Values(("q", "dune")),
            Responses = Answers((200, "A page of the titles found."))
        },
        ["GetItem"] = new(Movie())
        {
            Parameters = Values(("itemId", MovieId)),
            Responses = Answers((200, "The title."), (404, NoTitle))
        },
        ["ListItemChildren"] = new(new List<ApiMediaVM> { Season() })
        {
            Parameters = Values(("itemId", ShowId)),
            Responses = Answers((200, "The seasons or episodes."), (404, NoTitle))
        },
        ["GetItemWatchState"] = new(new ApiWatchStateVM { MediaId = MovieId, PositionSeconds = 2710, DurationSeconds = 9360, LastPlayedAt = Evening })
        {
            Parameters = Values(("itemId", MovieId)),
            Responses = Answers((200, "How far the key's profile is."), (404, NoTitle))
        },
        ["MarkItemWatched"] = Marking("The title is marked watched."),
        ["MarkItemUnwatched"] = Marking("The title is marked unwatched."),
        ["ListContinueWatchingTitles"] = new(new List<ApiContinueWatchingVM> { new() { Media = Movie(), PositionSeconds = 2710, DurationSeconds = 9360 } })
        {
            Responses = Answers((200, "The titles to carry on with."))
        },
        ["ListRequests"] = new(Page(Request(), 37))
        {
            Parameters = Values(("status", "Pending"), ("limit", 25)),
            Responses = Answers((200, "A page of requests."))
        },
        ["GetRequest"] = new(Request())
        {
            Parameters = Values(("requestId", RequestId)),
            Responses = Answers((200, "The request."), (404, "No request has that id."))
        },
        ["CreateRequest"] = new(
            new ApiCreateRequestResultVM { Outcome = ApiRequestOutcome.Requested, Message = "Requested. It waits for the admin to approve it.", Request = Request() },
            new ApiCreateRequest { TmdbId = "693134", Type = "movie" })
        {
            Responses = Answers(
                (201, "Requested: a new request was made."),
                (200, "AlreadyRequested: someone asked for it before. The key's profile was added to that request."),
                (400, "Invalid: the TMDB id isn't a whole number above zero, or the type isn't movie or show."),
                (403, $"NotAllowed: the account may not request, requests are turned off, or the request wasn't made. Also when the key does not have the {ApiScopes.RequestsWrite} permission."),
                (404, "NotFound: TMDB has no such title."),
                (409, "InLibrary: it is already on this server. Declined: it was asked for before and the admin declined it."),
                (422, "NoServer: no Radarr or Sonarr server is set up for that type."))
        }
    };

    public static PublicApiExample For(string? operationId) =>
        operationId != null && All.TryGetValue(operationId, out var example) ? example : new PublicApiExample();

    private static Dictionary<int, string> Answers(params (int Code, string Description)[] answers) => answers.ToDictionary(a => a.Code, a => a.Description);

    private static Dictionary<string, object> Values(params (string Name, object Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);

    private static ApiPage<T> Page<T>(T item, int total) => ApiPaging.From(null, null).Page([item], total);

    private static PublicApiExample Marking(string done) => new()
    {
        Parameters = Values(("itemId", MovieId)),
        Responses = Answers((204, done), (400, "It is a song. Only movies, shows, seasons and episodes can be marked."), (404, NoTitle))
    };

    private static ApiMediaVM Movie() => new()
    {
        Id = MovieId,
        Type = ApiMediaType.Movie,
        Title = "Dune",
        Year = 2021,
        ReleaseDate = new DateOnly(2021, 10, 22),
        ContentRating = "PG-13",
        Overview = "A young heir's family takes over a dangerous desert planet.",
        LibraryId = LibraryId,
        LibraryName = "Movies",
        Ids = new MediaExternalIds { TmdbId = "438631", ImdbId = "tt1160419" },
        DurationSeconds = 9360,
        PosterUrl = "/api/artwork/custom/dune.jpg",
        AddedAt = Evening
    };

    private static ApiMediaVM Season() => new()
    {
        Id = Guid.Parse("d52b7e90-4f6c-4183-a9d2-0e8c6a4f2b17"),
        Type = ApiMediaType.Season,
        Title = "Season 1",
        Year = 2022,
        ReleaseDate = new DateOnly(2022, 2, 18),
        LibraryId = Guid.Parse("91e3c5a7-2d4f-4b68-8c0a-5f7e9b1d3a64"),
        LibraryName = "TV Shows",
        ShowId = ShowId,
        ShowTitle = "Severance",
        ShowIds = new MediaExternalIds { TmdbId = "95396", ImdbId = "tt11280740" },
        SeasonNumber = 1,
        AddedAt = Evening
    };

    private static ApiSessionVM Session() => new()
    {
        SessionId = SessionId,
        Media = Movie(),
        ProfileId = ProfileId,
        ProfileName = "Sam",
        AccountName = "Family",
        Client = "Vora for Android TV",
        Device = "Living Room TV",
        DeviceType = "TV",
        Address = "192.168.1.40",
        PlayMethod = "Transcode",
        VideoDecision = "Transcode",
        AudioDecision = "DirectStream",
        SourceResolution = "4K",
        SourceHdr = "HDR10",
        OutputResolution = "1080p",
        OutputHdr = "SDR",
        VideoCodec = "hevc",
        AudioCodec = "eac3",
        BandwidthKbps = 8000,
        PositionSeconds = 2710,
        DurationSeconds = 9360
    };

    private static ApiHistoryEntryVM HistoryEntry() => new()
    {
        SessionId = SessionId,
        Media = Movie(),
        ProfileId = ProfileId,
        ProfileName = "Sam",
        AccountName = "Family",
        Client = "Vora for Android TV",
        Device = "Living Room TV",
        Address = "192.168.1.40",
        Location = "Local Network",
        PlayMethod = "DirectPlay",
        StartedAt = Evening,
        StoppedAt = Evening.AddMinutes(50),
        WatchedMinutes = 45,
        PausedMinutes = 5,
        PercentComplete = 29
    };

    private static ApiRequestVM Request() => new()
    {
        Id = RequestId,
        Title = "Dune: Part Two",
        Type = "Movie",
        TmdbId = "693134",
        Status = "Pending",
        CreatedAt = Evening,
        RequestedBy = ["Sam"]
    };
}
