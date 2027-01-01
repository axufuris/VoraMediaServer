using System.Security.Claims;
using Vora.Api.Extensions;
using Vora.Application.Favorites;

namespace Vora.Api.Endpoints;

public static class FavoriteEndpoints
{
    public static IEndpointRouteBuilder MapFavoriteEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/favorites").WithTags("Favorites").RequireAuthorization();
        group.MapGet("/", GetAsync).WithName("ListFavorites").Produces<FavoritesVM>(StatusCodes.Status200OK).Produces(StatusCodes.Status401Unauthorized);
        MapKind(group, "titles", FavoriteKind.Title, "Title");
        MapKind(group, "series", FavoriteKind.BookSeries, "Series");
        MapKind(group, "people", FavoriteKind.Person, "Person");
        return routes;
    }

    private static void MapKind(RouteGroupBuilder group, string path, FavoriteKind kind, string name)
    {
        group.MapPut($"/{path}/{{id:guid}}", async (Guid id, ClaimsPrincipal user, IFavoritesManager favorites, CancellationToken ct) =>
                user.GetProfileId() is not { } profileId ? Results.Unauthorized()
                : await favorites.AddAsync(profileId, kind, id, user.GetMediaAccessFilter(), ct) ? Results.NoContent() : Results.NotFound())
            .WithName($"AddFavorite{name}").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status401Unauthorized).Produces(StatusCodes.Status404NotFound);
        group.MapDelete($"/{path}/{{id:guid}}", async (Guid id, ClaimsPrincipal user, IFavoritesManager favorites, CancellationToken ct) =>
            {
                if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
                await favorites.RemoveAsync(profileId, kind, id, ct);
                return Results.NoContent();
            })
            .WithName($"RemoveFavorite{name}").Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status401Unauthorized);
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal user, IFavoritesManager favorites, CancellationToken ct) =>
        user.GetProfileId() is { } profileId ? Results.Ok(await favorites.GetAsync(profileId, ct)) : Results.Unauthorized();
}
