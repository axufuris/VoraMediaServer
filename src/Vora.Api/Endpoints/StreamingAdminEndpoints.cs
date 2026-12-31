using Microsoft.AspNetCore.Mvc;
using Vora.Application.Admin;
using Vora.Application.Analysis;
using Vora.Application.Maintenance;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Streaming.Requests;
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
        group.MapPost("/history/remove", RemoveHistoryAsync)
            .WithName("RemoveWatchHistory")
            .Produces<RemovedHistoryVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapGet("/system-stats", GetSystemStatsAsync)
            .Produces<SystemStatsVM>(StatusCodes.Status200OK);
        group.MapPost("/sessions/{sessionId:guid}/command", SendSessionCommandAsync)
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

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

    private static async Task<IResult> RemoveHistoryAsync([FromBody] RemoveHistoryRequest body, IStreamManager streamManager) =>
        body.IsValid
            ? Results.Ok(await streamManager.RemoveHistoryAsync(body.Ids))
            : Results.Problem($"Pick between 1 and {RemoveHistoryRequest.MaxEntries} entries.", statusCode: StatusCodes.Status400BadRequest);

    private static string[] SplitCsv(string? csv) =>
        string.IsNullOrWhiteSpace(csv) ? [] : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<IResult> GetSystemStatsAsync(IStreamManager streamManager, ISystemMetricRepository metricRepo, IAppStorageUsage storageUsage, IDatabaseMemoryReader databaseMemory, CancellationToken cancellationToken)
    {
        var stats = await streamManager.GetSystemStatsAsync(metricRepo, storageUsage, databaseMemory, cancellationToken);
        return Results.Ok(stats);
    }

    private static async Task<IResult> SendSessionCommandAsync(
        Guid sessionId,
        IStreamCommandManager commands,
        [FromBody] StreamCommandRequest req)
    {
        var sent = await commands.SendAsync(sessionId, req.Command, req.Message);
        return sent ? Results.Ok() : Results.NotFound(new { Message = "Stream session not found." });
    }
}
