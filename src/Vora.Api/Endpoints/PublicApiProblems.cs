using Microsoft.AspNetCore.Http;
using Vora.Application.Integrations;

namespace Vora.Api.Endpoints;

public static class PublicApiProblems
{
    public const string ErrorField = "error";
    public const string UnreadableRequest = "The request couldn't be read. Send JSON in the shape the API description gives, with values of the types it names.";

    public static void AddError(ProblemDetailsContext context)
    {
        if (!context.HttpContext.Request.Path.StartsWithSegments(PublicApi.BasePath)) return;

        var problem = context.ProblemDetails;
        if (problem.Extensions.ContainsKey(ErrorField)) return;

        problem.Extensions[ErrorField] = problem.Detail
            ?? (problem.Status == StatusCodes.Status400BadRequest ? UnreadableRequest : problem.Title)
            ?? "The request failed.";
    }
}
