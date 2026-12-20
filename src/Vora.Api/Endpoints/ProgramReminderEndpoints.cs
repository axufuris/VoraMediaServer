using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Vora.Api.Extensions;
using Vora.Application.Iptv;
using Vora.Application.Iptv.ViewModels;

namespace Vora.Api.Endpoints;

public class AddProgramReminderDto
{
    public Guid ChannelId { get; set; }
    public required string ProgramId { get; set; }
}

public static class ProgramReminderEndpoints
{
    public static RouteGroupBuilder MapProgramReminderEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iptv/reminders").WithTags("IPTV (Client)").RequireAuthorization().RequireFeature(FeatureGate.LiveTv);

        group.MapGet("", ListAsync)
            .WithName("ListProgramReminders")
            .Produces<List<ProgramReminderVM>>(StatusCodes.Status200OK);
        group.MapPost("", AddAsync)
            .WithName("AddProgramReminder")
            .Produces<ProgramReminderVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapDelete("/{reminderId:guid}", RemoveAsync)
            .WithName("RemoveProgramReminder")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, IProgramReminderManager reminders)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        return Results.Ok(await reminders.ListAsync(profileId));
    }

    private static async Task<IResult> AddAsync([FromBody] AddProgramReminderDto request, ClaimsPrincipal user, IProgramReminderManager reminders)
    {
        if (user.GetAccountId() is not { } accountId || user.GetProfileId() is not { } profileId) return Results.Unauthorized();

        var result = await reminders.AddAsync(accountId, profileId, request.ChannelId, request.ProgramId);
        return result switch
        {
            { Outcome: AddReminderOutcome.Added, Reminder: { } reminder } => Results.Ok(reminder),
            { Outcome: AddReminderOutcome.AlreadyStarted } => Results.Problem(title: "This programme has already started.", statusCode: StatusCodes.Status409Conflict),
            _ => Results.Problem(title: "This programme is not in the guide.", statusCode: StatusCodes.Status404NotFound)
        };
    }

    private static async Task<IResult> RemoveAsync(Guid reminderId, ClaimsPrincipal user, IProgramReminderManager reminders)
    {
        if (user.GetProfileId() is not { } profileId) return Results.Unauthorized();
        return await reminders.RemoveAsync(profileId, reminderId)
            ? Results.NoContent()
            : Results.Problem(title: "Reminder not found.", statusCode: StatusCodes.Status404NotFound);
    }
}
