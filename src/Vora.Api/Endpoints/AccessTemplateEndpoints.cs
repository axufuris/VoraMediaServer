using Microsoft.AspNetCore.Mvc;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Users;

namespace Vora.Api.Endpoints;

public static class AccessTemplateEndpoints
{
    public static IEndpointRouteBuilder MapAccessTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/access-templates").WithTags("Access Templates (Admin)").RequireAuthorization("AdminOnly");

        group.MapGet("/", ListAsync)
            .WithName("ListAccessTemplates")
            .Produces<List<AccessTemplateVM>>(StatusCodes.Status200OK);

        group.MapPost("/", CreateAsync)
            .WithName("CreateAccessTemplate")
            .Produces<AccessTemplateVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateAccessTemplate")
            .Produces<AccessTemplateVM>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteAccessTemplate")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/apply", ApplyAsync)
            .WithName("ApplyAccessTemplate")
            .Produces<ApplyAccessTemplateResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<IResult> ListAsync(IAccessTemplateManager manager) =>
        Results.Ok(await manager.GetAllAsync());

    private static async Task<IResult> CreateAsync([FromBody] SaveAccessTemplateRequest request, IAccessTemplateManager manager) =>
        SaveResult(await manager.CreateAsync(request));

    private static async Task<IResult> UpdateAsync(Guid id, [FromBody] SaveAccessTemplateRequest request, IAccessTemplateManager manager) =>
        SaveResult(await manager.UpdateAsync(id, request));

    private static async Task<IResult> DeleteAsync(Guid id, IAccessTemplateManager manager) =>
        await manager.DeleteAsync(id) ? Results.NoContent() : NotFound();

    private static async Task<IResult> ApplyAsync(Guid id, [FromBody] ApplyAccessTemplateRequest request, IAccessTemplateManager manager)
    {
        var result = await manager.ApplyAsync(id, request.UserIds ?? new List<Guid>());
        return result.Counts is { } counts ? Results.Ok(counts) : NotFound();
    }

    private static IResult SaveResult(AccessTemplateResult result) => result switch
    {
        { Outcome: AccessTemplateOutcome.Done, Template: { } template } => Results.Ok(template),
        { Outcome: AccessTemplateOutcome.NotFound } => NotFound(),
        { Outcome: AccessTemplateOutcome.NameInUse } => Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Name in use", detail: "Another template already has that name."),
        { Outcome: AccessTemplateOutcome.NameRequired } => Invalid("Give the template a name."),
        { Outcome: AccessTemplateOutcome.NameTooLong } => Invalid($"The name can be at most {AccessTemplateLimits.NameLength} characters."),
        { Outcome: AccessTemplateOutcome.DescriptionTooLong } => Invalid($"The description can be at most {AccessTemplateLimits.DescriptionLength} characters."),
        { Outcome: AccessTemplateOutcome.NegativeQuota } => Invalid("The DVR storage limit can't be below zero."),
        _ => NotFound()
    };

    private static IResult Invalid(string detail) =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Template not saved", detail: detail);

    private static IResult NotFound() =>
        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Template not found");
}
