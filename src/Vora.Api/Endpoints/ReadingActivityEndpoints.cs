using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books.Activity;

namespace Vora.Api.Endpoints;

public static class ReadingActivityEndpoints
{
    public static IEndpointRouteBuilder MapReadingActivityEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/reading/now", async (IReadingNowManager manager, CancellationToken ct) => Results.Ok(await manager.ListAsync(ct)))
            .WithTags("Books (Admin)")
            .WithSummary("Who is reading or listening to a book or comic right now")
            .RequireAuthorization("AdminOnly")
            .Produces<List<ReadingNowVM>>();

        routes.MapPost("/api/reading/errors", ReportErrorAsync)
            .WithTags("Books")
            .WithSummary("Write a reader's problem to the server's log")
            .RequireAuthorization()
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        return routes;
    }

    private static async Task<IResult> ReportErrorAsync([FromBody] ReaderErrorDto body, ClaimsPrincipal user, HttpRequest request, IReaderErrorManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.ReportAsync(profileId, request.ReadReadingDevice(), body, user.GetMediaAccessFilter(), ct)
            ? Results.NoContent()
            : Results.Problem("This device reported several problems within a minute.", statusCode: StatusCodes.Status429TooManyRequests);
    }
}
