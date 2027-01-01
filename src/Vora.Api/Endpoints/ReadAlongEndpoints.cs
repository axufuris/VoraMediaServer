using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Books.ViewModels;
using Vora.Application.ModelFiles;

namespace Vora.Api.Endpoints;

public class ReadAlongSettingsDto
{
    public bool IsOn { get; set; }
    public string? Model { get; set; }
}

public class LinkBookDto
{
    public Guid OtherBookId { get; set; }
}

public class RemovedReadAlongFilesDto
{
    public int Removed { get; set; }
}

public static class ReadAlongEndpoints
{
    public static IEndpointRouteBuilder MapReadAlongEndpoints(this IEndpointRouteBuilder routes)
    {
        var admin = routes.MapGroup("/api/read-along").WithTags("Books").RequireAuthorization("AdminOnly");
        admin.MapGet("/", async (IReadAlongManager manager, CancellationToken ct) => Results.Ok(await manager.GetOverviewAsync(ct))).WithName("GetReadAlongOverview").Produces<ReadAlongOverviewVM>(StatusCodes.Status200OK);
        admin.MapPut("/", SaveSettingsAsync).WithName("SaveReadAlongSettings").Produces<ReadAlongOverviewVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest);
        admin.MapPost("/retry", RetryAsync).WithName("RetryReadAlong").Produces(StatusCodes.Status202Accepted);
        admin.MapDelete("/models/{modelId}", RemoveModel).WithName("RemoveSpeechModel").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        admin.MapGet("/packs", (IModelPacks packs) => Results.Ok(packs.List())).WithName("ListModelPacks").Produces<List<ModelPackVM>>(StatusCodes.Status200OK);
        admin.MapPost("/packs/{packId}/download", (string packId, IModelPacks packs) => packs.Download(packId) ? Results.Accepted() : Results.NotFound()).WithName("DownloadModelPack").Produces(StatusCodes.Status202Accepted).Produces(StatusCodes.Status404NotFound);
        admin.MapDelete("/packs/{packId}", RemovePack).WithName("RemoveModelPack").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        routes.MapPost("/api/libraries/{libraryId:guid}/read-along-files/remove", RemoveFilesAsync)
            .WithTags("Books").RequireAuthorization("AdminOnly").WithName("RemoveReadAlongFilesBesideBooks")
            .Produces<RemovedReadAlongFilesDto>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);

        var books = routes.MapGroup("/api/books").WithTags("Books").RequireAuthorization();
        books.MapGet("/{bookId:guid}/place-from/{otherBookId:guid}", FindPlaceAsync).WithName("FindBookPlaceFromOtherEdition").Produces<BookPlaceVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        books.MapPost("/{bookId:guid}/read-along/{audiobookId:guid}", MakeAsync).RequireAuthorization("AdminOnly").WithName("MakeReadAlong").Produces(StatusCodes.Status202Accepted).Produces(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        books.MapPost("/{bookId:guid}/link", LinkAsync).RequireAuthorization("AdminOnly").WithName("LinkBookEdition").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        books.MapDelete("/{bookId:guid}/link", UnlinkAsync).RequireAuthorization("AdminOnly").WithName("UnlinkBookEdition").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<IResult> SaveSettingsAsync([FromBody] ReadAlongSettingsDto body, IReadAlongManager manager, CancellationToken ct) =>
        await manager.SaveSettingsAsync(body.IsOn, body.Model, ct)
            ? Results.Ok(await manager.GetOverviewAsync(ct))
            : Results.Problem("There is no speech model with that name.", statusCode: StatusCodes.Status400BadRequest);

    private static async Task<IResult> RetryAsync(IReadAlongManager manager, CancellationToken ct)
    {
        await manager.RetryFailedAsync(ct);
        return Results.Accepted();
    }

    private static IResult RemoveModel(string modelId, IReadAlongManager manager)
    {
        try
        {
            return manager.RemoveModel(modelId) ? Results.NoContent() : Results.NotFound();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Results.Problem("The model is in use. Try again when no book is being listened to.", statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static IResult RemovePack(string packId, IModelPacks packs)
    {
        try
        {
            return packs.Remove(packId) switch
            {
                ModelPackRemoval.Removed => Results.NoContent(),
                ModelPackRemoval.Downloading => Results.Problem("It is still being downloaded.", statusCode: StatusCodes.Status409Conflict),
                _ => Results.NotFound()
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Results.Problem("The files are in use. Try again in a moment.", statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> RemoveFilesAsync(Guid libraryId, IReadAlongManager manager, CancellationToken ct) =>
        await manager.RemoveFilesBesideBooksAsync(libraryId, ct) is { } removed ? Results.Ok(new RemovedReadAlongFilesDto { Removed = removed }) : Results.NotFound();

    private static async Task<IResult> FindPlaceAsync(Guid bookId, Guid otherBookId, ClaimsPrincipal user, IEditionManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.FindPlaceAsync(profileId, bookId, otherBookId, user.GetMediaAccessFilter(), ct) is { } place ? Results.Ok(place) : Results.NotFound();
    }

    private static async Task<IResult> MakeAsync(Guid bookId, Guid audiobookId, IReadAlongManager manager, CancellationToken ct) =>
        await manager.RequestAsync(bookId, audiobookId, ct) switch
        {
            ReadAlongRequestOutcome.Queued => Results.Accepted(),
            ReadAlongRequestOutcome.TurnedOff => Results.Problem("Read-along is turned off in the server's settings.", statusCode: StatusCodes.Status409Conflict),
            ReadAlongRequestOutcome.TurnedOffForLibrary => Results.Problem("Read-along is off for this library.", statusCode: StatusCodes.Status409Conflict),
            _ => Results.NotFound()
        };

    private static async Task<IResult> LinkAsync(Guid bookId, [FromBody] LinkBookDto body, IEditionManager manager, CancellationToken ct) =>
        await manager.LinkAsync(bookId, body.OtherBookId, ct) ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> UnlinkAsync(Guid bookId, IEditionManager manager, CancellationToken ct) =>
        await manager.UnlinkAsync(bookId, ct) ? Results.NoContent() : Results.NotFound();
}
