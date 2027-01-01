using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Books.ViewModels;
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
    private const string ReadScope = "ebook";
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
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{bookId:guid}/annotations", ListAnnotationsAsync).WithName("ListBookAnnotations").Produces<List<BookAnnotationVM>>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        group.MapPost("/{bookId:guid}/annotations", AddAnnotationAsync).WithName("AddBookAnnotation").Produces<BookAnnotationVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPut("/{bookId:guid}/annotations/{annotationId:guid}", UpdateAnnotationAsync).WithName("UpdateBookAnnotation").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapDelete("/{bookId:guid}/annotations/{annotationId:guid}", RemoveAnnotationAsync).WithName("RemoveBookAnnotation").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);

        group.MapGet("/unreadable-files", ListUnreadableFilesAsync).RequireAuthorization("AdminOnly").WithName("ListUnreadableBookFiles").Produces<List<UnreadableBookFileVM>>(StatusCodes.Status200OK);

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

    private static async Task<IResult> GetReadUrlAsync(Guid bookId, [FromQuery] Guid? audiobookId, ClaimsPrincipal user, IBookRepository books, IEbookOpener opener, IReadAlongManager readAlong, IStreamingTokenSigner signer, CancellationToken ct)
    {
        var access = user.GetMediaAccessFilter();
        if (await books.GetFactsAsync(bookId, access, ct) is not { Format: BookFormat.EBook }) return Results.NotFound();
        if (audiobookId is { } wanted && (!user.CanUseReadAlong() || await books.GetFactsAsync(wanted, access, ct) is not { Format: BookFormat.Audiobook })) return Results.NotFound();

        var opening = await opener.FindReadableFileAsync(bookId, ct);
        if (opening.FileId is not { } fileId)
        {
            return Results.Problem(opening.WhyNot, statusCode: StatusCodes.Status409Conflict, title: "This book can't be opened");
        }

        if (audiobookId is { } audiobook && await readAlong.FindMapAsync(bookId, fileId, audiobook, ct) == null)
        {
            return Results.Problem("Read-along isn't ready for this audiobook.", statusCode: StatusCodes.Status409Conflict, title: "This book can't be read along");
        }

        var payload = audiobookId is { } spoken ? $"{bookId:N}|{fileId:N}|{spoken:N}" : $"{bookId:N}|{fileId:N}";
        return Results.Ok(new EbookAddressVM
        {
            BaseUrl = $"/api/books/read/{signer.Sign(ReadScope, payload, ReadTtl)}/",
            ExpiresAt = DateTime.UtcNow.Add(ReadTtl)
        });
    }

    private static async Task<IResult> ReadAsync(string token, string? path, [FromQuery] int? side, HttpContext http, IEbookOpener opener, IReadAlongManager readAlong, IStreamingTokenSigner signer, CancellationToken ct)
    {
        if (path == null
            || !signer.TryVerify(token, ReadScope, out var payload)
            || payload.Split('|') is not [var book, var file, .. var spoken]
            || !Guid.TryParse(book, out var bookId)
            || !Guid.TryParse(file, out var fileId)
            || await opener.OpenAsync(bookId, fileId, ct) is not { } ebook)
        {
            return Results.NotFound();
        }

        http.Response.Headers.ContentSecurityPolicy = ContentPolicy;
        http.Response.Headers.CacheControl = "private, max-age=3600";
        if (path == "manifest.json") return Results.Json(ebook.Manifest, contentType: EbookManifest.MediaType);
        if (path == "positions.json") return Results.Json(ebook.Positions, contentType: EbookPositions.MediaType);

        Guid? audiobookId = spoken is [var audiobook] && Guid.TryParse(audiobook, out var parsed) ? parsed : null;
        if (path == "narration.json")
        {
            return audiobookId is { } narrator && await readAlong.FindMapAsync(bookId, fileId, narrator, ct) is { } map ? Results.Json(map.Pages) : Results.NotFound();
        }

        var folderEnd = path.IndexOf('/') + 1;
        var pathInBook = path[folderEnd..];
        var content = path[..folderEnd] switch
        {
            "content/" => await opener.ReadAsync(ebook, pathInBook, audiobookId != null, ct),
            "document/" => await opener.ReadDocumentAsync(ebook, pathInBook, audiobookId != null, ct),
            "picture/" => await opener.ReadTvPictureAsync(ebook, pathInBook, side, ct),
            _ => null
        };
        return content == null ? Results.NotFound() : Results.Bytes(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    private static async Task<IResult> ListAnnotationsAsync(Guid bookId, ClaimsPrincipal user, IAnnotationManager manager, CancellationToken ct) =>
        user.GetProfileId() is { } profileId ? OrNotFound(await manager.ListAsync(profileId, bookId, user.GetMediaAccessFilter(), ct)) : Results.Forbid();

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
