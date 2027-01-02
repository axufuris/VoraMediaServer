using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Vora.Api.Extensions;
using Vora.Api.Middleware;
using Vora.Application.Downloads;
using Vora.Plugins;

namespace Vora.Api.Endpoints;

public static class OfflineEndpoints
{
    public const string ProfileRequired = "profile_required";

    public static IEndpointRouteBuilder MapOfflineEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/downloads").WithTags("Downloads").RequireAuthorization();
        group.MapPost("/check", CheckAsync).AddEndpointFilter(NeedsProfileAsync).OpenOutsideHours().WithName("CheckDownloads").Produces<OfflineCheckVM>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/prepare", PrepareAsync).AddEndpointFilter(NeedsProfileAsync).WithName("PrepareDownloads").Produces<OfflinePreparedVM>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status403Forbidden);
        group.MapPost("/progress", SaveProgressAsync).AddEndpointFilter(NeedsProfileAsync).OpenOutsideHours().WithName("SaveOfflineProgress").Produces<OfflineProgressVM>().ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapGet("/file/{token}", GetFileAsync).WithName("GetDownloadFile").AllowAnonymous().Produces(StatusCodes.Status200OK).Produces(StatusCodes.Status404NotFound);
        return routes;
    }

    private static async ValueTask<object?> NeedsProfileAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.User.IsAccountWithoutProfile()
            ? Results.Problem("Choose a profile first. Downloads belong to a profile.", statusCode: StatusCodes.Status403Forbidden, title: "No profile chosen", extensions: new Dictionary<string, object?> { ["code"] = ProfileRequired })
            : await next(context);

    private static async Task<IResult> CheckAsync([FromBody] OfflineCheckRequest body, ClaimsPrincipal user, HttpRequest http, IOfflineManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Forbid();
        if (body.Items.Count > OfflineManager.MostToCheck) return TooMany(OfflineManager.MostToCheck);
        return Results.Ok(await manager.CheckAsync(Viewer(user, profileId, http), user.CanSaveOffline(), body, ct));
    }

    private static async Task<IResult> PrepareAsync([FromBody] OfflinePrepareRequest body, ClaimsPrincipal user, HttpRequest http, IOfflineManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId || !user.CanSaveOffline()) return Results.Forbid();
        if (body.Items.Count > OfflineManager.MostToPrepare) return TooMany(OfflineManager.MostToPrepare);
        return Results.Ok(await manager.PrepareAsync(Viewer(user, profileId, http), body, ct));
    }

    private static async Task<IResult> SaveProgressAsync([FromBody] OfflineProgressRequest body, ClaimsPrincipal user, HttpRequest http, IOfflineProgressManager manager, CancellationToken ct)
    {
        if (user.GetProfileId() is not { } profileId || user.GetAccountId() is not { } accountId) return Results.Forbid();
        if (body.Entries.Count > OfflineProgressManager.MostEntries) return TooMany(OfflineProgressManager.MostEntries);
        var reporter = new OfflineReporter(accountId, profileId, http.ReadDeviceId(), user.GetMediaAccessFilter(), user.GetMusicAccessFilter());
        return Results.Ok(await manager.SaveAsync(reporter, body, ct));
    }

    private static async Task<IResult> GetFileAsync(string token, HttpResponse response, IOfflineManager manager, CancellationToken ct)
    {
        if (await manager.OpenFileAsync(token, ct) is not { } file) return Results.NotFound();

        var path = LinkedFiles.FinalPath(file.Path);
        var facts = new FileInfo(path);
        response.Headers.CacheControl = "private, no-store";
        var sent = Results.File(path, file.ContentType, entityTag: new EntityTagHeaderValue($"\"{OfflineVersions.Hash($"{file.Identity ?? facts.LastWriteTimeUtc.Ticks.ToString()}|{facts.Length}")}\""), enableRangeProcessing: true);
        return file.Copy is { } copy ? new CollectedFileResult(sent, copy) : sent;
    }

    private static OfflineViewer Viewer(ClaimsPrincipal user, Guid profileId, HttpRequest http) =>
        new(profileId, http.ReadDeviceId(), user.GetMediaAccessFilter(), user.IsAdmin(), user.BestOfflineQuality());

    private static IResult TooMany(int most) =>
        Results.Problem($"Send at most {most} at a time.", statusCode: StatusCodes.Status400BadRequest, title: "Too many at once");
}
