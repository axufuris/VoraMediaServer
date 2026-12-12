using Vora.Domain.Entities.Users;
using Vora.Plugins.Providers.LastFm;
using Vora.Plugins.Providers.ListenBrainz;

namespace Vora.Application.Media;

public static class ScrobbleAccounts
{
    public const int MaxTokenLength = 128;
    public const int MaxUserNameLength = 128;

    public static string? CredentialFor(UserProfile profile, string providerId) => providerId switch
    {
        LastFmListeningDataProvider.PluginId => profile.LastFmSessionKey,
        ListenBrainzListeningDataProvider.PluginId => profile.ListenBrainzToken,
        _ => null,
    };

    public static bool HasAny(UserProfile profile) =>
        !string.IsNullOrWhiteSpace(profile.LastFmSessionKey) || !string.IsNullOrWhiteSpace(profile.ListenBrainzToken);
}

public enum ListenBrainzLinkOutcome
{
    Linked = 0,
    Rejected = 1,
    Unreachable = 2,
    ServiceOff = 3,
    NoProfile = 4,
}

public sealed record ListenBrainzLinkResult(ListenBrainzLinkOutcome Outcome, string? UserName)
{
    public static ListenBrainzLinkResult Rejected { get; } = new(ListenBrainzLinkOutcome.Rejected, null);
    public static ListenBrainzLinkResult Unreachable { get; } = new(ListenBrainzLinkOutcome.Unreachable, null);
    public static ListenBrainzLinkResult ServiceOff { get; } = new(ListenBrainzLinkOutcome.ServiceOff, null);
    public static ListenBrainzLinkResult NoProfile { get; } = new(ListenBrainzLinkOutcome.NoProfile, null);
    public static ListenBrainzLinkResult Linked(string userName) => new(ListenBrainzLinkOutcome.Linked, userName);
}
