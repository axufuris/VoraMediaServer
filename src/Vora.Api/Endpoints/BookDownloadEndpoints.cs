using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.BookDownloads;
using Vora.Application.Media;
using Vora.Application.Streaming;

namespace Vora.Api.Endpoints;

public class SaveEReaderDto
{
    public string? Address { get; set; }
}

public static class BookDownloadEndpoints
{
    private const string Scope = "book-download";
    private const string AsEpub = "epub";
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(1);

    public static IEndpointRouteBuilder MapBookDownloadEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/book-downloads").WithTags("Book downloads").RequireAuthorization();
        group.MapGet("/e-reader", GetEReaderAsync).WithName("GetEReader").Produces<EReaderVM>().Produces(StatusCodes.Status403Forbidden);
        group.MapPut("/e-reader", SaveEReaderAsync).WithName("SaveEReader").Produces<EReaderVM>().ProducesProblem(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status403Forbidden);
        group.MapGet("/{itemId:guid}", DescribeAsync).WithName("GetBookDownloads").Produces<BookDownloadsVM>().Produces(StatusCodes.Status403Forbidden).Produces(StatusCodes.Status404NotFound);
        group.MapGet("/{itemId:guid}/{fileId:guid}/url", GetAddressAsync)
            .WithName("GetBookDownloadUrl")
            .Produces<BookDownloadAddressVM>()
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapPost("/{itemId:guid}/{fileId:guid}/send", SendAsync)
            .WithName("SendBookToEReader")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        routes.MapGet("/api/book-downloads/file/{token}", DownloadAsync)
            .WithTags("Book downloads")
            .WithName("DownloadBook")
            .AllowAnonymous()
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        return routes;
    }

    private static Guid? Downloader(ClaimsPrincipal user) => user.CanDownloadBookFiles() ? user.GetProfileId() : null;

    private static async Task<IResult> DescribeAsync(Guid itemId, ClaimsPrincipal user, IBookDownloadManager downloads, CancellationToken ct)
    {
        if (Downloader(user) is not { } profileId) return Results.Forbid();
        return await downloads.DescribeAsync(profileId, itemId, user.GetMediaAccessFilter(), ct) is { } found ? Results.Ok(found) : Results.NotFound();
    }

    private static async Task<IResult> GetAddressAsync(
        Guid itemId, Guid fileId, [FromQuery] bool? epub, ClaimsPrincipal user, IBookDownloadManager downloads, IStreamingTokenSigner signer, CancellationToken ct)
    {
        if (Downloader(user) is null) return Results.Forbid();
        if (await downloads.FindAsync(itemId, fileId, epub == true, user.GetMediaAccessFilter(), ct) is not { } found) return Results.NotFound();
        if (found.File is null) return Results.Problem(found.WhyNot, statusCode: StatusCodes.Status409Conflict, title: "This file can't be downloaded");
        return Results.Ok(new BookDownloadAddressVM
        {
            Url = $"/api/book-downloads/file/{signer.Sign(Scope, $"{itemId:N}|{fileId:N}|{(epub == true ? AsEpub : string.Empty)}", Ttl)}",
            ExpiresAt = DateTime.UtcNow.Add(Ttl)
        });
    }

    private static async Task<IResult> DownloadAsync(string token, HttpContext http, IBookDownloadManager downloads, IStreamingTokenSigner signer, CancellationToken ct)
    {
        if (!signer.TryVerify(token, Scope, out var payload)
            || payload.Split('|') is not [var item, var file, var form]
            || !Guid.TryParse(item, out var itemId)
            || !Guid.TryParse(file, out var fileId)
            || await downloads.FindAsync(itemId, fileId, form == AsEpub, MediaAccessFilter.Everything, ct) is not { File: { } download })
        {
            return Results.NotFound();
        }

        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(download.Path, download.MediaType, download.FileName, enableRangeProcessing: true);
    }

    private static async Task<IResult> SendAsync(Guid itemId, Guid fileId, ClaimsPrincipal user, IBookDownloadManager downloads, CancellationToken ct)
    {
        if (Downloader(user) is not { } profileId) return Results.Forbid();
        return await downloads.SendAsync(profileId, itemId, fileId, user.GetMediaAccessFilter(), ct) is { } problem
            ? Results.Problem(problem, statusCode: StatusCodes.Status409Conflict, title: "This book wasn't sent")
            : Results.NoContent();
    }

    private static async Task<IResult> GetEReaderAsync(ClaimsPrincipal user, IBookDownloadManager downloads) =>
        Downloader(user) is { } profileId ? Results.Ok(await downloads.GetEReaderAsync(profileId)) : Results.Forbid();

    private static async Task<IResult> SaveEReaderAsync([FromBody] SaveEReaderDto body, ClaimsPrincipal user, IBookDownloadManager downloads)
    {
        if (Downloader(user) is not { } profileId) return Results.Forbid();
        return await downloads.SaveEReaderAsync(profileId, body.Address) is { } problem
            ? Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest)
            : Results.Ok(await downloads.GetEReaderAsync(profileId));
    }
}
