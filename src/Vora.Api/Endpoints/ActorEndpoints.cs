using System.Security.Claims;
using Vora.Api.Extensions;
using Vora.Application.Actors;
using Vora.Application.Actors.ViewModels;

namespace Vora.Api.Endpoints;

public static class ActorEndpoints
{
    public static RouteGroupBuilder MapActorEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/actors").WithTags("Actors").RequireAuthorization();

        group.MapGet("/{id:guid}", GetActorAsync)
            .Produces<ActorVM>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> GetActorAsync(Guid id, ClaimsPrincipal user, IActorManager manager)
    {
        var actor = await manager.GetActorProfileAsync(id, user.GetMediaAccessFilter());
        return actor == null
            ? Results.NotFound(new { Message = "Actor not found." })
            : Results.Ok(actor);
    }
}
