using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Api.Middleware;
using Vora.Application.Books;
using Vora.Application.Books.Activity;
using Vora.Application.Books.Details;
using Vora.Application.Books.Stats;
using Vora.Application.Comics;
using Vora.Application.Comics.Details;
using Vora.Application.Comics.Panels;
using Vora.Application.Comics.Scanning;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public class SaveComicPlaceDto
{
    public int PageIndex { get; set; }
    public double? SecondsAgo { get; set; }
    public string? Voice { get; set; }
}

public class SetComicSeriesFinishedDto
{
    public bool Finished { get; set; } = true;
    public Guid? ThroughIssueId { get; set; }
}

public class SaveComicPanelsDto
{
    public List<ComicPanelVM>? Panels { get; set; }
}

public class SaveComicCreditsPageDto
{
    public bool IsCredits { get; set; }
}

public class ChooseComicMatchDto
{
    public string ProviderId { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
}

public static class ComicEndpoints
{
    public static IEndpointRouteBuilder MapComicEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/comics").WithTags("Comics").RequireAuthorization();

        group.MapGet("/series", ListSeriesAsync).WithName("ListComicSeries").Produces<ComicSeriesPageVM>(StatusCodes.Status200OK);
        group.MapGet("/series/{seriesId:guid}", GetSeriesAsync).WithName("GetComicSeries").Produces<ComicSeriesDetailsVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/series/{seriesId:guid}/finished", SetSeriesFinishedAsync).WithName("SetComicSeriesFinished").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/series/{seriesId:guid}/refresh-details", RefreshDetailsAsync).WithName("RefreshComicDetails").RequireAuthorization("AdminOnly").Produces(StatusCodes.Status202Accepted).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/runs/{runId:guid}/matches", FindMatchesAsync).WithName("FindComicMatches").RequireAuthorization("AdminOnly").Produces<ComicMatchesVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        BookEndpoints.MapLookup(group.MapPost("/runs/{runId:guid}/match", ChooseMatchAsync), "ChooseComicMatch");
        group.MapGet("/issues", ListIssuesAsync).WithName("ListComicIssues").Produces<ComicIssuePageVM>(StatusCodes.Status200OK);
        group.MapGet("/issues/{issueId:guid}", GetIssueAsync).WithName("GetComicIssue").Produces<ComicIssueDetailsVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/issues/{issueId:guid}/pages", GetPagesAsync)
            .WithName("GetComicPages")
            .Produces<ComicPagesVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        MapPageEdit(group.MapPut("/issues/{issueId:guid}/versions/{versionId:guid}/pages/{index:int}/panels", SavePanelsAsync), "SaveComicPagePanels");
        MapPageEdit(group.MapPut("/issues/{issueId:guid}/versions/{versionId:guid}/pages/{index:int}/credits", SaveCreditsAsync), "SaveComicCreditsPage");

        group.MapGet("/misnamed-files", ListMisnamedFilesAsync).RequireAuthorization("AdminOnly").WithName("ListMisnamedComicFiles").Produces<List<MisnamedComicFileVM>>(StatusCodes.Status200OK);
        group.MapGet("/topics", ListTopicsAsync).WithName("ListComicTopics").Produces<List<ComicTopicVM>>(StatusCodes.Status200OK);
        group.MapGet("/picture-credits", GetPictureCreditsAsync).WithName("GetComicPictureCredits").Produces<ComicPictureCreditsVM>(StatusCodes.Status200OK);
        group.MapGet("/people", ListPeopleAsync).WithName("ListComicPeople").Produces<List<ComicPersonVM>>(StatusCodes.Status200OK);
        group.MapGet("/publishers", ListPublishersAsync).WithName("ListComicPublishers").Produces<List<ComicPublisherVM>>(StatusCodes.Status200OK);
        group.MapGet("/continue-reading", ListContinueReadingAsync).WithName("ListContinueReadingComics").Produces<List<ContinueReadingComicVM>>(StatusCodes.Status200OK);
        group.MapGet("/history", GetHistoryAsync).WithName("ListComicHistory").Produces<ComicHistoryPageVM>(StatusCodes.Status200OK);

