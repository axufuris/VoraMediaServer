using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Media.ViewModels;
using Vora.Application.Podcasts;
using Vora.Application.Podcasts.ViewModels;
using Vora.Application.Settings;
using Vora.Application.SmartLists.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Media;

public class ContinueListeningManagerTests
{
    private readonly IMusicResumeManager _music = Substitute.For<IMusicResumeManager>();
    private readonly IPodcastManager _podcasts = Substitute.For<IPodcastManager>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ServerSetting _serverSettings = new() { EnablePodcasts = true };
    private readonly List<MusicResumeItemVM> _songs = new();
    private readonly List<PodcastFeedEpisodeVM> _episodes = new();
    private readonly ContinueListeningManager _manager;

    private readonly Guid _profileId = Guid.NewGuid();
    private readonly DateTime _now = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);

    public ContinueListeningManagerTests()
    {
        _manager = new ContinueListeningManager(_music, _podcasts, Substitute.For<Vora.Application.Books.IBookRepository>(), _settings);
        _settings.GetSettingsAsync().Returns(_ => _serverSettings);
        _music.GetItemsAsync(_profileId, Arg.Any<PlaylistAccessFilter>(), Arg.Any<int>()).Returns(call => _songs.Take(call.ArgAt<int>(2)).ToList());
        _podcasts.GetUnfinishedEpisodesAsync(_profileId, Arg.Any<int>()).Returns(call => _episodes.Take(call.ArgAt<int>(1)).ToList());
    }

    private MusicResumeItemVM Queue(string title, int minutesAgo)
    {
        var item = new MusicResumeItemVM
        {
            Kind = RecentlyPlayedKind.Playlist,
            Id = Guid.NewGuid(),
            Title = title,
            Subtitle = "Airbag",
            ArtworkUrl = "/cover.jpg",
            PlayedAt = _now.AddMinutes(-minutesAgo),
            Source = MusicPlaySource.Playlist
        };
        _songs.Add(item);
        return item;
    }

    private PodcastFeedEpisodeVM Episode(string title, int minutesAgo, string? artwork = null)
    {
        var episode = new PodcastFeedEpisodeVM
        {
            Id = Guid.NewGuid(),
            ShowId = Guid.NewGuid(),
            ShowTitle = "Hard Fork",
            ShowArtworkUrl = "http://cdn.example/show.jpg",
            ArtworkUrl = artwork,
            Title = title,
            AudioUrl = "https://cdn.example/1.mp3",
            DurationSeconds = 3600,
            PositionSeconds = 640,
            LastListenedAt = _now.AddMinutes(-minutesAgo)
        };
        _episodes.Add(episode);
        return episode;
    }

    [Fact]
    public async Task Songs_and_episodes_share_one_row_newest_first()
    {
        Queue("Road trip", 10);
        Episode("Episode 1", 5);
        Queue("Older", 20);

        var entries = await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 10);

        entries.Select(e => e.Title).Should().Equal("Episode 1", "Road trip", "Older");
    }

    [Fact]
    public async Task A_queue_is_a_music_resume_entry_carrying_its_point()
    {
        var item = Queue("Road trip", 10);

        var entry = (await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 10)).Single();

        entry.Kind.Should().Be(SmartListEntryKind.MusicResume);
        entry.Id.Should().Be(item.Id);
        entry.Subtitle.Should().Be("Airbag");
        entry.ImageUrl.Should().Be("/cover.jpg");
        entry.MusicResume.Should().BeSameAs(item);
        entry.PodcastEpisode.Should().BeNull();
    }

    [Fact]
    public async Task An_episode_is_a_podcast_episode_entry_with_its_show_under_it_so_every_app_plays_the_episode()
    {
        var episode = Episode("Episode 1", 5);

        var entry = (await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 10)).Single();

        entry.Kind.Should().Be(SmartListEntryKind.PodcastEpisode);
        entry.Id.Should().Be(episode.Id);
        entry.Title.Should().Be("Episode 1");
        entry.Subtitle.Should().Be("Hard Fork");
        entry.ImageUrl.Should().Be("http://cdn.example/show.jpg");
        entry.PodcastEpisode.Should().BeSameAs(episode);
        entry.MusicResume.Should().BeNull();
    }

    [Fact]
    public async Task An_episode_with_its_own_art_shows_it_rather_than_the_shows()
    {
        Episode("Episode 1", 5, "http://cdn.example/episode.jpg");

        var entry = (await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 10)).Single();

        entry.ImageUrl.Should().Be("http://cdn.example/episode.jpg");
    }

    [Fact]
    public async Task Songs_and_episodes_share_the_limit()
    {
        Episode("A", 1);
        Episode("B", 3);
        Queue("Road trip", 2);

        (await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 2)).Select(e => e.Title).Should().Equal("A", "Road trip");
    }

    [Fact]
    public async Task The_limit_is_kept_within_the_rows_bounds()
    {
        await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 500);

        await _music.Received(1).GetItemsAsync(_profileId, Arg.Any<PlaylistAccessFilter>(), MusicResumeManager.MaxLimit);
        await _podcasts.Received(1).GetUnfinishedEpisodesAsync(_profileId, MusicResumeManager.MaxLimit);
    }

    [Fact]
    public async Task The_music_pages_row_leaves_episodes_to_the_podcasts_page()
    {
        Episode("A", 1);
        Queue("Road trip", 2);
        Queue("Older", 3);

        (await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 2, includePodcasts: false)).Select(e => e.Title).Should().Equal("Road trip", "Older");
        await _podcasts.DidNotReceive().GetUnfinishedEpisodesAsync(Arg.Any<Guid>(), Arg.Any<int>());
    }

    [Fact]
    public async Task No_episodes_are_shown_while_podcasts_are_turned_off()
    {
        _serverSettings.EnablePodcasts = false;
        Episode("A", 1);
        Queue("Road trip", 2);

        (await _manager.GetEntriesAsync(_profileId, PlaylistAccessFilter.Unrestricted, 10)).Select(e => e.Title).Should().Equal("Road trip");
        await _podcasts.DidNotReceive().GetUnfinishedEpisodesAsync(Arg.Any<Guid>(), Arg.Any<int>());
    }
}
