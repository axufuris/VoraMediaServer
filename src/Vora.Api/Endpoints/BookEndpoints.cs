using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Api.Middleware;
using Vora.Application.Books;
using Vora.Application.Books.Activity;
using Vora.Application.Books.Details;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Stats;
using Vora.Application.Books.UpNext;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Requests;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public class SaveListeningDto
{
    public double PositionSeconds { get; set; }
    public double? PlaybackSpeed { get; set; }
    public string? Locator { get; set; }
    public double? Progress { get; set; }
    public double? SecondsAgo { get; set; }
    public string? Voice { get; set; }
}

public class SaveBookmarkDto
{
    public double PositionSeconds { get; set; }
    public string? Note { get; set; }
}

public class ChooseBookMatchDto
{
    public string ProviderId { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
    public string? Region { get; set; }
}

public class SetBookSeriesFinishedDto
{
    public bool Finished { get; set; } = true;
    public BookFormat? Format { get; set; }
    public Guid? ThroughBookId { get; set; }
}

public static class BookEndpoints
{
    private const string StreamScope = "book";
    private static readonly TimeSpan StreamTtl = TimeSpan.FromHours(24);

    public static IEndpointRouteBuilder MapBookEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/books").WithTags("Books").RequireAuthorization();

        group.MapGet("/", ListAsync).WithName("ListBooks").Produces<BookPageVM>(StatusCodes.Status200OK);
        group.MapGet("/series", ListSeriesAsync).WithName("ListBookSeries").Produces<List<BookSeriesVM>>(StatusCodes.Status200OK);
        group.MapPost("/series/{seriesId:guid}/finished", SetSeriesFinishedAsync).WithName("SetBookSeriesFinished").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/people", ListPeopleAsync).WithName("ListBookPeople").Produces<List<BookPersonVM>>(StatusCodes.Status200OK);
        group.MapGet("/people/{personId:guid}", GetPersonAsync).WithName("GetBookPerson").Produces<BookPersonDetailsVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{bookId:guid}/matches", FindMatchesAsync).WithName("FindBookMatches").RequireAuthorization("AdminOnly").Produces<BookMatchesVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        MapLookup(group.MapPost("/{bookId:guid}/match", ChooseMatchAsync), "ChooseBookMatch");
        MapLookup(group.MapPost("/{bookId:guid}/refresh-details", RefreshDetailsAsync), "RefreshBookDetails");
        group.MapGet("/{bookId:guid}", GetAsync).WithName("GetBook").Produces<BookDetailsVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{bookId:guid}/up-next", GetUpNextAsync).WithName("GetBookUpNext").Produces<BookUpNextVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{bookId:guid}/stream-url", GetStreamUrlAsync).WithName("GetBookStreamUrl").Produces<BookStreamVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);

        MapState(group.MapPost("/{bookId:guid}/progress", SaveProgressAsync).OpenOutsideHours(), "SaveBookProgress");
        MapState(group.MapPost("/{bookId:guid}/finished", (Guid bookId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) => SetFinishedAsync(bookId, true, user, manager, ct)), "MarkBookFinished");
        MapState(group.MapPost("/{bookId:guid}/unfinished", (Guid bookId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) => SetFinishedAsync(bookId, false, user, manager, ct)), "MarkBookUnfinished");
        MapState(group.MapPost("/{bookId:guid}/start-over", StartOverAsync), "StartBookOver");
        MapState(group.MapPost("/{bookId:guid}/hide-from-continue-listening", HideAsync), "HideBookFromContinueListening");

        group.MapGet("/{bookId:guid}/bookmarks", GetBookmarksAsync).WithName("ListBookBookmarks").Produces<List<BookmarkVM>>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/{bookId:guid}/bookmarks", AddBookmarkAsync).WithName("AddBookBookmark").Produces<List<BookmarkVM>>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapPut("/{bookId:guid}/bookmarks/{bookmarkId:guid}", UpdateBookmarkAsync).WithName("UpdateBookBookmark").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        group.MapDelete("/{bookId:guid}/bookmarks/{bookmarkId:guid}", RemoveBookmarkAsync).WithName("RemoveBookBookmark").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);

        group.MapGet("/history", GetHistoryAsync).WithName("ListBookHistory").Produces<ReadingHistoryPageVM>(StatusCodes.Status200OK);
        group.MapGet("/stats", GetStatsAsync).WithName("GetReadingStats").Produces<ReadingStatsVM>(StatusCodes.Status200OK);
        group.MapPost("/history/remove", RemoveHistoryAsync)
            .WithName("RemoveBookHistory")
            .Produces<RemovedHistoryVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden);

        routes.MapGet("/api/books/stream/{token}/{fileName}", StreamAsync)
            .WithTags("Books")
            .WithName("StreamBook")
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    internal static void MapLookup(RouteHandlerBuilder route, string name) =>
        route.WithName(name)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> GetPersonAsync(Guid personId, ClaimsPrincipal user, IBookRepository books, CancellationToken ct) =>
        await books.GetPersonAsync(personId, user.GetMediaAccessFilter(), ct) is { } person ? Results.Ok(person) : Results.NotFound();

    private static async Task<IResult> FindMatchesAsync(Guid bookId, [FromQuery] string? title, [FromQuery] string? author, IBookDetailsManager details, CancellationToken ct) =>
        await details.SearchAsync(bookId, title, author, ct) is { } matches ? Results.Ok(matches) : Results.NotFound();

    private static async Task<IResult> ChooseMatchAsync(Guid bookId, [FromBody] ChooseBookMatchDto body, IBookDetailsManager details, CancellationToken ct) =>
        Describe(await details.ChooseAsync(bookId, body.ProviderId, body.ExternalId, body.Region, ct));

    private static async Task<IResult> RefreshDetailsAsync(Guid bookId, IBookDetailsManager details, CancellationToken ct) =>
        Describe(await details.LookUpBookAsync(bookId, ct));

    internal static IResult Describe(CatalogLookupOutcome outcome) => outcome switch
    {
        CatalogLookupOutcome.Done => Results.NoContent(),
        CatalogLookupOutcome.NotInLibrary => Results.NotFound(),
        CatalogLookupOutcome.NoMatch => Results.Problem("None of the online sources has a sure match.", statusCode: StatusCodes.Status409Conflict, title: "No match found"),
        _ => Results.Problem("The online sources can't be reached right now. Try again later.", statusCode: StatusCodes.Status503ServiceUnavailable, title: "No answer from the online sources")
    };

    private static void MapState(RouteHandlerBuilder route, string name) =>
        route.WithName(name).Produces<ReadingStateVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);

    private static async Task<IResult> ListAsync(
        [FromQuery] Guid? libraryId, [FromQuery] BookFormat? format, [FromQuery] Guid? seriesId, [FromQuery] Guid? personId, [FromQuery] string? search,
        [FromQuery] ReadingStatus? status, [FromQuery] bool? favorite, [FromQuery] bool? unmatched, [FromQuery] BookSort? sort, [FromQuery] bool? descending, [FromQuery] int? skip, [FromQuery] int? take,
        ClaimsPrincipal user, IBookRepository books, CancellationToken ct) =>
        Results.Ok(await books.ListAsync(new BookListQuery
        {
            LibraryId = libraryId,
            Format = format,
            SeriesId = seriesId,
            PersonId = personId,
            Search = search,
            Status = status,
            FavoritesOnly = favorite ?? false,
            UnmatchedOnly = unmatched == true && user.IsAdmin(),
            Sort = sort ?? BookSort.Title,
            Descending = descending ?? false,
            Skip = skip ?? 0,
            Take = take ?? 100
        }, user.GetProfileId(), user.GetMediaAccessFilter(), ct));

    private static async Task<IResult> ListSeriesAsync([FromQuery] Guid? libraryId, [FromQuery] BookFormat? format, [FromQuery] bool? favorite, ClaimsPrincipal user, IBookRepository books, CancellationToken ct) =>
        Results.Ok(await books.ListSeriesAsync(libraryId, format, user.GetProfileId(), user.GetMediaAccessFilter(), FavoritesOf(user, favorite), ct));

    private static async Task<IResult> ListPeopleAsync([FromQuery] Guid? libraryId, [FromQuery] BookPersonRole? role, [FromQuery] BookFormat? format, [FromQuery] bool? favorite, ClaimsPrincipal user, IBookRepository books, CancellationToken ct) =>
        Results.Ok(await books.ListPeopleAsync(libraryId, role ?? BookPersonRole.Author, format, user.GetMediaAccessFilter(), FavoritesOf(user, favorite), ct));

    internal static Guid? FavoritesOf(ClaimsPrincipal user, bool? favorite) => favorite == true ? user.GetProfileId() ?? Guid.Empty : null;

    private static async Task<IResult> GetAsync(Guid bookId, ClaimsPrincipal user, IBookRepository books, IReadAlongManager readAlong, CancellationToken ct)
    {
        if (await books.GetDetailsAsync(bookId, user.GetProfileId(), user.GetMediaAccessFilter(), ct) is not { } book) return Results.NotFound();
        if (user.CanUseReadAlong()) await readAlong.DescribeAsync(book, user.IsAdmin(), ct);
        return Results.Ok(book);
    }

    private static async Task<IResult> GetUpNextAsync(Guid bookId, ClaimsPrincipal user, IBookUpNextManager upNext, CancellationToken ct) =>
        user.GetProfileId() is { } profileId ? OrNotFound(await upNext.GetAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)) : Results.NotFound();

    private static async Task<IResult> GetStreamUrlAsync(Guid bookId, [FromQuery] string? quality, [FromQuery] double? speed, ClaimsPrincipal user, IBookRepository books, IStreamingTokenSigner signer, CancellationToken ct)
    {
        if (await books.GetFactsAsync(bookId, user.GetMediaAccessFilter(), ct) is not { Format: BookFormat.Audiobook } book) return Results.NotFound();
        var files = await books.GetFilesAsync(bookId, ct);
        if (files.Count == 0) return Results.NotFound();

        var kbps = AudiobookStreaming.KbpsFor(quality);
        var playedAt = AudiobookStreaming.SpeedFor(speed);
        var direct = kbps == null && playedAt == 1 ? AudiobookStreaming.DirectContentType(files) : null;
        var rate = direct == null ? kbps ?? AudiobookStreaming.OriginalKbps : 0;
        var token = signer.Sign(StreamScope, string.Create(CultureInfo.InvariantCulture, $"{bookId:N}|{rate}|{playedAt}"), StreamTtl);
        return Results.Ok(new BookStreamVM
        {
            Url = $"/api/books/stream/{token}/{(direct == null ? AudiobookStreaming.PlaylistName : AudiobookStreaming.FileName)}",
            Kind = direct == null ? BookStreamKind.Hls : BookStreamKind.File,
            ContentType = direct ?? AudiobookStreaming.PlaylistContentType,
            LengthSeconds = book.LengthSeconds,
            Speed = playedAt,
            ExpiresAt = DateTime.UtcNow.Add(StreamTtl)
        });
    }

    private static async Task<IResult> StreamAsync(
        string token, string fileName, HttpContext http, IBookRepository books, IStreamingTokenSigner signer,
        IAudiobookSegments segments, ISystemSettingsRepository settings, CancellationToken ct)
    {
        if (!signer.TryVerify(token, StreamScope, out var payload)
            || payload.Split('|') is not [var id, var rate, var tempo]
            || !Guid.TryParse(id, out var bookId)
            || !int.TryParse(rate, CultureInfo.InvariantCulture, out var kbps)
            || !double.TryParse(tempo, CultureInfo.InvariantCulture, out var speed))
        {
            return Results.NotFound();
        }

        var files = await books.GetFilesAsync(bookId, ct);
        if (files.Count == 0) return Results.NotFound();

        if (kbps == 0)
        {
            return fileName == AudiobookStreaming.FileName && AudiobookStreaming.DirectContentType(files) is { } contentType && File.Exists(files[0].Path)
                ? LibraryFileResult.For(files[0].Path, contentType)
                : Results.NotFound();
        }

        var length = files.Sum(f => f.DurationSeconds) / speed;
        if (fileName == AudiobookStreaming.PlaylistName)
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Text(AudiobookStreaming.Playlist(length), AudiobookStreaming.PlaylistContentType);
        }

        if (AudiobookStreaming.SegmentIndex(fileName) is not { } index || index >= AudiobookStreaming.SegmentCount(length)) return Results.NotFound();
        var folder = StreamManager.ResolveTempDirectory(await settings.GetSettingsAsync());
        return await segments.GetAsync(bookId, files, new AudiobookOutput(kbps, speed), index, folder, ct) is { } path
            ? Results.File(path, AudiobookStreaming.SegmentContentType, enableRangeProcessing: true)
            : Results.NotFound();
    }

    private static Task<IResult> SaveProgressAsync(Guid bookId, [FromBody] SaveListeningDto body, ClaimsPrincipal user, HttpRequest request, IReadingManager manager, IReadingActivity activity, CancellationToken ct) =>
        WithProfileAsync(user, async profileId =>
        {
            var device = request.ReadReadingDevice();
            if (body.Locator == null)
            {
                var heard = await manager.SaveProgressAsync(profileId, bookId, new ListeningUpdate(body.PositionSeconds, body.PlaybackSpeed, device.DeviceName), user.GetMediaAccessFilter(), ct);
                if (heard != null) activity.Note(new ReadingMoment { ProfileId = profileId, ItemId = bookId, Kind = ReadingKind.Audiobook, Device = device, Progress = heard.Progress, PositionSeconds = heard.PositionSeconds, PlaybackSpeed = heard.PlaybackSpeed }, body.SecondsAgo);
                return OrNotFound(heard);
            }
            if (!EbookRules.IsLocator(body.Locator)) return Results.Problem("The place in the book is not a locator.", statusCode: StatusCodes.Status400BadRequest);
            var progress = EbookRules.Progress(body.Progress ?? 0);
            var read = await manager.SavePlaceAsync(profileId, bookId, new ReadingUpdate(body.Locator, progress, device.DeviceName, body.SecondsAgo), user.GetMediaAccessFilter(), ct);
            if (read != null) activity.Note(new ReadingMoment { ProfileId = profileId, ItemId = bookId, Kind = ReadingKind.EBook, Device = device, Progress = progress, Place = EbookPlaceSummary.Of(body.Locator), Voice = body.Voice }, body.SecondsAgo);
            return OrNotFound(read);
        });

    private static Task<IResult> SetFinishedAsync(Guid bookId, bool finished, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.SetFinishedAsync(profileId, bookId, finished, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> SetSeriesFinishedAsync(Guid seriesId, [FromBody] SetBookSeriesFinishedDto body, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId =>
            await manager.SetSeriesFinishedAsync(profileId, seriesId, body.Finished, body.Format, body.ThroughBookId, user.GetMediaAccessFilter(), ct) ? Results.NoContent() : Results.NotFound());

    private static Task<IResult> StartOverAsync(Guid bookId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.StartOverAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> HideAsync(Guid bookId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.HideFromContinueListeningAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> GetBookmarksAsync(Guid bookId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.GetBookmarksAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> AddBookmarkAsync(Guid bookId, [FromBody] SaveBookmarkDto body, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => OrNotFound(await manager.AddBookmarkAsync(profileId, bookId, body.PositionSeconds, body.Note, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> UpdateBookmarkAsync(Guid bookId, Guid bookmarkId, [FromBody] SaveBookmarkDto body, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => await manager.UpdateBookmarkAsync(profileId, bookId, bookmarkId, body.Note, ct) ? Results.NoContent() : Results.NotFound());

    private static Task<IResult> RemoveBookmarkAsync(Guid bookId, Guid bookmarkId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => await manager.RemoveBookmarkAsync(profileId, bookId, bookmarkId, ct) ? Results.NoContent() : Results.NotFound());

    private static Task<IResult> GetHistoryAsync([FromQuery] BookFormat? format, [FromQuery] int? skip, [FromQuery] int? take, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => Results.Ok(await manager.GetHistoryAsync(profileId, format, user.GetMediaAccessFilter(), CanRemoveHistory(user), skip ?? 0, take ?? 50, ct)));

    private static Task<IResult> GetStatsAsync([FromQuery] int? year, [FromQuery] string? timeZone, ClaimsPrincipal user, IReadingStatsManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId => Results.Ok(await manager.GetAsync(profileId, year, timeZone, user.GetMediaAccessFilter(), ct)));

    private static Task<IResult> RemoveHistoryAsync([FromBody] RemoveHistoryRequest body, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        WithProfileAsync(user, async profileId =>
        {
            if (!CanRemoveHistory(user)) return Results.Forbid();
            return body.IsValid
                ? Results.Ok(await manager.RemoveHistoryAsync(profileId, body.Ids, ct))
                : Results.Problem($"Pick between 1 and {RemoveHistoryRequest.MaxEntries} entries.", statusCode: StatusCodes.Status400BadRequest);
        });

    private static bool CanRemoveHistory(ClaimsPrincipal user) => !user.GetMediaAccessFilter().LimitsAnyRating();

    private static async Task<IResult> WithProfileAsync(ClaimsPrincipal user, Func<Guid, Task<IResult>> act) =>
        user.GetProfileId() is { } profileId ? await act(profileId) : Results.Forbid();

    private static IResult OrNotFound<T>(T? value) where T : class => value == null ? Results.NotFound() : Results.Ok(value);
}
