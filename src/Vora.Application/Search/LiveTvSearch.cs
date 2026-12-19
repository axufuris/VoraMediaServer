using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Search.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Search;

public sealed record LiveTvSearchViewer(Guid? AccountId, Guid? ProfileId, string? DeviceId, bool IsAdmin);

public interface ILiveTvSearch
{
    Task<List<LiveTvSearchResultVM>> SearchAsync(string query, LiveTvSearchViewer viewer, CancellationToken cancellationToken = default);
}

public class LiveTvSearch(
    IIptvRepository iptvRepository,
    IIptvEpgService epgService,
    IUserManager userManager,
    ISystemSettingsRepository settingsRepository,
    TimeProvider timeProvider) : ILiveTvSearch
{
    public const int ResultLimit = 40;
    private static readonly TimeSpan GuideHorizon = TimeSpan.FromDays(30);

    private static readonly HashSet<IptvRecordingSessionStatus> UpcomingOrRecording =
        [IptvRecordingSessionStatus.Pending, IptvRecordingSessionStatus.Recording];

    public async Task<List<LiveTvSearchResultVM>> SearchAsync(string query, LiveTvSearchViewer viewer, CancellationToken cancellationToken = default)
    {
        if (viewer.AccountId is not { } accountId || string.IsNullOrWhiteSpace(query)) return [];

        if (!viewer.IsAdmin && !(await settingsRepository.GetSettingsAsync()).EnableLiveTv) return [];

        var user = await userManager.GetUserAccountAsync(accountId);
        if (user is null) return [];

        var profile = viewer.ProfileId is { } profileId ? user.Profiles.FirstOrDefault(p => p.Id == profileId) : null;
        var prefs = profile is not null && !string.IsNullOrWhiteSpace(viewer.DeviceId)
            ? GuideDevicePrefs.Parse(await userManager.GetProfileDeviceIptvPrefsAsync(profile.Id, viewer.DeviceId))
            : GuideDevicePrefs.None;
        cancellationToken.ThrowIfCancellationRequested();

        var playlists = (await iptvRepository.GetAllPlaylistsAsync())
            .Where(p => p.IsActive && IptvPlaylistAccess.Allows(user, profile, p.Id))
            .ToList();
        var shown = prefs.ShownPlaylists(playlists.Select(p => p.Id));

        var playlistOf = new Dictionary<Guid, IptvPlaylist>();
        var channels = new List<IptvChannel>();
        foreach (var playlist in playlists.Where(p => shown.Contains(p.Id)))
        {
            playlistOf[playlist.Id] = playlist;
            channels.AddRange((playlist.Channels ?? []).Where(c => IsWatchable(c, playlist) && !prefs.HiddenChannels.Contains(c.ExternalChannelId)));
        }

        var inGuideOrder = channels
            .InGuideOrder()
            .DistinctBy(c => c.ExternalChannelId, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (inGuideOrder.Count == 0) return [];

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var programs = epgService.GetProgramsForChannels(inGuideOrder.Select(c => c.ExternalChannelId).ToList(), now, now + GuideHorizon);
        var isAllowed = ProgramRule(profile);

        var hits = LiveTvSearchMatcher.Find(query, inGuideOrder, programs, isAllowed, now, ResultLimit);
        if (hits.Count == 0) return [];

        var scheduled = profile is null ? new HashSet<string>() : await ScheduledProgramIdsAsync(profile.Id);

        return hits.Select(hit =>
        {
            var program = hit.Program is { } p && !isAllowed(p) ? IptvEpgService.Restricted(p) : hit.Program;
            return new LiveTvSearchResultVM
            {
                Channel = IptvPlaylistView.ClientChannel(hit.Channel, playlistOf.GetValueOrDefault(hit.Channel.PlaylistId), epgService.GuideLogoFor),
                Program = program,
                IsLive = hit.IsLive,
                Match = hit.Match,
                RecordingScheduled = program is not null && scheduled.Contains(program.Id)
            };
        }).ToList();
    }

    private static bool IsWatchable(IptvChannel channel, IptvPlaylist playlist) =>
        channel.Kind == IptvChannelKind.Tv
        && !channel.IsHiddenByAdmin
        && channel.IsHealthy != false
        && (string.IsNullOrWhiteSpace(playlist.CountryFilter) || string.Equals(channel.CountryCode, playlist.CountryFilter, StringComparison.OrdinalIgnoreCase));

    private static Func<IptvProgramDto, bool> ProgramRule(UserProfileVM? profile)
    {
        if (profile is null || profile.HasAllLibraryAccess) return _ => true;

        var ratings = profile.AllowedTvRatings ?? [];
        return program => IptvEpgService.IsProgramAllowed(program, ratings, profile.BlockUnratedContent);
    }

    private async Task<HashSet<string>> ScheduledProgramIdsAsync(Guid profileId)
    {
        var sessions = await iptvRepository.GetSessionsForProfileAsync(profileId);
        return sessions
            .Where(s => UpcomingOrRecording.Contains(s.Status) && !string.IsNullOrWhiteSpace(s.ExternalProgramId))
            .Select(s => s.ExternalProgramId ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
    }
}
