using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Collections;
using Vora.Domain.Entities.Playlists;
using Vora.Application.Collections.Requests;
using Vora.Application.Collections.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Api.Endpoints;

public static class CollectionEndpoints
{
    public static RouteGroupBuilder MapCollectionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/collections").WithTags("Collections").RequireAuthorization();

        group.MapGet("/", GetAllCollectionsAsync)
            .WithName("ListAllCollections")
            .Produces<IEnumerable<CollectionSummaryVM>>(StatusCodes.Status200OK);

        group.MapGet("/global", GetGlobalCollectionsAsync)
            .WithName("ListGlobalCollections")
            .Produces<IEnumerable<CollectionSummaryVM>>(StatusCodes.Status200OK);

        group.MapGet("/library/{libraryId:guid}", GetLibraryCollectionsAsync)
            .WithName("ListLibraryCollections")
            .Produces<IEnumerable<CollectionSummaryVM>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", GetCollectionAsync)
            .WithName("GetCollectionDetails")
            .Produces<CollectionDetailsVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/holding/{mediaId:guid}", GetCollectionsHoldingAsync)
            .WithName("ListCollectionsHolding")
            .RequireAuthorization("AdminOnly")
            .Produces<IReadOnlyCollection<Guid>>(StatusCodes.Status200OK);

        group.MapPost("/", CreateCollectionAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status201Created);

        group.MapPost("/{id:guid}/items/{mediaId:guid}", AddItemAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent);

        group.MapPost("/{id:guid}/description/refresh", RefreshDescriptionAsync)
            .RequireAuthorization("AdminOnly")
            .Produces<CollectionDescriptionResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/sync-chronology", ApplyChronologyAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status400BadRequest);

        group.MapPut("/{id:guid}", UpdateCollectionAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent);

        group.MapPut("/{id:guid}/hidden", SetCollectionHiddenAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}/items/reorder", ReorderItemsAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent);

        group.MapPut("/{id:guid}/items/{mediaId:guid}/chronology", SetItemChronologyAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent);

        group.MapDelete("/{id:guid}/items/{mediaId:guid}", RemoveItemAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent);

        group.MapDelete("/{id:guid}", DeleteCollectionAsync)
            .RequireAuthorization("AdminOnly")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest);

        return group;
    }

    private static async Task<IResult> GetAllCollectionsAsync(HttpRequest http, ICollectionManager manager)
    {
        var collections = await manager.GetAllCollectionsAsync(http.GetCollectionAccess());
        return Results.Ok(collections);
    }

    private static async Task<IResult> GetGlobalCollectionsAsync([FromQuery] bool? includeHidden, ClaimsPrincipal user, HttpRequest http, ICollectionManager manager)
    {
        var collections = await manager.GetGlobalCollectionsAsync(http.GetCollectionAccess(), includeHidden == true && user.IsAdmin());
        return Results.Ok(collections);
    }

    private static async Task<IResult> RefreshDescriptionAsync(Guid id, ICollectionDescriptionService service, CancellationToken ct)
    {
        var description = await service.RefreshAsync(id, ct);
        return description == null ? Results.NotFound() : Results.Ok(new CollectionDescriptionResponse { Description = description });
    }

    private static async Task<IResult> GetLibraryCollectionsAsync(Guid libraryId, [FromQuery] bool? includeHidden, ClaimsPrincipal user, HttpRequest http, ICollectionManager manager)
    {
        var collections = await manager.GetLibraryCollectionsAsync(libraryId, http.GetCollectionAccess(), includeHidden == true && user.IsAdmin());
        return Results.Ok(collections);
    }

    private static async Task<IResult> GetCollectionAsync(Guid id, [FromQuery] CollectionSortOrder? sort, ClaimsPrincipal user, HttpRequest http, ICollectionManager manager)
    {
        var collection = await manager.GetCollectionDetailsAsync(id, user.GetProfileId(), http.GetCollectionAccess(), sort);
        return collection != null ? Results.Ok(collection) : Results.NotFound();
    }

    private static async Task<IResult> GetCollectionsHoldingAsync(Guid mediaId, ICollectionManager manager) =>
        Results.Ok(await manager.GetCollectionsHoldingAsync(mediaId));

    private static IResult NoReadingRules() => Results.BadRequest(new { Error = "A collection can't be filled with books or comics by rules." });

    private static async Task<IResult> CreateCollectionAsync([FromBody] CreateCollectionRequest request, ICollectionManager manager)
    {
        if (request.SmartMediaType?.IsReading() == true) return NoReadingRules();
        var id = await manager.CreateCollectionAsync(request);
        return Results.Created($"/api/collections/{id}", new { Id = id });
    }

    private static async Task<IResult> AddItemAsync(Guid id, Guid mediaId, ICollectionManager manager)
    {
        await manager.AddMediaToCollectionAsync(id, mediaId);
        return Results.NoContent();
    }

    private static async Task<IResult> ApplyChronologyAsync(Guid id, ICollectionManager manager)
    {
        var refusal = await manager.QueueChronologySyncAsync(id);
        return refusal == null ? Results.Accepted() : Results.BadRequest(new { Error = refusal });
    }

    private static async Task<IResult> UpdateCollectionAsync(Guid id, [FromBody] UpdateCollectionRequest request, ICollectionManager manager)
    {
        if (request.SmartMediaType?.IsReading() == true) return NoReadingRules();
        await manager.UpdateCollectionAsync(id, request);
        return Results.NoContent();
    }

    private static async Task<IResult> SetCollectionHiddenAsync(Guid id, [FromBody] SetCollectionHiddenRequest request, ICollectionManager manager)
    {
        return await manager.SetHiddenAsync(id, request.Hidden) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> ReorderItemsAsync(Guid id, [FromBody] ReorderCollectionRequest request, ICollectionManager manager)
    {
        await manager.ReorderCollectionItemsAsync(id, request.MediaItemIds);
        return Results.NoContent();
    }

    private static async Task<IResult> SetItemChronologyAsync(Guid id, Guid mediaId, [FromBody] SetItemChronologyRequest request, ICollectionManager manager)
    {
        await manager.SetItemInUniverseYearAsync(id, mediaId, request.InUniverseYear, request.Locked);
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveItemAsync(Guid id, Guid mediaId, ICollectionManager manager)
    {
        await manager.RemoveMediaFromCollectionAsync(id, mediaId);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteCollectionAsync(Guid id, ICollectionManager manager)
    {
        try
        {
            await manager.DeleteCollectionAsync(id);
            return Results.NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { ex.Message });
        }
    }
}
