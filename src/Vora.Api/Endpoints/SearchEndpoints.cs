using System.Security.Claims;
using Vora.Api.Extensions;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;

namespace Vora.Api.Endpoints;

public static class SearchEndpoints
{
    public static RouteGroupBuilder MapSearchEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/search").WithTags("Global Search").RequireAuthorization();

        group.MapGet("/", SearchAllAsync)
            .WithName("SearchAll")
            .Produces<GlobalSearchVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        return group;
    }

    private static async Task<IResult> SearchAllAsync(string? q, ClaimsPrincipal user, HttpContext httpContext, ISearchManager manager, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 3)
        {
            return Results.BadRequest(new { Message = "Search query must be at least 3 characters." });
        }

        var results = await manager.SearchAllAsync(
            q.Trim(),
            user.HasAllLibraryAccess(),
            user.GetAllowedLibraryIds(),
            user.GetAllowedMovieRatings(),
            user.GetAllowedTvRatings(),
            user.GetAllowedMusicRatings(),
            user.BlockUnratedContent(),
            liveTvViewer: new LiveTvSearchViewer(user.GetAccountId(), user.GetProfileId(), httpContext.Request.Headers["X-Vora-Device-Id"].FirstOrDefault(), user.IsAdmin()),
            cancellationToken: cancellationToken);

        return Results.Ok(results);
    }
}
