using Vora.Application.Downloads;
using Microsoft.AspNetCore.SignalR;
using Vora.Application.Analysis;
using Vora.Application.Iptv.ViewModels;
using Vora.Application.LibraryMigration.ViewModels;
using Vora.Application.Logging.ViewModels;
using Vora.Application.Streaming;

namespace Vora.Api.Hubs;

public class SignalRClientNotifier(IHubContext<VoraHub> hubContext) : IClientNotifier
{
    public Task NotifyLogEntriesAsync(IReadOnlyList<LogEntryVM> entries) =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("LogEntryBatch", entries);

    public Task NotifyCollectionUpdatedAsync(Guid collectionId) =>
        hubContext.Clients.All.SendAsync("CollectionUpdated", collectionId);

    public Task NotifyLibraryUpdatedAsync(Guid libraryId) =>
        hubContext.Clients.All.SendAsync("LibraryUpdated", libraryId);

    public Task NotifyLibrariesChangedAsync() =>
        hubContext.Clients.All.SendAsync("LibrariesChanged");

    public Task NotifyVideoPeopleChangedAsync() =>
        hubContext.Clients.All.SendAsync("VideoPeopleChanged");

    public Task NotifyMediaItemUpdatedAsync(Guid mediaItemId) =>
        hubContext.Clients.All.SendAsync("MediaItemUpdated", mediaItemId);

    public Task NotifyUserMediaStateUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("UserMediaStateUpdated", profileId.ToString());

    public Task NotifyStreamCommandAsync(Guid accountId, Guid? profileId, StreamCommandMessage command) =>
        (profileId is { } profile
            ? hubContext.Clients.Group(VoraHub.ProfileGroupName(profile))
            : hubContext.Clients.Group(VoraHub.UserGroupName(accountId)))
        .SendAsync("StreamCommandReceived", command);

    public Task NotifyMediaAnalysisUpdatedAsync(Guid mediaItemId) =>
        hubContext.Clients.All.SendAsync("MediaAnalysisUpdated", mediaItemId);

    public Task NotifyVideoThumbnailsReadyAsync(Guid mediaItemId) =>
        hubContext.Clients.All.SendAsync("VideoThumbnailsReady", mediaItemId);

    public Task NotifySmartListsUpdatedAsync() =>
        hubContext.Clients.All.SendAsync("SmartListsUpdated");

    public Task NotifyTasksUpdatedAsync() =>
        hubContext.Clients.All.SendAsync("TasksUpdated");

    public Task NotifyUserAccessUpdatedAsync(Guid userId) =>
        hubContext.Clients.Group(VoraHub.UserGroupName(userId)).SendAsync("UserAccessUpdated", userId.ToString());

    public Task NotifyProfileAccessUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ProfileAccessUpdated", profileId.ToString());

    public Task NotifyDvrSessionsUpdatedAsync() =>
        hubContext.Clients.All.SendAsync("DvrSessionsUpdated");

    public Task NotifyPodcastEpisodesUpdatedAsync(Guid showId) =>
        hubContext.Clients.All.SendAsync("PodcastEpisodesUpdated", showId.ToString());

    public Task NotifyMusicArtistUpdatedAsync(Guid artistId) =>
        hubContext.Clients.All.SendAsync("MusicArtistUpdated", artistId.ToString());

    public Task NotifyMusicAlbumUpdatedAsync(Guid albumId) =>
        hubContext.Clients.All.SendAsync("MusicAlbumUpdated", albumId.ToString());

    public Task NotifyClientSettingsChangedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ClientSettingsChanged", profileId.ToString());

    public Task NotifyClientDefaultsChangedAsync() =>
        hubContext.Clients.All.SendAsync("ClientSettingsChanged");

    public Task NotifyMusicMixesUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("MusicMixesUpdated", profileId.ToString());

    public Task NotifyMusicHistoryUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("MusicHistoryUpdated", profileId.ToString());

    public Task NotifyReadingStateChangedAsync(Guid profileId, Guid bookId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ReadingStateChanged", bookId.ToString());

    public Task NotifyMusicResumeUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("MusicResumeUpdated", profileId.ToString());

    public Task NotifyDownloadReadyAsync(Guid profileId, OfflineKind kind, Guid id) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("DownloadReady", new { kind = kind.ToString(), id = id.ToString() });

    public Task NotifyFavoritesChangedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("FavoritesChanged", profileId.ToString());

    public Task NotifyRadioPrefsUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("RadioPrefsUpdated", profileId.ToString());

    public Task NotifyChannelFavoritesUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ChannelFavoritesUpdated", profileId.ToString());

    public Task NotifyProgramRemindersUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ProgramRemindersUpdated", profileId.ToString());

    public Task NotifyProgramReminderDueAsync(Guid profileId, ProgramReminderVM reminder) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ProgramReminderDue", reminder);

    public Task NotifyWatchlistUpdatedAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("WatchlistUpdated", profileId.ToString());

    public Task NotifyServerPlaybackUpdatedAsync() =>
        hubContext.Clients.All.SendAsync("ServerPlaybackUpdated");

    public Task NotifyAdminAlertAsync(string severity, string title, string message, string? contextJson) =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("AdminAlert", new { severity, title, message, contextJson, timestamp = DateTime.UtcNow });

    public Task NotifyAdminAlertUnreadChangedAsync() =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("AdminAlertUnreadChanged");

    public Task NotifyRequestQueueChangedAsync() =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("RequestQueueChanged");

    public Task NotifyAdminThemeChangedAsync(string themeId) =>
        hubContext.Clients.All.SendAsync("AdminThemeChanged", themeId);

    public Task NotifyClientTemplateConfigurationChangedAsync() =>
        hubContext.Clients.All.SendAsync("ClientTemplateConfigurationChanged");

    public Task NotifyClientTemplateChangedForProfileAsync(Guid profileId) =>
        hubContext.Clients.Group(VoraHub.ProfileGroupName(profileId)).SendAsync("ClientTemplateConfigurationChanged");

    public Task NotifyBackupCreatedAsync(string fileName) =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("BackupCreated", fileName);

    public Task NotifyServerUpdateChangedAsync() =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("ServerUpdateChanged");

    public Task NotifyBackupRestoredAsync(string fileName, IReadOnlyList<string> restoredSectionKeys) =>
        hubContext.Clients.Group(VoraHub.AdminGroupName).SendAsync("BackupRestored", new { fileName, sectionKeys = restoredSectionKeys });

    public Task NotifyLibraryMigrationUpdatedAsync(Guid accountId, LibraryMigrationJobVM job) =>
        hubContext.Clients.Group(VoraHub.UserGroupName(accountId)).SendAsync("LibraryMigrationUpdated", job);
}
