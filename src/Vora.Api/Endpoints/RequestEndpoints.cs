using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.Dtos;
using Vora.Application.Requests.ViewModels;
using Vora.Plugins.Interfaces;

namespace Vora.Api.Endpoints;

public class ProviderOptionsRequestDto
{
    public required string ProviderId { get; set; }
    public required string OptionType { get; set; }
    public required string Hostname { get; set; }
    public int Port { get; set; }
    public bool UseSsl { get; set; }
    public required string ApiKey { get; set; }
    public string UrlBase { get; set; } = string.Empty;
}

public static class RequestEndpoints
{
    public static IEndpointRouteBuilder MapRequestEndpoints(this IEndpointRouteBuilder routes)
    {
        MapClientEndpoints(routes);
        MapAdminEndpoints(routes);
        return routes;
    }

    private static void MapClientEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/requests").WithTags("Requests").RequireAuthorization();

        group.MapGet("/status", GetRequestStatusAsync)
            .WithName("GetRequestStatus")
            .Produces<RequestStatusVM>(StatusCodes.Status200OK);
        group.MapGet("/reading/types", GetReadingTypesAsync)
            .WithName("GetReadingRequestTypes")
            .Produces<IEnumerable<ReadingRequestTypeVM>>(StatusCodes.Status200OK);
        group.MapGet("/reading/search", SearchReadingAsync)
            .WithName("SearchReadingRequestTitles")
            .Produces<RequestableTitlesVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/reading/match", MatchReadingAsync)
            .WithName("MatchReadingRequestTitle")
            .Produces<RequestableMatchVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapGet("/reading/missing-issues", GetMissingIssuesAsync)
            .WithName("GetMissingComicIssues")
            .Produces<RequestableTitlesVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPost("/reading", RequestReadingAsync)
            .WithName("RequestReading")
            .Produces<WatchlistRequestVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static void MapAdminEndpoints(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/requests").WithTags("Requests (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/", GetAllRequestsAsync)
            .Produces<IEnumerable<MediaRequestVM>>(StatusCodes.Status200OK);
        group.MapGet("/pending-count", GetPendingCountAsync)
            .Produces<RequestQueueCountVM>(StatusCodes.Status200OK);
        group.MapPut("/{id:guid}/approve", ApproveRequestAsync);
        group.MapGet("/{id:guid}/progress", GetProgressAsync)
            .Produces<RequestProgressVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapDelete("/{id:guid}", DeleteRequestAsync);

        var serversGroup = group.MapGroup("/servers");
        serversGroup.MapGet("/", GetServersAsync)
            .Produces<IEnumerable<RequestServerVM>>(StatusCodes.Status200OK);
        serversGroup.MapPost("/", AddServerAsync)
            .Produces<RequestServerVM>(StatusCodes.Status200OK);
        serversGroup.MapGet("/providers", GetProviders)
            .Produces<IEnumerable<RequestProviderVM>>(StatusCodes.Status200OK);
        serversGroup.MapPost("/options", GetProviderOptionsAsync)
            .Produces<IEnumerable<ProviderOptionDto>>(StatusCodes.Status200OK);
        serversGroup.MapPut("/{id:guid}", UpdateServerAsync);
        serversGroup.MapDelete("/{id:guid}", DeleteServerAsync);
    }

    private static async Task<IResult> GetAllRequestsAsync(IRequestManager manager) =>
        Results.Ok(await manager.GetAllRequestsAsync());

    private static async Task<IResult> GetPendingCountAsync(IRequestManager manager) =>
        Results.Ok(new RequestQueueCountVM { Pending = await manager.GetPendingCountAsync() });

    private static async Task<IResult> GetRequestStatusAsync([FromQuery] string externalId, [FromQuery] string type, ClaimsPrincipal user, IRequestManager manager)
    {
        var status = await manager.GetRequestStatusAsync(externalId, type, await user.GetMediaViewerAsync(manager));
        return Results.Ok(new RequestStatusVM { Status = status });
    }

    private static async Task<IResult> ApproveRequestAsync(Guid id, [FromQuery] int? profileId, IRequestManager manager)
    {
        var result = await manager.SendRequestAsync(id, null, profileId);
        return result.IsSent
            ? Results.Ok()
            : Results.BadRequest(new { Message = result.Message ?? "Failed to send request to the external server. Check your plugin settings." });
    }

    private static async Task<IResult> GetReadingTypesAsync(ClaimsPrincipal user, IReadingRequestManager manager) =>
        user.GetProfileId() is { } profileId ? Results.Ok(await manager.GetTypesAsync(profileId)) : Results.Unauthorized();

    private static async Task<IResult> SearchReadingAsync(ClaimsPrincipal user, [FromQuery] string type, [FromQuery] string q, IReadingRequestManager manager, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        return await manager.SearchAsync(profileId, type, q, cancellationToken) is { } found ? Results.Ok(found) : Results.NotFound();
    }

    private static async Task<IResult> MatchReadingAsync(ClaimsPrincipal user, [FromQuery] string type, [FromQuery] string title, [FromQuery] string? author, IReadingRequestManager manager, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        return await manager.MatchAsync(profileId, type, title, author, cancellationToken) is { } match ? Results.Ok(match) : Results.NotFound();
    }

    private static async Task<IResult> GetMissingIssuesAsync(ClaimsPrincipal user, [FromQuery] Guid runId, IReadingRequestManager manager, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        return await manager.GetMissingIssuesAsync(profileId, runId, cancellationToken) is { } missing ? Results.Ok(missing) : Results.NotFound();
    }

    private static async Task<IResult> RequestReadingAsync(ClaimsPrincipal user, [FromBody] CreateReadingRequestDto request, IReadingRequestManager manager, CancellationToken cancellationToken)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        return await manager.RequestAsync(profileId, request, cancellationToken) is { } outcome ? Results.Ok(outcome) : Results.NotFound();
    }

    private static async Task<IResult> GetProgressAsync(Guid id, IRequestManager manager, CancellationToken cancellationToken) =>
        await manager.GetProgressAsync(id, cancellationToken) is { } progress ? Results.Ok(progress) : Results.NotFound();

    private static async Task<IResult> DeleteRequestAsync(Guid id, IRequestManager manager)
    {
        await manager.DeleteRequestAsync(id);
        return Results.NoContent();
    }

    private static async Task<IResult> GetServersAsync(IRequestManager manager) =>
        Results.Ok(await manager.GetAllServersAsync());

    private static IResult GetProviders(IRequestManager manager) =>
        Results.Ok(manager.GetProviders());

    private static async Task<IResult> AddServerAsync([FromBody] SaveRequestServerDto dto, IRequestManager manager)
    {
        var created = await manager.AddServerAsync(dto);
        return Results.Ok(RequestServerVM.FromEntity(created));
    }

    private static async Task<IResult> GetProviderOptionsAsync([FromBody] ProviderOptionsRequestDto req, IRequestManager manager)
    {
        try
        {
            var options = await manager.GetProviderOptionsAsync(
                req.ProviderId,
                req.OptionType,
                req.Hostname,
                req.Port,
                req.UseSsl,
                req.UrlBase,
                req.ApiKey);
            return Results.Ok(options);
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { ex.Message });
        }
    }

    private static async Task<IResult> UpdateServerAsync(Guid id, [FromBody] SaveRequestServerDto dto, IRequestManager manager)
    {
        await manager.UpdateServerAsync(id, dto);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteServerAsync(Guid id, IRequestManager manager)
    {
        await manager.DeleteServerAsync(id);
        return Results.NoContent();
    }
}
