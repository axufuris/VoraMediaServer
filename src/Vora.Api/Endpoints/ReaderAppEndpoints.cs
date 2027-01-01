using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Authentication;
using Vora.Api.Extensions;
using Vora.Api.Middleware;
using Vora.Application.Books.Files;
using Vora.Application.Comics;
using Vora.Application.ReaderApps;
using Vora.Application.ReaderApps.Opds;

namespace Vora.Api.Endpoints;

public class CreateReaderAppKeyDto
{
    public string? Name { get; set; }
}

public static class ReaderAppEndpoints
{
    public const string SyncRoot = "/koreader";

    private const string JsonVersion = "/v2";
    private const int LongestSearch = 200;
    private const int LargestWidth = 3200;
    private static readonly string[] Reads = [HttpMethods.Get, HttpMethods.Head];

    public static IEndpointRouteBuilder MapReaderAppEndpoints(this IEndpointRouteBuilder routes)
    {
        var keys = routes.MapGroup("/api/reader-apps").WithTags("Reader apps").RequireAuthorization();
        keys.MapGet("/", GetReaderAppsAsync).WithName("GetReaderApps").Produces<ReaderAppsVM>().Produces(StatusCodes.Status404NotFound);
        keys.MapPost("/keys", CreateKeyAsync).WithName("CreateReaderAppKey").Produces<CreatedReaderAppKeyVM>().ProducesProblem(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
        keys.MapDelete("/keys/{keyId:guid}", RemoveKeyAsync).WithName("RemoveReaderAppKey").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);

        MapFeeds(routes, string.Empty);
        MapFeeds(routes, JsonVersion);
        var files = routes.MapGroup(OpdsAddresses.Root).ExcludeFromDescription().RequireAuthorization(ReaderAppAuthenticationHandler.PolicyName);
        files.MapMethods("/files/{itemId:guid}/{fileId:guid}", Reads, DownloadAsync);
        files.MapMethods("/pages/{issueId:guid}/{fileId:guid}/{page:int}", Reads, ReadPageAsync);

        var sync = routes.MapGroup(SyncRoot).ExcludeFromDescription();
        sync.MapPost("/users/create", RefuseNewAccount).AllowAnonymous();
        var signedIn = sync.MapGroup(string.Empty).RequireAuthorization(ReaderAppAuthenticationHandler.PolicyName);
        signedIn.MapGet("/users/auth", () => Results.Json(new { authorized = "OK" }));
        signedIn.MapGet("/syncs/progress/{document}", GetPlaceAsync);
        signedIn.MapPut("/syncs/progress", SavePlaceAsync).OpenOutsideHours();
        return routes;
    }

    private static void MapFeeds(IEndpointRouteBuilder routes, string version)
    {
        var feeds = routes.MapGroup(OpdsAddresses.Root + version).ExcludeFromDescription().RequireAuthorization(ReaderAppAuthenticationHandler.PolicyName);

        void Feed(string path, Func<IOpdsCatalog, OpdsReader, int, CancellationToken, Task<OpdsFeed>> read) =>
            feeds.MapMethods(path, Reads, (HttpContext http, IOpdsCatalog catalog, [FromQuery] int? page, CancellationToken ct) =>
                AnswerAsync(http, version, async reader => await read(catalog, reader, PageOf(page), ct)));

        void Shelf(string path, Func<IOpdsCatalog, OpdsReader, Guid, int, CancellationToken, Task<OpdsFeed?>> read) =>
            feeds.MapMethods(path + "/{id:guid}", Reads, (Guid id, HttpContext http, IOpdsCatalog catalog, [FromQuery] int? page, CancellationToken ct) =>
                AnswerAsync(http, version, reader => read(catalog, reader, id, PageOf(page), ct)));

        Feed("/", (catalog, reader, _, ct) => catalog.HomeAsync(reader, ct));
        Feed("/continue", (catalog, reader, _, ct) => catalog.ContinueAsync(reader, ct));
        Feed("/books", (catalog, reader, page, ct) => catalog.BooksAsync(reader, false, page, ct));
        Feed("/books/new", (catalog, reader, page, ct) => catalog.BooksAsync(reader, true, page, ct));
        Feed("/authors", (catalog, reader, page, ct) => catalog.AuthorsAsync(reader, page, ct));
        Shelf("/authors", (catalog, reader, id, page, ct) => catalog.AuthorAsync(reader, id, page, ct));
        Feed("/series", (catalog, reader, page, ct) => catalog.SeriesAsync(reader, page, ct));
        Shelf("/series", (catalog, reader, id, page, ct) => catalog.OneSeriesAsync(reader, id, page, ct));
        Feed("/comics", (catalog, reader, page, ct) => catalog.ComicsAsync(reader, false, page, ct));
        Feed("/comics/new", (catalog, reader, page, ct) => catalog.ComicsAsync(reader, true, page, ct));
        Shelf("/comics", (catalog, reader, id, page, ct) => catalog.ComicSeriesAsync(reader, id, page, ct));

        feeds.MapMethods("/search", Reads, (HttpContext http, IOpdsCatalog catalog, [FromQuery] string? q, [FromQuery] string? query, [FromQuery] int? page, CancellationToken ct) =>
        {
            var words = (q ?? query ?? string.Empty).Trim();
            return AnswerAsync(http, version, async reader => await catalog.SearchAsync(reader, words[..Math.Min(words.Length, LongestSearch)], PageOf(page), ct));
        });
        if (version.Length == 0)
        {
            feeds.MapMethods("/search.xml", Reads, (HttpContext http) => Results.Bytes(OpdsAtom.WriteSearch(Addresses(http, version)), OpdsAtom.SearchType));
        }
    }

