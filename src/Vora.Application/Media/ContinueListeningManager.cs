using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Media.ViewModels;
using Vora.Application.Podcasts;
using Vora.Application.Podcasts.ViewModels;
using Vora.Application.Settings;
using Vora.Application.SmartLists.ViewModels;

namespace Vora.Application.Media;

public interface IContinueListeningManager
{
    Task<List<SmartListEntryVM>> GetEntriesAsync(Guid profileId, PlaylistAccessFilter access, int limit, bool includePodcasts = true);
}

public class ContinueListeningManager(
    IMusicResumeManager music,
    IPodcastManager podcasts,
    ISystemSettingsRepository settings) : IContinueListeningManager
{
    public async Task<List<SmartListEntryVM>> GetEntriesAsync(Guid profileId, PlaylistAccessFilter access, int limit, bool includePodcasts = true)
    {
        var take = Math.Clamp(limit, 1, MusicResumeManager.MaxLimit);
        var songs = (await music.GetItemsAsync(profileId, access, take)).Select(Song);
        var episodes = includePodcasts && (await settings.GetSettingsAsync()).EnablePodcasts
            ? (await podcasts.GetUnfinishedEpisodesAsync(profileId, take)).Select(Episode)
            : [];

        return songs.Concat(episodes)
            .OrderByDescending(e => e.PlayedAt)
            .Take(take)
            .Select(e => e.Entry)
            .ToList();
    }

    private static (SmartListEntryVM Entry, DateTime PlayedAt) Song(MusicResumeItemVM item) => (new SmartListEntryVM
    {
        Kind = SmartListEntryKind.MusicResume,
        Id = item.Id,
        Title = item.Title,
        Subtitle = item.Subtitle,
        ImageUrl = item.ArtworkUrl,
        MusicResume = item
    }, item.PlayedAt);

    private static (SmartListEntryVM Entry, DateTime PlayedAt) Episode(PodcastFeedEpisodeVM episode) => (new SmartListEntryVM
    {
        Kind = SmartListEntryKind.PodcastEpisode,
        Id = episode.Id,
        Title = episode.Title,
        Subtitle = episode.ShowTitle,
        ImageUrl = episode.ArtworkUrl ?? episode.ShowArtworkUrl,
        PodcastEpisode = episode
    }, episode.LastListenedAt ?? DateTime.MinValue);
}
