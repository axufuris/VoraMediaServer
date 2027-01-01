using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Vora.Api.Extensions;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;

namespace Vora.Api.Endpoints;

public static class SearchEndpoints
{
    private const int MinimumQueryLength = 3;

    public static RouteGroupBuilder MapSearchEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/search").WithTags("Global Search").RequireAuthorization();

        group.MapGet("/", SearchAllAsync)
            .WithName("SearchAll")
            .Produces<GlobalSearchVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        group.MapGet("/live-tv", SearchLiveTvAsync)
            .WithName("SearchLiveTv")
            .Produces<List<LiveTvSearchResultVM>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        return group;
    }

    private static async Task<IResult> SearchAllAsync(string? q, ClaimsPrincipal user, HttpContext httpContext, ISearchManager manager, CancellationToken cancellationToken)
    {
        if (!TryQuery(q, out var query))
        {
            return TooShort();
        }

        var results = await manager.SearchAllAsync(
            query,
            user.HasAllLibraryAccess(),
            user.GetAllowedLibraryIds(),
            user.GetAllowedMovieRatings(),
            user.GetAllowedTvRatings(),
            user.GetAllowedMusicRatings(),
            user.BlockUnratedContent(),
            liveTvViewer: LiveTvViewer(user, httpContext),
            readingViewer: new ReadingSearchViewer(
                user.GetProfileId(),
                user.GetMediaAccessFilter(),
                httpContext.Request.ClientShows(ClientCapabilities.Ebooks),
                httpContext.Request.ClientShows(ClientCapabilities.Audiobooks),
                httpContext.Request.ClientShows(ClientCapabilities.Comics),
                httpContext.Request.GetCollectionAccess()),
            cancellationToken: cancellationToken);

        return Results.Ok(results);
    }

    private static async Task<IResult> SearchLiveTvAsync(string? q, ClaimsPrincipal user, HttpContext httpContext, ILiveTvSearch liveTvSearch, CancellationToken cancellationToken)
    {
        if (!TryQuery(q, out var query))
        {
            return TooShort();
        }

        return Results.Ok(await liveTvSearch.SearchAsync(query, LiveTvViewer(user, httpContext), LiveTvSearch.GuideResultLimit, cancellationToken));
    }

    private static bool TryQuery(string? q, [NotNullWhen(true)] out string? query)
    {
        query = q?.Trim();
        return query is { Length: >= MinimumQueryLength };
    }

    private static IResult TooShort() => Results.BadRequest(new { Message = $"Search query must be at least {MinimumQueryLength} characters." });

    private static LiveTvSearchViewer LiveTvViewer(ClaimsPrincipal user, HttpContext httpContext) =>
        new(user.GetAccountId(), user.GetProfileId(), httpContext.Request.Headers["X-Vora-Device-Id"].FirstOrDefault(), user.IsAdmin());
}
