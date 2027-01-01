using Microsoft.AspNetCore.Authorization;
using Vora.Api.Extensions;
using Vora.Application.Users.AccessHours;

namespace Vora.Api.Middleware;

public sealed class OpenOutsideHoursAttribute : Attribute;

public static class AccessHoursEndpoints
{
    // For what a profile still needs while its hours are over: to see who else can sign in, to switch, and to end
    // what it was playing or reading with its place kept.
    public static TBuilder OpenOutsideHours<TBuilder>(this TBuilder route) where TBuilder : IEndpointConventionBuilder => route.WithMetadata(new OpenOutsideHoursAttribute());
}

// 403, never 401: an app answers a 401 by renewing its sign-in and then signing out.
public class AccessHoursMiddleware(RequestDelegate next, IProfileHours hours)
{
    public const string Code = "outside_allowed_hours";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint() is not { } endpoint)
        {
            await next(context);
            return;
        }

        await hours.RefreshAsync();

        if (endpoint.Metadata.GetMetadata<IAuthorizeData>() != null
            && endpoint.Metadata.GetMetadata<IAllowAnonymous>() == null
            && endpoint.Metadata.GetMetadata<OpenOutsideHoursAttribute>() == null
            && context.User.GetApiKeyId() == null
            && context.User.GetProfileId() is { } profileId
            && hours.StatusOf(profileId) is { IsOpen: false } closed)
        {
            await Results.Problem(
                closed.Message,
                statusCode: StatusCodes.Status403Forbidden,
                title: HoursMessage.Title,
                extensions: new Dictionary<string, object?> { ["code"] = Code, ["message"] = closed.Message, ["opensAt"] = closed.OpensAt }).ExecuteAsync(context);
            return;
        }

        await next(context);
    }
}
