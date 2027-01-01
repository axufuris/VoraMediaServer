using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Ai;
using Vora.Application.Recommendations;
using Vora.Application.Recommendations.Reading;
using Vora.Application.SmartLists;
using Vora.Application.Recommendations.ViewModels;
using Vora.Application.Ai.ViewModels;
using Vora.Application.Tasks;

namespace Vora.Api.Endpoints;

public static class RecommendationEndpoints
{
    public static IEndpointRouteBuilder MapRecommendationEndpoints(this IEndpointRouteBuilder routes)
    {
        MapClientRecommendationEndpoints(routes);
        MapAdminRecommendationEndpoints(routes);
        return routes;
    }

    private static void MapClientRecommendationEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/recommendations").WithTags("Recommendations").RequireAuthorization().RequireFeature(FeatureGate.ForYou);

        group.MapGet("/providers", GetProvidersAsync)
            .WithName("ListRecommendationProviders")
            .Produces<List<string>>(StatusCodes.Status200OK);

        group.MapGet("/global", GetGlobalAsync)
            .WithName("GetGlobalRecommendations")
            .Produces<List<RecommendationListVM>>(StatusCodes.Status200OK);

        group.MapGet("/reading", GetReadingAsync)
            .WithName("GetReadingRecommendations")
            .Produces<List<ReadingRecommendationListVM>>(StatusCodes.Status200OK);

        var libraryGroup = routes.MapGroup("/api/libraries/{libraryId:guid}/recommendations")
            .WithTags("Recommendations")
            .RequireAuthorization()
            .RequireFeature(FeatureGate.ForYou);

        libraryGroup.MapGet("/", GetForLibraryAsync)
            .WithName("GetLibraryRecommendations")
            .Produces<List<RecommendationListVM>>(StatusCodes.Status200OK);

        libraryGroup.MapGet("/reading", GetReadingForLibraryAsync)
            .WithName("GetLibraryReadingRecommendations")
            .Produces<List<ReadingRecommendationListVM>>(StatusCodes.Status200OK);
    }

    private static void MapAdminRecommendationEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/admin/ai-stats").WithTags("AI Stats (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/", GetAiStatsAsync)
            .Produces<AiStatsDashboardVM>(StatusCodes.Status200OK);

        group.MapPost("/trigger", TriggerAiTaskAsync)
            .Produces(StatusCodes.Status200OK);
    }

    private static async Task<IResult> GetProvidersAsync(IRecommendationManager manager)
    {
        var providers = await manager.GetActiveProviderIdsAsync();
        return Results.Ok(providers);
    }

    private static async Task<IResult> GetGlobalAsync(
        [FromQuery] string? providerId,
        [FromQuery] string? excludeLibraryIds,
        ClaimsPrincipal user,
        IRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null)
        {
            return Results.Unauthorized();
        }

        var lists = await manager.GetRecommendationsAsync(
            profileId.Value,
            null,
            user.HasAllLibraryAccess(),
            user.GetAllowedLibraryIds(),
            user.GetAllowedMovieRatings(),
            user.GetAllowedTvRatings(),
            user.BlockUnratedContent(),
            providerId,
            QueryGuidList.Parse(excludeLibraryIds));

        return Results.Ok(lists);
    }

    private static async Task<IResult> GetForLibraryAsync(
        Guid libraryId,
        [FromQuery] string? providerId,
        ClaimsPrincipal user,
        IRecommendationManager manager)
    {
        var profileId = user.GetProfileId();
        if (profileId == null)
        {
            return Results.Unauthorized();
        }

        if (!user.HasAllLibraryAccess() && !user.GetAllowedLibraryIds().Contains(libraryId))
        {
            return Results.Forbid();
        }

        var lists = await manager.GetRecommendationsAsync(
            profileId.Value,
            libraryId,
            user.HasAllLibraryAccess(),
            user.GetAllowedLibraryIds(),
            user.GetAllowedMovieRatings(),
            user.GetAllowedTvRatings(),
            user.BlockUnratedContent(),
            providerId);

        return Results.Ok(lists);
    }

    private static async Task<IResult> GetReadingAsync(
        [FromQuery] string? excludeLibraryIds,
        ClaimsPrincipal user,
        HttpRequest request,
        IReadingRecommendationManager manager,
        CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId)
        {
            return Results.Unauthorized();
        }

        return Results.Ok(await manager.GetForHomeAsync(profileId, KindsShown(request), user.GetMediaAccessFilter(), QueryGuidList.Parse(excludeLibraryIds), cancellationToken));
    }

    private static async Task<IResult> GetReadingForLibraryAsync(
        Guid libraryId,
        ClaimsPrincipal user,
        HttpRequest request,
        IReadingRecommendationManager manager,
        CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId)
        {
            return Results.Unauthorized();
        }

        if (!user.HasAllLibraryAccess() && !user.GetAllowedLibraryIds().Contains(libraryId))
        {
            return Results.Forbid();
        }

        return Results.Ok(await manager.GetForLibraryAsync(profileId, libraryId, KindsShown(request), user.GetMediaAccessFilter(), cancellationToken));
    }

    private static List<ReadingShelfKind> KindsShown(HttpRequest request)
    {
        var kinds = new List<ReadingShelfKind>();
        if (request.ClientShows(ClientCapabilities.Ebooks)) kinds.Add(ReadingShelfKind.Book);
        if (request.ClientShows(ClientCapabilities.Audiobooks)) kinds.Add(ReadingShelfKind.Audiobook);
        if (request.ClientShows(ClientCapabilities.Comics)) kinds.Add(ReadingShelfKind.ComicSeries);
        return kinds;
    }

    private static async Task<IResult> GetAiStatsAsync(
        DateTime? startDate,
        DateTime? endDate,
        int page,
        int pageSize,
        string? pluginId,
        IAiStatsManager manager)
    {
        var dashboard = await manager.GetDashboardAsync(startDate, endDate, page, pageSize, pluginId);
        return Results.Ok(dashboard);
    }

    private static IResult TriggerAiTaskAsync(ITaskQueueManager taskQueue)
    {
        taskQueue.QueueGenerateAiEmbeddings();
        taskQueue.QueuePrepareMusicForAiPlaylists();
        return Results.Ok();
    }
}