        MapState(group.MapGet("/issues/{issueId:guid}/state", GetStateAsync), "GetComicState");
        MapState(group.MapPost("/issues/{issueId:guid}/progress", SavePlaceAsync).OpenOutsideHours(), "SaveComicProgress");
        MapState(group.MapPost("/issues/{issueId:guid}/finished", (Guid issueId, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) => SetFinishedAsync(issueId, true, user, manager, ct)), "MarkComicFinished");
        MapState(group.MapDelete("/issues/{issueId:guid}/finished", (Guid issueId, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) => SetFinishedAsync(issueId, false, user, manager, ct)), "MarkComicUnfinished");
        MapState(group.MapPost("/issues/{issueId:guid}/start-over", StartOverAsync), "StartComicOver");
        MapState(group.MapPost("/issues/{issueId:guid}/hide", HideAsync), "HideComicFromContinueReading");

        routes.MapGet("/api/comics/pages/{token}/{index:int}/panels", GetPanelsAsync)
            .WithTags("Comics")
            .WithName("GetComicPagePanels")
            .AllowAnonymous()
            .Produces<ComicPanelsVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        routes.MapGet("/api/comics/pages/{token}/{index:int}/text", GetTextAsync)
            .WithTags("Comics")
            .WithName("GetComicPageText")
            .AllowAnonymous()
            .Produces<ComicTextsVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        routes.MapGet("/api/comics/pages/{token}/{index:int}", ReadPageAsync)
            .WithTags("Comics")
            .WithName("ReadComicPage")
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    private static void MapState(RouteHandlerBuilder route, string name) =>
        route.WithName(name).Produces<ComicReadingStateVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);

    private static void MapPageEdit(RouteHandlerBuilder route, string name) =>
        route
            .WithName(name)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status400BadRequest);

    private static async Task<IResult> RefreshDetailsAsync(Guid seriesId, IComicDetailsManager details, ITaskQueueManager tasks, CancellationToken ct)
    {
        if (await details.AskAgainAsync(seriesId, ct) is not { } libraryId) return Results.NotFound();
        tasks.QueueLookUpBookDetails(libraryId);
        return Results.Accepted();
    }

    private static async Task<IResult> FindMatchesAsync(Guid runId, [FromQuery] string? name, [FromQuery] int? year, IComicDetailsManager details, CancellationToken ct) =>
        await details.SearchAsync(runId, name, year, ct) is { } matches ? Results.Ok(matches) : Results.NotFound();

    private static async Task<IResult> ChooseMatchAsync(Guid runId, [FromBody] ChooseComicMatchDto body, IComicDetailsManager details, ITaskQueueManager tasks, CancellationToken ct)
    {
        var chosen = await details.ChooseAsync(runId, body.ProviderId, body.ExternalId, ct);
        if (chosen.Outcome == CatalogLookupOutcome.Done) tasks.QueueLookUpBookDetails(chosen.LibraryId);
        return BookEndpoints.Describe(chosen.Outcome);
    }

    private static async Task<IResult> ListSeriesAsync(
        [FromQuery] Guid? libraryId, [FromQuery] Guid? personId, [FromQuery] Guid? topicId, [FromQuery] string? publisher, [FromQuery] string? search,
        [FromQuery] ReadingStatus? status, [FromQuery] bool? favorite, [FromQuery] bool? unmatched, [FromQuery] ComicSeriesSort? sort, [FromQuery] bool? descending, [FromQuery] int? skip, [FromQuery] int? take,
        ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        Results.Ok(await comics.ListSeriesAsync(new ComicSeriesQuery
        {
            LibraryId = libraryId,
            PersonId = personId,
            TopicId = topicId,
            Publisher = publisher,
            Search = search,
            Status = status,
            FavoritesOnly = favorite ?? false,
            UnmatchedOnly = unmatched == true && user.IsAdmin(),
            Sort = sort ?? ComicSeriesSort.Title,
            Descending = descending ?? false,
            Skip = skip ?? 0,
            Take = take ?? 100
        }, user.GetProfileId(), user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> GetSeriesAsync(Guid seriesId, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        OrNotFound(await comics.GetSeriesAsync(seriesId, user.GetProfileId(), user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> ListIssuesAsync(
        [FromQuery] Guid? seriesId, [FromQuery] Guid? runId, [FromQuery] Guid? personId, [FromQuery] Guid? topicId, [FromQuery] bool? collected, [FromQuery] Guid? libraryId, [FromQuery] bool? favorite,
        [FromQuery] int? skip, [FromQuery] int? take, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        Results.Ok(await comics.ListIssuesAsync(new ComicIssueQuery
        {
            SeriesId = seriesId,
            RunId = runId,
            PersonId = personId,
            TopicId = topicId,
            Collected = collected,
            LibraryId = libraryId,
            FavoritesOnly = favorite ?? false,
            Skip = skip ?? 0,
            Take = take ?? 100
        }, user.GetProfileId(), user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> GetIssueAsync(Guid issueId, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        OrNotFound(await comics.GetIssueAsync(issueId, user.GetProfileId(), user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> GetPagesAsync(
        Guid issueId, [FromQuery] Guid? versionId, [FromQuery] int? largestSide, ClaimsPrincipal user, IComicPageManager pages, IComicReadingManager reading, CancellationToken ct)
    {
        var access = user.GetMediaAccessFilter();
        var state = user.GetProfileId() is { } profileId ? await reading.GetStateAsync(profileId, issueId, access, ct) : null;
        var answer = await pages.GetPagesAsync(issueId, versionId, largestSide, state is { IsFinished: false } ? state.PageIndex : 0, access, user.CanUseReadAlong(), ct);
        return answer.WhyNot is { } whyNot
            ? Results.Problem(whyNot, statusCode: StatusCodes.Status409Conflict, title: "This comic can't be opened")
            : OrNotFound(answer.Pages);
    }

    private static async Task<IResult> ReadPageAsync(
        string token, int index, [FromQuery] int? w, [FromQuery] int? piece, [FromQuery] int? of, HttpContext http, IComicPageManager pages, CancellationToken ct)
    {
        var cut = piece is { } number && of is { } count ? new ComicPiece(number, count) : null;
        if (await pages.OpenPageAsync(token, index, w, cut, ct) is not { } page) return Results.NotFound();

        http.Response.RegisterForDispose(page);
        http.Response.Headers.CacheControl = "private, max-age=86400";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(page.Content, page.MediaType);
    }

    private static async Task<IResult> GetPanelsAsync(string token, int index, [FromQuery] bool? rightToLeft, IComicPageManager pages, CancellationToken ct) =>
        OrNotFound(await pages.GetPanelsAsync(token, index, rightToLeft ?? false, ct));

    private static async Task<IResult> GetTextAsync(string token, int index, [FromQuery] bool? rightToLeft, IComicPageManager pages, CancellationToken ct) =>
        OrNotFound(await pages.GetTextAsync(token, index, rightToLeft ?? false, ct));

    private static async Task<IResult> SavePanelsAsync(
        Guid issueId, Guid versionId, int index, [FromBody] SaveComicPanelsDto body, ClaimsPrincipal user, IComicPageEditor editor, CancellationToken ct)
    {
        var panels = body.Panels?.Select(panel => new ComicPanel(panel.Left, panel.Top, panel.Width, panel.Height)).ToList();
        return Describe(await editor.SavePanelsAsync(issueId, versionId, index, panels, user.GetMediaAccessFilter(), ct));
    }

    private static async Task<IResult> SaveCreditsAsync(
        Guid issueId, Guid versionId, int index, [FromBody] SaveComicCreditsPageDto body, ClaimsPrincipal user, IComicPageEditor editor, CancellationToken ct) =>
        Describe(await editor.SaveCreditsAsync(issueId, versionId, index, body.IsCredits, user.GetMediaAccessFilter(), ct));

    private static IResult Describe(ComicPageEditOutcome outcome) =>
        outcome switch
        {
            ComicPageEditOutcome.Saved => Results.NoContent(),
            ComicPageEditOutcome.BadPanels => Results.Problem($"A page can have up to {ComicPageEditor.MostPanels} panels, and each must lie on the page.", statusCode: StatusCodes.Status400BadRequest, title: "These panels can't be saved"),
            _ => Results.NotFound()
        };

    private static async Task<IResult> ListMisnamedFilesAsync([FromQuery] Guid libraryId, ComicMisnamedFiles files, CancellationToken ct) => Results.Ok(await files.ListAsync(libraryId, ct));

    private static async Task<IResult> GetPictureCreditsAsync([FromQuery] Guid? libraryId, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        Results.Ok(await comics.GetPictureCreditsAsync(libraryId, user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> ListTopicsAsync([FromQuery] ComicTopicKind? kind, [FromQuery] Guid? libraryId, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        Results.Ok(await comics.ListTopicsAsync(kind ?? ComicTopicKind.StoryArc, libraryId, user.GetProfileId(), user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> ListPeopleAsync([FromQuery] Guid? libraryId, [FromQuery] bool? favorite, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        Results.Ok(await comics.ListPeopleAsync(libraryId, user.GetProfileId(), user.GetMediaAccessFilter(), BookEndpoints.FavoritesOf(user, favorite), ct));

    private static async Task<IResult> ListPublishersAsync([FromQuery] Guid? libraryId, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        Results.Ok(await comics.ListPublishersAsync(libraryId, user.GetMediaAccessFilter(), ct));

    private static Task<IResult> ListContinueReadingAsync([FromQuery] int? limit, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => Results.Ok(await comics.GetContinueReadingAsync(profileId, user.GetMediaAccessFilter(), Math.Clamp(limit ?? 10, 1, 50), ct)));

    private static Task<IResult> GetHistoryAsync([FromQuery] int? skip, [FromQuery] int? take, ClaimsPrincipal user, IComicRepository comics, CancellationToken ct) =>
        WithProfileAsync(user, async profileId =>
        {
            var access = user.GetMediaAccessFilter();
            var page = await comics.GetHistoryAsync(profileId, access, skip ?? 0, take ?? 50, ct);
            page.CanRemove = !access.LimitsAnyRating();
            return Results.Ok(page);
        });

    private static Task<IResult> GetStateAsync(Guid issueId, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.GetStateAsync(profileId, issueId, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> SavePlaceAsync(Guid issueId, [FromBody] SaveComicPlaceDto body, ClaimsPrincipal user, HttpRequest request, IComicReadingManager manager, IReadingActivity activity, CancellationToken ct) =>
        WithProfileAsync(user, async profileId =>
        {
            var device = request.ReadReadingDevice();
            var read = await manager.SavePlaceAsync(profileId, issueId, new ComicPlaceUpdate(body.PageIndex, device.DeviceName, body.SecondsAgo), user.GetMediaAccessFilter(), ct);
            if (read != null) activity.Note(new ReadingMoment { ProfileId = profileId, ItemId = issueId, Kind = ReadingKind.Comic, Device = device, Progress = read.Progress, PageIndex = Math.Max(0, body.PageIndex), Voice = body.Voice }, body.SecondsAgo);
            return OrNotFound(read);
        });

    private static Task<IResult> SetFinishedAsync(Guid issueId, bool finished, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.SetFinishedAsync(profileId, issueId, finished, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> StartOverAsync(Guid issueId, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.StartOverAsync(profileId, issueId, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> HideAsync(Guid issueId, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.HideFromContinueReadingAsync(profileId, issueId, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> SetSeriesFinishedAsync(Guid seriesId, [FromBody] SetComicSeriesFinishedDto body, ClaimsPrincipal user, IComicReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId =>
            await manager.SetSeriesFinishedAsync(profileId, seriesId, body.Finished, body.ThroughIssueId, user.GetMediaAccessFilter(), ct) ? Results.NoContent() : Results.NotFound());

    private static async Task<IResult> WithProfileAsync(ClaimsPrincipal user, Func<Guid, Task<IResult>> act) =>
        user.GetProfileId() is { } profileId ? await act(profileId) : Results.Forbid();

    private static IResult OrNotFound<T>(T? value) where T : class => value == null ? Results.NotFound() : Results.Ok(value);
}
