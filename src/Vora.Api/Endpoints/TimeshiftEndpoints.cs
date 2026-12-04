using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Iptv;
using Vora.Application.Iptv.ViewModels;
using Vora.Application.Streaming;

namespace Vora.Api.Endpoints;

public class StartTimeshiftRequestDto
{
    public Guid ChannelId { get; set; }
    public List<string>? VideoCodecs { get; set; }
    public int? MaxH264Level { get; set; }
    public List<string>? H264Profiles { get; set; }

    public int? MaxHeight { get; set; }
}

public static class TimeshiftEndpoints
{
    public static RouteGroupBuilder MapTimeshiftEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iptv/timeshift").WithTags("Timeshift").RequireAuthorization().RequireFeature(FeatureGate.LiveTv);

        group.MapPost("/start", StartAsync)
            .Produces<TimeshiftStartVM>(StatusCodes.Status200OK);
        group.MapPost("/stop", StopAsync);
        group.MapPost("/ping", PingAsync);

        return group;
    }

    private static async Task<IResult> StartAsync(
        [FromBody] StartTimeshiftRequestDto request,
        ClaimsPrincipal user,
        IIptvManager manager,
        HttpContext context)
    {
        var accountId = user.GetAccountId();
        var profileId = user.GetProfileId();

        if (accountId == null || profileId == null)
        {
            return Results.Unauthorized();
        }

        if (!user.CanTimeshiftIptv())
        {
            return Results.Forbid();
        }

        var limits = HlsSegmentFormat.LiveLimits(new LiveVideoLimits(request.VideoCodecs, request.MaxH264Level, request.H264Profiles, request.MaxHeight), context.Request.ReadDeviceIdentity().DeviceType);
        string? url;
        try
        {
            url = await manager.StartTimeshiftSessionAsync(request.ChannelId, accountId.Value, profileId.Value, limits, context.Request.ReadDeviceId());
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Forbid();
        }
        catch (EncodeLimitReachedException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        if (url == null)
        {
            return Results.StatusCode(StatusCodes.Status409Conflict);
        }
        return Results.Ok(new TimeshiftStartVM { Url = url });
    }

    private static async Task<IResult> StopAsync(ClaimsPrincipal user, IIptvManager manager, HttpContext context)
    {
        var profileId = user.GetProfileId();
        if (profileId != null)
        {
            await manager.StopTimeshiftSessionAsync(profileId.Value, context.Request.ReadDeviceId());
        }
        return Results.Ok();
    }

    private static IResult PingAsync(ClaimsPrincipal user, IIptvManager manager, HttpContext context)
    {
        var profileId = user.GetProfileId();
        if (profileId != null)
        {
            manager.PingTimeshiftSession(profileId.Value, context.Request.ReadDeviceId());
        }
        return Results.Ok();
    }
}
