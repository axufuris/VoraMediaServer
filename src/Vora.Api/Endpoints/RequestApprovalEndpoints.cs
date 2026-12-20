using Microsoft.AspNetCore.Mvc;
using Vora.Application.Requests.Approval;

namespace Vora.Api.Endpoints;

public static class RequestApprovalEndpoints
{
    public static IEndpointRouteBuilder MapRequestApprovalEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/requests/approval").WithTags("Request Approval (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/", GetSettingsAsync)
            .WithName("GetRequestApprovalSettings")
            .Produces<RequestApprovalSettingsVM>(StatusCodes.Status200OK);
        group.MapGet("/accounts/{userId:guid}", GetAccountAsync)
            .WithName("GetAccountRequestApproval")
            .Produces<AccountRequestApprovalVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPost("/check", CheckAsync)
            .WithName("CheckRequestApproval")
            .Produces<RequestDecisionVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPut("/", SaveSettingsAsync)
            .WithName("UpdateRequestApprovalSettings")
            .Produces<RequestApprovalSettingsVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);
        group.MapPut("/accounts/{userId:guid}", SaveAccountAsync)
            .WithName("UpdateAccountRequestApproval")
            .Produces<AccountRequestApprovalVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<IResult> GetSettingsAsync(IRequestApprovalManager manager) =>
        Results.Ok(await manager.GetSettingsAsync());

    private static async Task<IResult> GetAccountAsync(Guid userId, IRequestApprovalManager manager) =>
        await manager.GetAccountAsync(userId) is { } account ? Results.Ok(account) : Results.NotFound();

    private static async Task<IResult> CheckAsync([FromBody] CheckRequestApprovalRequest request, IRequestApprovalManager manager, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ExternalId)) return Results.BadRequest(new { Message = "Pick a title to check." });

        var decision = await manager.CheckAsync(request, cancellationToken);
        return decision is null ? Results.NotFound() : Results.Ok(decision);
    }

    private static async Task<IResult> SaveSettingsAsync([FromBody] SaveRequestApprovalSettingsRequest request, IRequestApprovalManager manager)
    {
        try
        {
            return Results.Ok(await manager.SaveSettingsAsync(request));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { Message = ex.Message });
        }
    }

    private static async Task<IResult> SaveAccountAsync(Guid userId, [FromBody] SaveAccountRequestApprovalRequest request, IRequestApprovalManager manager) =>
        await manager.SaveAccountAsync(userId, request) is { } account ? Results.Ok(account) : Results.NotFound();
}
