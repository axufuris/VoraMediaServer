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
        return routes;
    }

    private static void Map(RouteHandlerBuilder route, string name) =>
        route.WithName(name).DisableAntiforgery().Produces<ReadingImportVM>(StatusCodes.Status200OK).ProducesProblem(StatusCodes.Status400BadRequest);

    private static async Task<IResult> RunAsync(IFormFile file, bool? replaceRatings, bool save, ClaimsPrincipal user, IReadingImportManager manager, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        if (file.Length > LargestFile) return Refuse("The file is larger than 20 MB.");

        using var reader = new StreamReader(file.OpenReadStream());
        var text = await reader.ReadToEndAsync(cancellationToken);
        return await manager.RunAsync(profileId, text, replaceRatings ?? false, save, user.GetMediaAccessFilter(), cancellationToken) is { } result
            ? Results.Ok(result)
            : Refuse("This isn't a Goodreads or StoryGraph export. Pick the CSV file you exported there.");
    }

    private static IResult Refuse(string detail) => Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
}
