using Microsoft.AspNetCore.Mvc;
using Vora.Application.Maintenance;
using Vora.Application.Tasks;

namespace Vora.Api.Endpoints;

public static class MaintenanceEndpoints
{
    public static RouteGroupBuilder MapMaintenanceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/admin/maintenance")
            .WithTags("Admin", "Maintenance")
            .RequireAuthorization("AdminOnly");

        group.MapGet("/unused-files", ScanUnusedFilesAsync)
            .WithName("ScanUnusedFiles")
            .Produces<UnusedFilesReportVM>(StatusCodes.Status200OK);
        group.MapPost("/unused-files/remove", RemoveUnusedFiles)
            .WithName("RemoveUnusedFiles")
            .Produces(StatusCodes.Status202Accepted);
        group.MapGet("/storage-usage", GetStorageUsageAsync)
            .WithName("GetStorageUsage")
            .Produces<AppStorageUsageVM>(StatusCodes.Status200OK);

        return group;
    }

    private static async Task<IResult> ScanUnusedFilesAsync(IUnusedFileManager manager, CancellationToken cancellationToken) =>
        Results.Ok(await manager.ScanAsync(cancellationToken));

    private static async Task<IResult> GetStorageUsageAsync([FromQuery] bool? refresh, IAppStorageUsage storageUsage, CancellationToken cancellationToken) =>
        Results.Ok(await storageUsage.GetAsync(refresh == true, cancellationToken));

    private static IResult RemoveUnusedFiles(ITaskQueueManager taskQueue)
    {
        taskQueue.QueueUnusedFileRemoval();
        return Results.Accepted();
    }
}
