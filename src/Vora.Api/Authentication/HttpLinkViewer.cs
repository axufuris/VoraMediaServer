using System.Security.Claims;
using Vora.Api.Extensions;
using Vora.Application.Users.AccessHours;

namespace Vora.Api.Authentication;

public sealed class HttpLinkViewer(IHttpContextAccessor accessor, IProfileHours hours) : ILinkViewer
{
    // The player is told to stop first, with the reason; the links end a minute later for one that plays on.
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);
    private static readonly object LinkProfile = new();

    public Guid? ProfileId => accessor.HttpContext is { } context
        ? context.Items[LinkProfile] as Guid? ?? SignedInProfile(context.User)
        : null;

    // Hours don't hold for an API key, so the links it is given name no profile.
    private static Guid? SignedInProfile(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.GetApiKeyId() is null ? user.GetProfileId() : null;

    public bool Admits(Guid profileId)
    {
        if (hours.ClosedLongerThan(profileId, Grace)) return false;
        if (accessor.HttpContext is not { } context || context.Items[LinkProfile] is Guid) return true;

        // Links made while answering this one, such as a playlist's pieces, are for the same profile.
        context.Items[LinkProfile] = profileId;
        if (hours.StatusOf(profileId) != null) EndWithTheHours(context, profileId);
        return true;
    }

    // Radio, a whole film or a whole audiobook can be one answer that lasts for hours.
    private void EndWithTheHours(HttpContext context, Guid profileId)
    {
        var timer = new Timer(_ =>
        {
            if (hours.ClosedLongerThan(profileId, Grace)) context.Abort();
        }, null, CheckEvery, CheckEvery);
        context.Response.RegisterForDisposeAsync(timer);
    }
}