    private static async Task<IResult> AnswerAsync(HttpContext http, string version, Func<OpdsReader, Task<OpdsFeed?>> read)
    {
        if (http.User.GetProfileId() is not { } profileId) return Results.Forbid();
        if (await read(new OpdsReader(profileId, http.User.GetMediaAccessFilter(), http.User.CanDownloadBookFiles())) is not { } feed) return Results.NotFound();

        http.Response.Headers.CacheControl = "private, no-cache";
        return version == JsonVersion
            ? Results.Bytes(OpdsJson.Write(feed, Addresses(http, version)), OpdsJson.FeedType)
            : Results.Bytes(OpdsAtom.Write(feed, Addresses(http, version)), OpdsAtom.TypeOf(feed));
    }

    private static OpdsAddresses Addresses(HttpContext http, string version) => new(http.Request.PathBase, version);

    private static int PageOf(int? page) => Math.Clamp(page ?? 1, 1, 100_000);

    private static async Task<IResult> DownloadAsync(Guid itemId, Guid fileId, HttpContext http, IReaderAppRepository repository, IReaderAppFiles files, CancellationToken ct)
    {
        if (!http.User.CanDownloadBookFiles()) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (await repository.GetFileAsync(itemId, fileId, http.User.GetMediaAccessFilter(), ct) is not { } file
            || OpdsMediaTypes.Of(file.Container) is not { } type
            || !File.Exists(file.Path))
        {
            return Results.NotFound();
        }

        if (HttpMethods.IsGet(http.Request.Method)) await files.RecogniseAsync(file.Id, file.Path, ct);
        http.Response.Headers.CacheControl = "private, no-cache";
        return Results.File(file.Path, type, Path.GetFileName(file.Path), enableRangeProcessing: true);
    }

    private static async Task<IResult> ReadPageAsync(
        Guid issueId, Guid fileId, int page, [FromQuery] int? width, HttpContext http, IReaderAppRepository repository, IComicReader reader, ILoggerFactory loggers, CancellationToken ct)
    {
        if (page < 0 || await repository.GetFileAsync(issueId, fileId, http.User.GetMediaAccessFilter(), ct) is not { } file || !File.Exists(file.Path)) return Results.NotFound();
        try
        {
            var step = ComicPageWidths.StepFor(Math.Clamp(width is > 0 ? width.Value : LargestWidth, 1, LargestWidth));
            if (await reader.GetPageAsync(file.Path, page, step, jpegOnly: true, ct) is not { } picture) return Results.NotFound();
            http.Response.RegisterForDispose(picture);
            http.Response.Headers.CacheControl = "private, max-age=86400";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Stream(picture.Content, picture.MediaType);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            loggers.CreateLogger(nameof(ReaderAppEndpoints)).LogWarning("Could not read page {Page} of {FilePath}: {Reason}", page + 1, file.Path, ex.Message);
            return Results.NotFound();
        }
    }

    private static async Task<IResult> RefuseNewAccount(IReaderAppKeyManager keys) => await keys.IsOnAsync()
        ? Results.Json(new { code = 2005, message = "Make a reading app key in your profile's settings in Vora, then log in with it as the password." }, statusCode: StatusCodes.Status402PaymentRequired)
        : Results.NotFound();

    private static async Task<IResult> GetPlaceAsync(string document, ClaimsPrincipal user, IKoreaderSyncManager sync, CancellationToken ct) =>
        user.GetProfileId() is { } profileId ? Results.Json(await sync.GetPlaceAsync(profileId, document, user.GetMediaAccessFilter(), ct)) : Results.Forbid();

    private static async Task<IResult> SavePlaceAsync([FromBody] KoreaderPlaceDto place, ClaimsPrincipal user, IKoreaderSyncManager sync, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await sync.SavePlaceAsync(profileId, place, user.GetMediaAccessFilter(), ct) is { } saved
            ? Results.Json(saved)
            : Results.Json(new { code = 2003, message = "Invalid request" }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> GetReaderAppsAsync(ClaimsPrincipal user, IReaderAppKeyManager keys, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await keys.IsOnAsync()
            ? Results.Ok(new ReaderAppsVM
            {
                CatalogPath = OpdsAddresses.Root,
                SyncPath = SyncRoot,
                CanDownload = user.CanDownloadBookFiles(),
                Keys = await keys.GetKeysAsync(profileId, ct)
            })
            : Results.NotFound();
    }

    private static async Task<IResult> CreateKeyAsync([FromBody] CreateReaderAppKeyDto body, ClaimsPrincipal user, IReaderAppKeyManager keys, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        if (!await keys.IsOnAsync()) return Results.NotFound();
        var made = await keys.CreateAsync(profileId, body.Name, ct);
        return made.Value is { } created ? Results.Ok(created) : Results.Problem(made.Error, statusCode: StatusCodes.Status400BadRequest);
    }

    private static async Task<IResult> RemoveKeyAsync(Guid keyId, ClaimsPrincipal user, IReaderAppKeyManager keys, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await keys.RemoveAsync(profileId, keyId, ct) ? Results.NoContent() : Results.NotFound();
    }
}
