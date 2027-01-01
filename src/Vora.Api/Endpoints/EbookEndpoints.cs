using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Books.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public class SaveAnnotationDto
{
    public AnnotationKind Kind { get; set; }
    public string? Locator { get; set; }
    public string? QuotedText { get; set; }
    public string? Note { get; set; }
    public string? Color { get; set; }
}

public class UpdateAnnotationDto
{
    public string? Note { get; set; }
    public string? Color { get; set; }
}

public static class EbookEndpoints
{
    private const string Markdown = "text/markdown; charset=utf-8";
    private const string ReadScope = "ebook";
    private const string CannotBeOpened = "This book can't be opened";
    private const string OwnNarration = "own";
    private const string ReadAloud = "aloud";
    private const string ContentPolicy = "sandbox; default-src 'none'; img-src 'self' data:; media-src 'self'; font-src 'self'; style-src 'self' 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";
    private static readonly TimeSpan ReadTtl = TimeSpan.FromHours(24);

    public static IEndpointRouteBuilder MapEbookEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/books").WithTags("Books").RequireAuthorization();

        group.MapGet("/continue-reading", ListUnfinishedAsync).WithName("ListContinueReading").Produces<List<ContinueReadingBookVM>>(StatusCodes.Status200OK);
        group.MapGet("/{bookId:guid}/state", GetStateAsync).WithName("GetBookState").Produces<ReadingStateVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{bookId:guid}/read-url", GetReadUrlAsync)
            .WithName("GetEbookReadUrl")
            .Produces<EbookAddressVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{bookId:guid}/annotations", ListAnnotationsAsync).WithName("ListBookAnnotations").Produces<List<BookAnnotationVM>>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{bookId:guid}/annotations/markdown", ExportAnnotationsAsync).WithName("ExportBookAnnotations").Produces(StatusCodes.Status200OK, contentType: Markdown).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/{bookId:guid}/annotations", AddAnnotationAsync).WithName("AddBookAnnotation").Produces<BookAnnotationVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPut("/{bookId:guid}/annotations/{annotationId:guid}", UpdateAnnotationAsync).WithName("UpdateBookAnnotation").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapDelete("/{bookId:guid}/annotations/{annotationId:guid}", RemoveAnnotationAsync).WithName("RemoveBookAnnotation").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);

        group.MapGet("/unreadable-files", ListUnreadableFilesAsync).RequireAuthorization("AdminOnly").WithName("ListUnreadableBookFiles").Produces<List<UnreadableBookFileVM>>(StatusCodes.Status200OK);

        group.MapGet("/{bookId:guid}/pages", GetPagesAsync)
            .WithName("GetBookPages")
            .Produces<BookPagesVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        routes.MapGet("/api/books/pages/{token}/{index:int}", ReadPageAsync)
            .WithTags("Books")
            .WithName("ReadBookPage")
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        routes.MapGet("/api/books/read/{token}/{**path}", ReadAsync)
            .WithTags("Books")
            .WithName("ReadEbook")
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<IResult> ListUnfinishedAsync([FromQuery] int? limit, ClaimsPrincipal user, IBookRepository books, CancellationToken ct) =>
        user.GetProfileId() is { } profileId
            ? Results.Ok(await books.GetUnreadAsync(profileId, user.GetMediaAccessFilter(), Math.Clamp(limit ?? 10, 1, 50), ct))
            : Results.Forbid();

    private static async Task<IResult> GetStateAsync(Guid bookId, ClaimsPrincipal user, IReadingManager manager, CancellationToken ct) =>
        user.GetProfileId() is { } profileId ? OrNotFound(await manager.GetStateAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)) : Results.Forbid();

    private static async Task<IResult> GetReadUrlAsync(Guid bookId, [FromQuery] Guid? audiobookId, [FromQuery] bool? readAloud, ClaimsPrincipal user, IBookRepository books, IEbookOpener opener, IReadAlongManager readAlong, IStreamingTokenSigner signer, CancellationToken ct)
    {
        if (audiobookId != null && readAloud == true) return BadRequest("Ask for an audiobook or for reading aloud, not for both.");
        var access = user.GetMediaAccessFilter();
        if (await books.GetFactsAsync(bookId, access, ct) is not { Format: BookFormat.EBook }) return Results.NotFound();
        if (audiobookId is { } wanted && (!user.CanUseReadAlong() || await books.GetFactsAsync(wanted, access, ct) is not { Format: BookFormat.Audiobook })) return Results.NotFound();

        var opening = await opener.FindReadableFileAsync(bookId, ct);
        if (opening.FileId is not { } fileId)
        {
            return Results.Problem(opening.WhyNot, statusCode: StatusCodes.Status409Conflict, title: CannotBeOpened);
        }

        if (audiobookId is { } audiobook && await readAlong.FindMapAsync(bookId, fileId, audiobook, ct) == null)
        {
            return Results.Problem("Read-along isn't ready for this audiobook.", statusCode: StatusCodes.Status409Conflict, title: "This book can't be read along");
        }

        var narrator = audiobookId?.ToString("N") ?? (!user.CanUseReadAlong() ? "" : readAloud == true ? ReadAloud : OwnNarration);
        return Results.Ok(new EbookAddressVM
        {
            BaseUrl = $"/api/books/read/{signer.Sign(ReadScope, $"{bookId:N}|{fileId:N}|{narrator}", ReadTtl)}/",
            ExpiresAt = DateTime.UtcNow.Add(ReadTtl)
        });
    }

    private static async Task<IResult> GetPagesAsync(
        Guid bookId, [FromQuery] int? largestSide, ClaimsPrincipal user, IBookPageManager pages, IReadingManager reading, CancellationToken ct)
    {
        var access = user.GetMediaAccessFilter();
        var state = user.GetProfileId() is { } profileId ? await reading.GetStateAsync(profileId, bookId, access, ct) : null;
        var answer = await pages.GetPagesAsync(bookId, fileId: null, largestSide, state, access, ct);
        return answer.WhyNot is { } whyNot
            ? Results.Problem(whyNot, statusCode: StatusCodes.Status409Conflict, title: CannotBeOpened)
            : OrNotFound(answer.Pages);
    }

    private static async Task<IResult> ReadPageAsync(string token, int index, [FromQuery] int? w, HttpContext http, IBookPageManager pages, CancellationToken ct)
    {
        if (await pages.OpenPageAsync(token, index, w, ct) is not { } page) return Results.NotFound();

        http.Response.RegisterForDispose(page);
        http.Response.Headers.CacheControl = "private, max-age=86400";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(page.Content, page.MediaType);
    }

    private static async Task<IResult> ReadAsync(
        string token, string? path, [FromQuery] int? side, HttpContext http, IEbookOpener opener, IReadAlongManager readAlong, IStreamingTokenSigner signer,
        IEbookNarrationSound narration, IAudiobookSegments segments, ISystemSettingsRepository settings, CancellationToken ct)
    {
        if (path == null
            || !signer.TryVerify(token, ReadScope, out var payload)
            || payload.Split('|') is not [var book, var file, var narrator]
            || !Guid.TryParse(book, out var bookId)
            || !Guid.TryParse(file, out var fileId)
            || await opener.OpenAsync(bookId, fileId, ct) is not { } ebook)
        {
            return Results.NotFound();
        }

        http.Response.Headers.ContentSecurityPolicy = ContentPolicy;
        http.Response.Headers.CacheControl = "private, max-age=3600";
        if (narrator == ReadAloud && ebook.NarrationAudio.Count > 0) narrator = OwnNarration;
        Guid? audiobookId = Guid.TryParse(narrator, out var parsed) ? parsed : null;
        var hasSentences = audiobookId != null || narrator == ReadAloud;
        if (path == "manifest.json")
        {
            var manifest = hasSentences ? ebook.Manifest.WithTimesOnly() : narrator == OwnNarration ? ebook.Manifest : ebook.Manifest.WithoutNarration();
            return Results.Json(manifest, contentType: EbookManifest.MediaType);
        }
        if (path == "positions.json") return Results.Json(ebook.Positions, contentType: EbookPositions.MediaType);
        if (audiobookId is { } audiobook && path == EbookNarrationAddresses.TimesName)
        {
            return await readAlong.FindMapAsync(bookId, fileId, audiobook, ct) is { } map ? Results.Json(map.Pages, contentType: EbookNarrationAddresses.TimesType) : Results.NotFound();
        }
        if (narrator == ReadAloud && path == EbookNarrationAddresses.TimesName)
        {
            return await opener.ReadSpokenPagesAsync(ebook, ct) is { } spoken ? Results.Bytes(spoken.Content, spoken.ContentType) : Results.NotFound();
        }
        if (path == EbookNarrationAddresses.TimesName || path.StartsWith(EbookNarrationAddresses.SoundFolder, StringComparison.Ordinal))
        {
            if (narrator != OwnNarration) return Results.NotFound();
            return await ReadNarrationAsync(bookId, ebook, path, narration, segments, StreamManager.ResolveTempDirectory(await settings.GetSettingsAsync()), ct);
        }

        var folderEnd = path.IndexOf('/') + 1;
        var pathInBook = path[folderEnd..];
        var content = path[..folderEnd] switch
        {
            "content/" => await opener.ReadAsync(ebook, pathInBook, hasSentences, ct),
            "document/" => await opener.ReadDocumentAsync(ebook, pathInBook, hasSentences, ct),
            "picture/" => await opener.ReadTvPictureAsync(ebook, pathInBook, side, ct),
            _ => null
        };
        return content == null ? Results.NotFound() : Results.Bytes(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    private static async Task<IResult> ReadNarrationAsync(Guid bookId, Ebook ebook, string path, IEbookNarrationSound narration, IAudiobookSegments segments, string folder, CancellationToken ct)
    {
        if (await narration.GetAsync(ebook, folder, ct) is not { } sound) return Results.NotFound();
        if (path == EbookNarrationAddresses.TimesName) return Results.Json(ebook.Narration(sound.Lengths), contentType: EbookNarrationAddresses.TimesType);
        if (EbookNarrationAddresses.Parse(path) is not var (speed, fileName)) return Results.NotFound();

        var length = sound.LengthSeconds / speed;
        if (fileName == AudiobookStreaming.PlaylistName) return Results.Text(AudiobookStreaming.Playlist(length), AudiobookStreaming.PlaylistContentType);
        if (AudiobookStreaming.SegmentIndex(fileName) is not { } index || index >= AudiobookStreaming.SegmentCount(length)) return Results.NotFound();
        return await segments.GetAsync(bookId, sound.Files, new AudiobookOutput(AudiobookStreaming.OriginalKbps, speed), index, folder, ct) is { } part
            ? Results.File(part, AudiobookStreaming.SegmentContentType, enableRangeProcessing: true)
            : Results.NotFound();
    }

    private static async Task<IResult> ListAnnotationsAsync(Guid bookId, ClaimsPrincipal user, IAnnotationManager manager, CancellationToken ct) =>
        user.GetProfileId() is { } profileId ? OrNotFound(await manager.ListAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)) : Results.Forbid();

    private static async Task<IResult> ExportAnnotationsAsync(Guid bookId, ClaimsPrincipal user, IAnnotationManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.ExportAsync(profileId, bookId, user.GetMediaAccessFilter(), ct) is { } file
            ? Results.File(Encoding.UTF8.GetBytes(file.Text), Markdown, file.Name)
            : Results.NotFound();
    }

    private static async Task<IResult> AddAnnotationAsync(Guid bookId, [FromBody] SaveAnnotationDto body, ClaimsPrincipal user, IAnnotationManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        var annotation = new NewAnnotation(body.Kind, body.Locator, body.QuotedText, body.Note, body.Color);
        return AnnotationManager.ProblemWith(annotation) is { } problem
            ? BadRequest(problem)
            : OrNotFound(await manager.AddAsync(profileId, bookId, annotation, user.GetMediaAccessFilter(), ct));
    }

    private static async Task<IResult> UpdateAnnotationAsync(Guid bookId, Guid annotationId, [FromBody] UpdateAnnotationDto body, ClaimsPrincipal user, IAnnotationManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        if (AnnotationManager.ProblemWith(body.Color) is { } problem) return BadRequest(problem);
        return await manager.UpdateAsync(profileId, bookId, annotationId, body.Note, body.Color, ct) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> RemoveAnnotationAsync(Guid bookId, Guid annotationId, ClaimsPrincipal user, IAnnotationManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.RemoveAsync(profileId, bookId, annotationId, ct) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> ListUnreadableFilesAsync([FromQuery] Guid libraryId, IBookScanRepository books, CancellationToken ct) =>
        Results.Ok((await books.GetUnreadableFilesAsync(libraryId, ct)).Select(f => new UnreadableBookFileVM
        {
            FilePath = f.FilePath,
            SizeBytes = f.SizeBytes,
            Reason = f.Reason,
            FoundAt = f.FoundAt
        }));

    private static IResult BadRequest(string problem) => Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest);

    private static IResult OrNotFound<T>(T? value) where T : class => value == null ? Results.NotFound() : Results.Ok(value);
}
