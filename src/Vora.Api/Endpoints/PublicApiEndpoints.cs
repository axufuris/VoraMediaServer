using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Integrations;
using Vora.Application.Libraries;
using Vora.Application.Tasks;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public static class PublicApiPolicies
{
    public const string AnyKey = "PublicApi";
    public const string Description = "PublicApiDescription";

    public static string For(string scope) => "PublicApi:" + scope;
}

public static class PublicApiEndpoints
{
    public const string DocumentName = "public-v1";

    private const int DefaultContinueWatching = 20;
    private const int MinimumSearchLength = 2;

    public static IEndpointRouteBuilder MapPublicApiEndpoints(this IEndpointRouteBuilder routes)
    {
        var v1 = routes.MapGroup(PublicApi.BasePath).RequireRateLimiting(VoraRateLimitPolicies.PublicApi);

        v1.MapGet("/openapi.json", PublicApiDescription.WriteAsync)
            .RequireAuthorization(PublicApiPolicies.Description)
            .ExcludeFromDescription();

        var server = v1.MapGroup("/server").WithTags("Server").RequireAuthorization(PublicApiPolicies.AnyKey);
        server.MapGet("/", GetServerAsync)
            .WithName("GetServer")
            .WithSummary("Get the server's name and version")
            .WithDescription("Any key can call this, so it is a good first test. It also gives the key's name and permissions, a newer Vora version when the server knows of one and, with activity:read, how many videos are playing.")
            .Produces<ApiServerVM>();

        var activity = v1.MapGroup("/activity").WithTags("Activity").RequireAuthorization(PublicApiPolicies.AnyKey);
        activity.MapGet("/", GetActivityAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.ActivityRead))
            .WithName("ListActivity")
            .WithSummary("See what is playing now")
            .WithDescription("Every video playing on the server, on every account. Music is not listed.")
            .Produces<List<ApiSessionVM>>();
        activity.MapPost("/{sessionId:guid}/stop", StopStreamAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.ActivityControl))
            .WithName("StopPlayback")
            .WithSummary("Stop a stream")
            .WithDescription("Stops a video that is playing, with a message for the viewer if you send one.")
            .Produces(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status404NotFound);

        var history = v1.MapGroup("/history").WithTags("Activity").RequireAuthorization(PublicApiPolicies.AnyKey);
        history.MapGet("/", GetHistoryAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.ActivityRead))
            .WithName("ListHistory")
            .WithSummary("See the watch history")
            .WithDescription("What was watched on every account, newest first, a page at a time. Plays of one title by one profile on one device in a day are one entry.")
            .Produces<ApiPage<ApiHistoryEntryVM>>();

        var profiles = v1.MapGroup("/profiles").WithTags("Activity").RequireAuthorization(PublicApiPolicies.AnyKey);
        profiles.MapGet("/", GetProfilesAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.ActivityRead))
            .WithName("ListProfiles")
            .WithSummary("List the profiles")
            .WithDescription("Every profile on the server with its account's name, to put names to the profile ids in activity and history.")
            .Produces<List<ApiProfileVM>>();

        var libraries = v1.MapGroup("/libraries").WithTags("Libraries").RequireAuthorization(PublicApiPolicies.AnyKey);
        libraries.MapGet("/", GetLibrariesAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("ListVisibleLibraries")
            .WithSummary("List the libraries")
            .WithDescription("The libraries the key's profile can open, with how many titles of each kind they hold.")
            .Produces<List<ApiLibraryVM>>();
        libraries.MapGet("/{libraryId:guid}/items", GetLibraryItemsAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("ListLibraryTitles")
            .WithSummary("List a library's titles")
            .WithDescription("A library's movies and shows (songs in a music library) by title, a page at a time. Use type to list one kind instead.")
            .WithMetadata(PublicApiDescription.MediaTypeQuery.Marker)
            .Produces<ApiPage<ApiMediaVM>>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        libraries.MapPost("/{libraryId:guid}/scan", ScanLibraryAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryScan))
            .WithName("ScanLibrary")
            .WithSummary("Scan a library for new files")
            .WithDescription("Starts a scan of a library. The answer comes at once and the scan carries on in the background.")
            .Produces(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status404NotFound);

        var items = v1.MapGroup("/items").WithTags("Libraries").RequireAuthorization(PublicApiPolicies.AnyKey);
        items.MapGet("/recently-added", GetRecentlyAddedAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("ListRecentlyAdded")
            .WithSummary("See what was added lately")
            .WithDescription("The newest movies, shows and episodes, a page at a time. Use type to list one kind instead.")
            .WithMetadata(PublicApiDescription.MediaTypeQuery.Marker)
            .Produces<ApiPage<ApiMediaVM>>()
            .Produces(StatusCodes.Status400BadRequest);
        items.MapGet("/lookup", LookupAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("LookupItems")
            .WithSummary("Find a title by its TMDB, TVDB or IMDb id")
            .WithDescription("Send exactly one of the three ids. The answer is a list, because a title can be in several libraries.")
            .Produces<List<ApiMediaVM>>()
            .Produces(StatusCodes.Status400BadRequest);
        items.MapGet("/search", SearchAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("SearchItems")
            .WithSummary("Search for a title by name")
            .WithDescription("Movies, shows, episodes and songs whose name holds every word you send, a page at a time.")
            .Produces<ApiPage<ApiMediaVM>>();
        items.MapGet("/{itemId:guid}", GetItemAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("GetItem")
            .WithSummary("Get one title")
            .WithDescription("A movie, show, season, episode or song by its id on this server.")
            .Produces<ApiMediaVM>()
            .Produces(StatusCodes.Status404NotFound);
        items.MapGet("/{itemId:guid}/children", GetChildrenAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("ListItemChildren")
            .WithSummary("List a show's seasons or a season's episodes")
            .WithDescription("In order. Other titles answer with an empty list.")
            .Produces<List<ApiMediaVM>>()
            .Produces(StatusCodes.Status404NotFound);
        items.MapGet("/{itemId:guid}/state", GetWatchStateAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("GetItemWatchState")
            .WithSummary("See whether a title is watched")
            .WithDescription("For the key's own profile: whether it is watched, where the profile stopped and when it last played it.")
            .Produces<ApiWatchStateVM>()
            .Produces(StatusCodes.Status404NotFound);
        items.MapPost("/{itemId:guid}/watched", MarkWatchedAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.WatchedWrite))
            .WithName("MarkItemWatched")
            .WithSummary("Mark a title watched")
            .WithDescription("For the key's own profile. A show or season marks every episode in it.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        items.MapDelete("/{itemId:guid}/watched", MarkUnwatchedAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.WatchedWrite))
            .WithName("MarkItemUnwatched")
            .WithSummary("Mark a title unwatched")
            .WithDescription("For the key's own profile. A show or season marks every episode in it.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        var continueWatching = v1.MapGroup("/continue-watching").WithTags("Libraries").RequireAuthorization(PublicApiPolicies.AnyKey);
        continueWatching.MapGet("/", GetContinueWatchingAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.LibraryRead))
            .WithName("ListContinueWatchingTitles")
            .WithSummary("See Continue Watching")
            .WithDescription("The key's own profile's Continue Watching row, as Home shows it.")
            .Produces<List<ApiContinueWatchingVM>>();

        var requests = v1.MapGroup("/requests").WithTags("Requests").RequireAuthorization(PublicApiPolicies.AnyKey);
        requests.MapGet("/", GetRequestsAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.RequestsRead))
            .WithName("ListRequests")
            .WithSummary("List the requests")
            .WithDescription("Every request for a movie or show, newest first, a page at a time.")
            .Produces<ApiPage<ApiRequestVM>>();
        requests.MapGet("/{requestId:guid}", GetRequestAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.RequestsRead))
            .WithName("GetRequest")
            .WithSummary("Get one request")
            .WithDescription("A request by its id, to see how far it has come.")
            .Produces<ApiRequestVM>()
            .Produces(StatusCodes.Status404NotFound);
        requests.MapPost("/", CreateRequestAsync)
            .RequireAuthorization(PublicApiPolicies.For(ApiScopes.RequestsWrite))
            .WithName("CreateRequest")
            .WithSummary("Request a movie or show")
            .WithDescription("Send both the TMDB id and the type. The request is made as the key's profile, so its account's approval rules decide whether it is sent at once or waits for the admin. The title also goes on that profile's watchlist.")
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status201Created)
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status200OK)
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status400BadRequest)
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status403Forbidden)
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status404NotFound)
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status409Conflict)
            .Produces<ApiCreateRequestResultVM>(StatusCodes.Status422UnprocessableEntity);

        return routes;
    }

    private static bool TryReadType(string? value, out ApiMediaType? type)
    {
        type = string.IsNullOrWhiteSpace(value) ? null : ApiMediaTypes.FromQuery(value);
        return string.IsNullOrWhiteSpace(value) || type != null;
    }

    private static IResult UnknownType() => Results.BadRequest(new { error = "type is one of " + ApiMediaTypes.Accepted + "." });

    private static IResult NoTitle() => Results.NotFound(new { error = "No title with that id, or the key's profile can't open it." });

    private static async Task<IResult> SetWatchedAsync(Guid itemId, bool watched, ClaimsPrincipal user, IPublicApiManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Unauthorized();

        return await manager.SetWatchedAsync(profileId.Value, itemId, user.GetMediaAccessFilter(), watched) switch
        {
            ApiWatchedOutcome.Done => Results.NoContent(),
            ApiWatchedOutcome.NotAVideo => Results.BadRequest(new { error = "Only movies, shows, seasons and episodes can be marked watched." }),
            _ => NoTitle()
        };
    }

    private static async Task<IResult> GetServerAsync(ClaimsPrincipal user, IPublicApiManager manager) =>
        Results.Ok(await manager.GetServerAsync(user.GetApiKeyName(), user.GetApiScopes()));

    private static async Task<IResult> GetActivityAsync(IPublicApiManager manager) =>
        Results.Ok(await manager.GetActivityAsync());

    private static async Task<IResult> StopStreamAsync([Description("The stream's id, from the list of what is playing.")] Guid sessionId, OptionalJsonBody<ApiStopStreamRequest> body, IPublicApiManager manager) =>
        await manager.StopStreamAsync(sessionId, body.Value?.Message)
            ? Results.Accepted()
            : Results.NotFound(new { error = "No stream with that id is playing." });

    private static async Task<IResult> GetHistoryAsync(
        [FromQuery, Description("How many entries to skip. 0 unless you say otherwise.")] int? offset,
        [FromQuery, Description("How many entries to answer with, at most 100. 25 unless you say otherwise.")] int? limit,
        [FromQuery, Description("Only what this profile watched.")] Guid? profileId,
        [FromQuery, Description("Only what was played at or after this time.")] DateTime? since,
        IPublicApiManager manager) =>
        Results.Ok(await manager.GetHistoryAsync(ApiPaging.From(offset, limit), profileId, since));

    private static async Task<IResult> GetProfilesAsync(IPublicMediaQueries queries) =>
        Results.Ok(await queries.GetProfilesAsync());

    private static async Task<IResult> GetLibrariesAsync(ClaimsPrincipal user, IPublicMediaQueries queries) =>
        Results.Ok(await queries.GetLibrariesAsync(user.GetMediaAccessFilter()));

    private static async Task<IResult> GetLibraryItemsAsync(
        [Description("The library's id, from the list of libraries.")] Guid libraryId,
        [FromQuery] string? type,
        [FromQuery, Description("How many entries to skip. 0 unless you say otherwise.")] int? offset,
        [FromQuery, Description("How many entries to answer with, at most 100. 25 unless you say otherwise.")] int? limit,
        ClaimsPrincipal user,
        IPublicMediaQueries queries)
    {
        if (!TryReadType(type, out var kind)) return UnknownType();

        var page = await queries.LibraryItemsAsync(libraryId, user.GetMediaAccessFilter(), kind, ApiPaging.From(offset, limit));
        return page != null ? Results.Ok(page) : Results.NotFound(new { error = "No library with that id, or the key's profile can't open it." });
    }

    private static async Task<IResult> ScanLibraryAsync([Description("The library's id, from the list of libraries.")] Guid libraryId, ITaskQueueManager taskQueue, ILibraryManager libraries)
    {
        var library = await libraries.GetLibraryByIdAsync(libraryId);
        if (library == null) return Results.NotFound(new { error = "No library has that id." });

        taskQueue.QueueScanLibrary(libraryId, library.Name);
        return Results.Accepted();
    }

    private static async Task<IResult> GetRecentlyAddedAsync(
        [FromQuery, Description("Only titles in this library.")] Guid? libraryId,
        [FromQuery] string? type,
        [FromQuery, Description("How many entries to skip. 0 unless you say otherwise.")] int? offset,
        [FromQuery, Description("How many entries to answer with, at most 100. 25 unless you say otherwise.")] int? limit,
        ClaimsPrincipal user,
        IPublicMediaQueries queries)
    {
        if (!TryReadType(type, out var kind)) return UnknownType();

        return Results.Ok(await queries.RecentlyAddedAsync(user.GetMediaAccessFilter(), libraryId, kind, ApiPaging.From(offset, limit)));
    }

    private static async Task<IResult> LookupAsync(
        [FromQuery, Description("The title's id on TMDB, a whole number.")] string? tmdbId,
        [FromQuery, Description("The title's id on TVDB.")] string? tvdbId,
        [FromQuery, Description("The title's id on IMDb, such as tt1160419.")] string? imdbId,
        ClaimsPrincipal user,
        IPublicMediaQueries queries)
    {
        var given = new (ApiExternalIdKind Kind, string? Value)[] { (ApiExternalIdKind.Tmdb, tmdbId), (ApiExternalIdKind.Tvdb, tvdbId), (ApiExternalIdKind.Imdb, imdbId) }
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .ToList();
        if (given.Count != 1) return Results.BadRequest(new { error = "Send exactly one of tmdbId, tvdbId or imdbId." });

        var (kind, value) = given[0];
        var id = (value ?? string.Empty).Trim();
        if (kind == ApiExternalIdKind.Tmdb && !ApiTmdbIds.TryNormalize(id, out id)) return Results.BadRequest(new { error = PublicApiManager.TmdbIdMustBeWhole });
        return Results.Ok(await queries.FindByExternalIdAsync(kind, id, user.GetMediaAccessFilter()));
    }

    private static async Task<IResult> SearchAsync([FromQuery, Description("The words to look for, at least 2 characters.")] string? q, [FromQuery, Description("How many entries to skip. 0 unless you say otherwise.")] int? offset, [FromQuery, Description("How many entries to answer with, at most 100. 25 unless you say otherwise.")] int? limit, ClaimsPrincipal user, IPublicMediaQueries queries)
    {
        var paging = ApiPaging.From(offset, limit);
        var text = q?.Trim() ?? string.Empty;
        if (text.Length < MinimumSearchLength) return Results.Ok(paging.Page(new List<ApiMediaVM>(), 0));

        return Results.Ok(await queries.SearchAsync(text, user.GetMediaAccessFilter(), paging));
    }

    private static async Task<IResult> GetItemAsync([Description("The title's id on this server.")] Guid itemId, ClaimsPrincipal user, IPublicMediaQueries queries)
    {
        var item = (await queries.GetAsync([itemId], user.GetMediaAccessFilter())).FirstOrDefault();
        return item != null ? Results.Ok(item) : NoTitle();
    }

    private static async Task<IResult> GetChildrenAsync([Description("The title's id on this server.")] Guid itemId, ClaimsPrincipal user, IPublicMediaQueries queries)
    {
        var children = await queries.ChildrenAsync(itemId, user.GetMediaAccessFilter());
        return children != null ? Results.Ok(children) : NoTitle();
    }

    private static async Task<IResult> GetWatchStateAsync([Description("The title's id on this server.")] Guid itemId, ClaimsPrincipal user, IPublicMediaQueries queries)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Unauthorized();

        var state = await queries.WatchStateAsync(profileId.Value, itemId, user.GetMediaAccessFilter());
        return state != null ? Results.Ok(state) : NoTitle();
    }

    private static Task<IResult> MarkWatchedAsync([Description("The title's id on this server.")] Guid itemId, ClaimsPrincipal user, IPublicApiManager manager) =>
        SetWatchedAsync(itemId, true, user, manager);

    private static Task<IResult> MarkUnwatchedAsync([Description("The title's id on this server.")] Guid itemId, ClaimsPrincipal user, IPublicApiManager manager) =>
        SetWatchedAsync(itemId, false, user, manager);

    private static async Task<IResult> GetContinueWatchingAsync([FromQuery, Description("How many titles to answer with, at most 50. 20 unless you say otherwise.")] int? limit, ClaimsPrincipal user, IPublicApiManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null) return Results.Unauthorized();

        return Results.Ok(await manager.GetContinueWatchingAsync(profileId.Value, user.GetMediaAccessFilter(), limit ?? DefaultContinueWatching));
    }

    private static async Task<IResult> GetRequestsAsync([FromQuery, Description("Only requests that are at this point.")] RequestStatus? status, [FromQuery, Description("How many entries to skip. 0 unless you say otherwise.")] int? offset, [FromQuery, Description("How many entries to answer with, at most 100. 25 unless you say otherwise.")] int? limit, IPublicApiManager manager) =>
        Results.Ok(await manager.GetRequestsAsync(status, ApiPaging.From(offset, limit)));

    private static async Task<IResult> GetRequestAsync([Description("The request's id.")] Guid requestId, IPublicApiManager manager)
    {
        var request = await manager.GetRequestAsync(requestId);
        return request != null ? Results.Ok(request) : Results.NotFound(new { error = "No request has that id." });
    }

    private static async Task<IResult> CreateRequestAsync([FromBody] ApiCreateRequest request, ClaimsPrincipal user, IPublicApiManager manager, CancellationToken cancellationToken)
    {
        var profileId = user.GetProfileId();
        var accountId = user.GetAccountId();
        if (profileId == null || accountId == null) return Results.Unauthorized();

        var result = await manager.CreateRequestAsync(profileId.Value, accountId.Value, user.GetMediaAccessFilter(), request, cancellationToken);
        return result.Outcome switch
        {
            ApiRequestOutcome.Requested => Results.Json(result, statusCode: StatusCodes.Status201Created),
            ApiRequestOutcome.AlreadyRequested => Results.Json(result, statusCode: StatusCodes.Status200OK),
            ApiRequestOutcome.Declined or ApiRequestOutcome.InLibrary => Results.Conflict(result),
            ApiRequestOutcome.NotAllowed => Results.Json(result, statusCode: StatusCodes.Status403Forbidden),
            ApiRequestOutcome.NoServer => Results.UnprocessableEntity(result),
            ApiRequestOutcome.NotFound => Results.NotFound(result),
            _ => Results.BadRequest(result)
        };
    }
}
