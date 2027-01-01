using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Books.Recaps;

namespace Vora.Api.Endpoints;

public class BookRecapsSettingDto
{
    public bool IsOn { get; set; }
}

public static class RecapEndpoints
{
    public static IEndpointRouteBuilder MapRecapEndpoints(this IEndpointRouteBuilder routes)
    {
        var books = routes.MapGroup("/api/books").WithTags("Books").RequireAuthorization();
        books.MapGet("/{bookId:guid}/recap", GetAsync).WithName("GetBookRecap").Produces<BookRecapVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        books.MapPost("/{bookId:guid}/recap", StartAsync).WithName("MakeBookRecap").Produces<BookRecapVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        books.MapGet("/{bookId:guid}/characters", GetCharactersAsync).WithName("GetBookCharacters").Produces<BookCharactersVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        books.MapPost("/{bookId:guid}/characters", StartCharactersAsync).WithName("MakeBookCharacters").Produces<BookCharactersVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        books.MapPut("/recaps", SetOnAsync).WithName("SetBookRecaps").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound);
        return routes;
    }

    private static async Task<IResult> GetAsync(Guid bookId, ClaimsPrincipal user, IRecapManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.GetAsync(profileId, bookId, user.GetMediaAccessFilter(), ct) is { } recap ? Results.Ok(recap) : Results.NotFound();
    }

    private static async Task<IResult> StartAsync(Guid bookId, ClaimsPrincipal user, IRecapManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.StartAsync(profileId, bookId, user.GetMediaAccessFilter(), ct) is { } recap ? Results.Ok(recap) : Results.NotFound();
    }

    private static async Task<IResult> GetCharactersAsync(Guid bookId, ClaimsPrincipal user, IRecapManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.GetCharactersAsync(profileId, bookId, user.GetMediaAccessFilter(), ct) is { } characters ? Results.Ok(characters) : Results.NotFound();
    }

    private static async Task<IResult> StartCharactersAsync(Guid bookId, ClaimsPrincipal user, IRecapManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.StartCharactersAsync(profileId, bookId, user.GetMediaAccessFilter(), ct) is { } characters ? Results.Ok(characters) : Results.NotFound();
    }

    private static async Task<IResult> SetOnAsync([FromBody] BookRecapsSettingDto body, ClaimsPrincipal user, IRecapManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        return await manager.SetOnAsync(profileId, body.IsOn, ct) ? Results.NoContent() : Results.NotFound();
    }
}
