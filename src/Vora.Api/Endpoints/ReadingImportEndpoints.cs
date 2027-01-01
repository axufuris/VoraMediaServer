using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books.Import;

namespace Vora.Api.Endpoints;

public static class ReadingImportEndpoints
{
    private const long LargestFile = 20 * 1024 * 1024;

    public static IEndpointRouteBuilder MapReadingImportEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/books/import").WithTags("Books").RequireAuthorization();
        Map(group.MapPost("/preview", (IFormFile file, [FromQuery] bool? replaceRatings, ClaimsPrincipal user, IReadingImportManager manager, CancellationToken ct) => RunAsync(file, replaceRatings, false, user, manager, ct)), "PreviewReadingImport");
        Map(group.MapPost("/", (IFormFile file, [FromQuery] bool? replaceRatings, ClaimsPrincipal user, IReadingImportManager manager, CancellationToken ct) => RunAsync(file, replaceRatings, true, user, manager, ct)), "ImportReading");
        group.MapGet("/servers", async (IReadingServerImport servers, CancellationToken ct) => Results.Ok(await servers.GetServersAsync(ct))).WithName("GetReadingImportServers").Produces<List<ReadingServerVM>>(StatusCodes.Status200OK);
        MapServer(group.MapPost("/servers/{serverId}/preview", (string serverId, [FromBody] ReadingServerImportRequest request, ClaimsPrincipal user, IReadingServerImport servers, CancellationToken ct) => RunServerAsync(serverId, request, false, user, servers, ct)), "PreviewReadingServerImport");
        MapServer(group.MapPost("/servers/{serverId}", (string serverId, [FromBody] ReadingServerImportRequest request, ClaimsPrincipal user, IReadingServerImport servers, CancellationToken ct) => RunServerAsync(serverId, request, true, user, servers, ct)), "ImportReadingFromServer");
        return routes;
    }

    private static void Map(RouteHandlerBuilder route, string name) =>
        route.WithName(name).DisableAntiforgery().Produces<ReadingImportVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest);

    private static void MapServer(RouteHandlerBuilder route, string name) =>
        route.WithName(name).Produces<ReadingImportVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);

    private static async Task<IResult> RunServerAsync(string serverId, ReadingServerImportRequest request, bool save, ClaimsPrincipal user, IReadingServerImport servers, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        if (await servers.RunAsync(profileId, serverId, request, save, user.GetMediaAccessFilter(), cancellationToken) is not { } result) return Results.NotFound();
        return result.Import is { } import ? Results.Ok(import) : Refuse(result.WhyNot ?? "The history couldn't be read.");
    }

    private static async Task<IResult> RunAsync(IFormFile file, bool? replaceRatings, bool save, ClaimsPrincipal user, IReadingImportManager manager, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        if (file.Length > LargestFile) return Refuse("The file is larger than 20 MB.");

        using var reader = new StreamReader(file.OpenReadStream());
        var text = await reader.ReadToEndAsync(cancellationToken);
        return await manager.RunAsync(profileId, text, replaceRatings ?? false, save, user.GetMediaAccessFilter(), cancellationToken) is { } result
            ? Results.Ok(result)
            : Refuse("This isn't a Goodreads, StoryGraph or Calibre export. Pick the CSV file you exported there.");
    }

    private static IResult Refuse(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
}
