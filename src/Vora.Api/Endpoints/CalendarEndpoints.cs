using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Calendar;
using Vora.Application.Media;
using Vora.Plugins.Dtos;

namespace Vora.Api.Endpoints;

public static class CalendarEndpoints
{
    public static RouteGroupBuilder MapCalendarEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/calendar").WithTags("Calendar").RequireAuthorization().RequireFeature(FeatureGate.ReleaseCalendar);

        group.MapGet("/", GetCalendarEventsAsync)
            .WithName("ListCalendarEvents")
            .Produces<IEnumerable<CalendarEventDto>>(StatusCodes.Status200OK);

        return group;
    }

    private static async Task<IResult> GetCalendarEventsAsync(
        [FromQuery] DateTime startDate,
        [FromQuery] DateTime endDate,
        HttpRequest request,
        ClaimsPrincipal user,
        ICalendarManager calendarManager,
        ICalendarFollows follows,
        CancellationToken cancellationToken)
    {
        var events = await calendarManager.GetCalendarEventsAsync(
            startDate.AsUtc(),
            endDate.AsUtc(),
            user.HasAllLibraryAccess(),
            user.GetAllowedLibraryIds(),
            user.GetAllowedMovieRatings(),
            user.GetAllowedTvRatings(),
            user.BlockUnratedContent(),
            cancellationToken,
            showReading: request.ClientShows(ClientCapabilities.ReadingCalendar) && !user.GetMediaAccessFilter().LimitsAnyTitle());

        return Results.Ok(user.GetProfileId() is { } profileId
            ? await follows.MarkAsync(profileId, events.ToList(), user.GetMediaAccessFilter(), cancellationToken)
            : events);
    }
}
