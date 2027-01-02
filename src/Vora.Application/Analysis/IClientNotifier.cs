using Vora.Application.Downloads;
using Vora.Application.Iptv.ViewModels;
using Vora.Application.LibraryMigration.ViewModels;
using Vora.Application.Logging.ViewModels;
using Vora.Application.Streaming;

namespace Vora.Application.Analysis;

public interface IClientNotifier
{
    Task NotifyLogEntriesAsync(IReadOnlyList<LogEntryVM> entries);
    Task NotifyCollectionUpdatedAsync(Guid collectionId);
    Task NotifyLibraryUpdatedAsync(Guid libraryId);
    Task NotifyLibrariesChangedAsync();
    Task NotifyMediaItemUpdatedAsync(Guid mediaItemId);
    Task NotifyVideoPeopleChangedAsync();
    Task NotifyUserMediaStateUpdatedAsync(Guid profileId);
    Task NotifyStreamCommandAsync(Guid accountId, Guid? profileId, StreamCommandMessage command);
    Task NotifySmartListsUpdatedAsync();
    Task NotifyMediaAnalysisUpdatedAsync(Guid mediaItemId);
    Task NotifyVideoThumbnailsReadyAsync(Guid mediaItemId);
    Task NotifyTasksUpdatedAsync();
    Task NotifyUserAccessUpdatedAsync(Guid userId);
    Task NotifyProfileAccessUpdatedAsync(Guid profileId);
    Task NotifyClientSettingsChangedAsync(Guid profileId);
    Task NotifyClientDefaultsChangedAsync();
    Task NotifyDvrSessionsUpdatedAsync();
    Task NotifyPodcastEpisodesUpdatedAsync(Guid showId);
    Task NotifyMusicArtistUpdatedAsync(Guid artistId);
    Task NotifyMusicAlbumUpdatedAsync(Guid albumId);
    Task NotifyMusicMixesUpdatedAsync(Guid profileId);
    Task NotifyMusicHistoryUpdatedAsync(Guid profileId);
    Task NotifyMusicResumeUpdatedAsync(Guid profileId);
    Task NotifyReadingStateChangedAsync(Guid profileId, Guid bookId);
    Task NotifyFavoritesChangedAsync(Guid profileId);
    Task NotifyDownloadReadyAsync(Guid profileId, OfflineKind kind, Guid id);
    Task NotifyRadioPrefsUpdatedAsync(Guid profileId);
    Task NotifyChannelFavoritesUpdatedAsync(Guid profileId);
    Task NotifyProgramRemindersUpdatedAsync(Guid profileId);
    Task NotifyProgramReminderDueAsync(Guid profileId, ProgramReminderVM reminder);
    Task NotifyWatchlistUpdatedAsync(Guid profileId);
    Task NotifyServerPlaybackUpdatedAsync();
    Task NotifyAdminAlertAsync(string severity, string title, string message, string? contextJson);
    Task NotifyAdminAlertUnreadChangedAsync();
    Task NotifyRequestQueueChangedAsync();
    Task NotifyAdminThemeChangedAsync(string themeId);
    Task NotifyClientTemplateConfigurationChangedAsync();
    Task NotifyClientTemplateChangedForProfileAsync(Guid profileId);
    Task NotifyBackupCreatedAsync(string fileName);
    Task NotifyServerUpdateChangedAsync();
    Task NotifyBackupRestoredAsync(string fileName, IReadOnlyList<string> restoredSectionKeys);
    Task NotifyLibraryMigrationUpdatedAsync(Guid accountId, LibraryMigrationJobVM job);
}
