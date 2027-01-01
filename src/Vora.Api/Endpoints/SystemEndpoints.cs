using Vora.Api.Extensions;
using Vora.Api.Middleware;
using Vora.Application.Settings;
using Vora.Application.Settings.ViewModels;
using Vora.Application.Updates;
using Vora.Application.Updates.ViewModels;

namespace Vora.Api.Endpoints;

public static class SystemEndpoints
{
    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/system").WithTags("System");

        group.MapGet("/version", GetVersion)
            .RequireAuthorization()
            .WithName("GetServerVersion")
            .OpenOutsideHours()
            .Produces<ServerVersionVM>(StatusCodes.Status200OK);

        var update = group.MapGroup("/update").RequireAuthorization("AdminOnly");

        update.MapGet("/", GetUpdateAsync)
            .WithName("GetServerUpdate")
            .Produces<ServerUpdateStatusVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        update.MapPost("/check", CheckUpdateAsync)
            .RequireRateLimiting(VoraRateLimitPolicies.UpdateActions)
            .WithName("CheckServerUpdate")
            .Produces<ServerUpdateStatusVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        update.MapPost("/apply", ApplyUpdateAsync)
            .RequireRateLimiting(VoraRateLimitPolicies.UpdateActions)
            .WithName("ApplyServerUpdate")
            .Produces<ServerUpdateApplyVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        update.MapPut("/automatic", SaveAutomaticUpdateAsync)
            .WithName("SaveAutomaticServerUpdate")
            .Produces<ServerUpdateStatusVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    private static IResult GetVersion(ServerInstall install)
    {
        var version = ServerVersion.Read(typeof(SystemEndpoints).Assembly);
        version.WindowsInstall = install.WindowsInstall;
        return Results.Ok(version);
    }

    private static async Task<IResult> GetUpdateAsync(IServerUpdateManager manager) =>
        manager.CanUpdate ? Results.Ok(await manager.GetStatusAsync()) : Results.NotFound();

    private static async Task<IResult> CheckUpdateAsync(IServerUpdateManager manager, CancellationToken cancellationToken) =>
        manager.CanUpdate ? Results.Ok(await manager.CheckAsync(cancellationToken)) : Results.NotFound();

    private static async Task<IResult> ApplyUpdateAsync(ApplyServerUpdateRequest request, IServerUpdateManager manager, CancellationToken cancellationToken) =>
        manager.CanUpdate ? Results.Ok(await manager.ApplyAsync(request, cancellationToken)) : Results.NotFound();

    private static async Task<IResult> SaveAutomaticUpdateAsync(AutomaticUpdateSettingsRequest request, IServerUpdateManager manager)
    {
        if (!manager.CanUpdate) return Results.NotFound();
        var status = await manager.SaveAutomaticAsync(request);
        return status is null
            ? Results.Problem(detail: "The window needs a start and an end time as HH:mm, and they cannot be the same.", statusCode: StatusCodes.Status400BadRequest)
            : Results.Ok(status);
    }
}
