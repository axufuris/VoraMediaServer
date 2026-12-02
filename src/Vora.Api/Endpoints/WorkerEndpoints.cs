using Vora.Application.Workers;
using Vora.Application.Workers.ViewModels;

namespace Vora.Api.Endpoints;

public static class WorkerEndpoints
{
    public static RouteGroupBuilder MapWorkerEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/admin/workers").WithTags("Workers").RequireAuthorization("AdminOnly");

        group.MapGet("/", ListWorkers)
            .WithName("ListTranscodeWorkers")
            .Produces<List<WorkerVM>>(StatusCodes.Status200OK);

        return group;
    }

    private static IResult ListWorkers(IWorkerRegistry registry) => Results.Ok(registry.List());
}
