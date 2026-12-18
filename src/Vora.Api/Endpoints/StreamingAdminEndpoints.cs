using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Vora.Api.Hubs;
using Vora.Application.Admin;
using Vora.Application.Analysis;
using Vora.Application.Maintenance;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Streaming.ViewModels;

namespace Vora.Api.Endpoints;

public record StreamCommandRequest(string Command, string? Message);

public static class StreamingAdminEndpoints
{
    public static RouteGroupBuilder MapStreamingAdminEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/streaming/admin").WithTags("Streaming (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/now-playing", GetNowPlayingAsync)
            .Produces<IEnumerable<NowPlayingSessionDto>>(StatusCodes.Status200OK);
        group.MapGet("/history", GetHistoryAsync)
            .Produces(StatusCodes.Status200OK)
            .Produces<StreamHistoryPageVM>(StatusCodes.Status200OK);
        group.MapGet("/system-stats", GetSystemStatsAsync)
            .Produces<SystemStatsVM>(StatusCodes.Status200OK);
        group.MapPost("/sessions/{sessionId:guid}/command", SendSessionCommandAsync);

        return group;
    }

    private static async Task<IResult> GetNowPlayingAsync(IStreamManager streamManager)
    {
        var sessions = await streamManager.GetNowPlayingSessionsAsync();
        return Results.Ok(sessions);
    }

    private static async Task<IResult> GetHistoryAsync(
        [FromQuery] int page,
        [FromQuery] int pageSize,
        [FromQuery] string? search,
        [FromQuery] Guid? profileId,
        [FromQuery] string? libraryIds,
        [FromQuery] string? streams,
        IStreamManager streamManager)
    {
        var libraries = SplitCsv(libraryIds).Select(id => Guid.TryParse(id, out var guid) ? guid : Guid.Empty).Where(id => id != Guid.Empty).ToList();
        var deliveries = SplitCsv(streams).Select(s => Enum.TryParse<HistoryDelivery>(s, ignoreCase: true, out var delivery) ? delivery : (HistoryDelivery?)null).OfType<HistoryDelivery>().ToList();
        var result = await streamManager.GetGroupedHistoryAsync(page, pageSize, search ?? string.Empty, profileId, libraries, deliveries);
        return Results.Ok(new StreamHistoryPageVM { Data = result.Data, Total = result.Total });
    }

    private static string[] SplitCsv(string? csv) =>
        string.IsNullOrWhiteSpace(csv) ? [] : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<IResult> GetSystemStatsAsync(IStreamManager streamManager, ISystemMetricRepository metricRepo, IAppStorageUsage storageUsage, IDatabaseMemoryReader databaseMemory, CancellationToken cancellationToken)
    {
        var stats = await streamManager.GetSystemStatsAsync(metricRepo, storageUsage, databaseMemory, cancellationToken);
        return Results.Ok(stats);
    }

    private static async Task<IResult> SendSessionCommandAsync(
        Guid sessionId,
        IHubContext<VoraHub> hub,
        IStreamRepository streamRepository,
        [FromBody] StreamCommandRequest req)
    {
        var session = await streamRepository.GetSessionAsync(sessionId);
        if (session == null)
        {
            return Results.NotFound(new { Message = "Stream session not found." });
        }

        var payload = new
        {
            SessionId = sessionId.ToString(),
            req.Command,
            req.Message
        };

        var target = session.UserProfileId.HasValue
            ? hub.Clients.Group(VoraHub.ProfileGroupName(session.UserProfileId.Value))
            : hub.Clients.Group(VoraHub.UserGroupName(session.UserId));

        await target.SendAsync("StreamCommandReceived", payload);
        return Results.Ok();
    }
}
