using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class RadioQueueTests
{
    private readonly IMusicRepository _music = Substitute.For<IMusicRepository>();
    private readonly IMusicRecommendationRepository _recommendations = Substitute.For<IMusicRecommendationRepository>();
    private readonly Guid _profileId = Guid.NewGuid();

    [Fact]
    public async Task Each_radio_song_carries_its_album_title_and_cover()
    {
        var oneMoreTime = new Track { Id = Guid.NewGuid(), Title = "One More Time", Artist = "Daft Punk", Album = new Album { Title = "Discovery", ArtworkUrl = "/api/artwork/custom/discovery.jpg" } };
        var noCover = new Track { Id = Guid.NewGuid(), Title = "Pjanoo", Artist = "Eric Prydz", Album = new Album { Title = "Pjanoo", Artist = new Artist { Name = "Eric Prydz", ArtworkUrl = "/api/artwork/custom/prydz.jpg" } } };
        _recommendations.GetTracksByGenreAsync("House", Arg.Any<MusicAccessFilter>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<int>()).Returns(new List<Track> { oneMoreTime, noCover });
        _recommendations.GetTopTracksByGenresAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<MusicAccessFilter>(), Arg.Any<Guid?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<int>()).Returns(new List<Track>());
        _recommendations.GetLikedTracksByGenreAsync(_profileId, Arg.Any<IEnumerable<string>>(), Arg.Any<MusicAccessFilter>(), Arg.Any<int>()).Returns(new List<Track>());

        var queue = await Manager().StartRadioAsync(_profileId, MusicAccessFilter.Unrestricted, new RadioSeed { Kind = StationSeedKind.Genre, Genre = "House" }, 10);

        queue.Tracks.Select(t => (t.Title, t.AlbumTitle, t.AlbumArtworkUrl)).Should().BeEquivalentTo(new[]
        {
            ("One More Time", "Discovery", "/api/artwork/custom/discovery.jpg"),
            ("Pjanoo", "Pjanoo", "/api/artwork/custom/prydz.jpg"),
        });
    }

    [Fact]
    public async Task The_song_a_radio_starts_from_carries_its_album_too()
    {
        var artistId = Guid.NewGuid();
        var album = new Album { Id = Guid.NewGuid(), Title = "Discovery", ArtistId = artistId, Genre = "House", ArtworkUrl = "/api/artwork/custom/discovery.jpg" };
        var seed = new Track { Id = Guid.NewGuid(), Title = "Digital Love", AlbumId = album.Id };
        _music.GetTrackByIdAsync(seed.Id, Arg.Any<MusicAccessFilter>()).Returns(seed);
        _music.GetAlbumByIdAsync(album.Id, Arg.Any<MusicAccessFilter>()).Returns(album);
        _recommendations.GetTopTracksByArtistAsync(artistId, Arg.Any<MusicAccessFilter>(), _profileId, Arg.Any<int>(), Arg.Any<int>()).Returns(new List<Track>());
        _recommendations.GetTopTracksByGenresAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<MusicAccessFilter>(), Arg.Any<Guid?>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<int>()).Returns(new List<Track>());
        _recommendations.GetLikedTracksByGenreAsync(_profileId, Arg.Any<IEnumerable<string>>(), Arg.Any<MusicAccessFilter>(), Arg.Any<int>()).Returns(new List<Track>());

        var queue = await Manager().StartRadioAsync(_profileId, MusicAccessFilter.Unrestricted, new RadioSeed { Kind = StationSeedKind.Track, TrackId = seed.Id }, 10);

        queue.Tracks.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Title = "Digital Love", AlbumTitle = "Discovery", AlbumArtworkUrl = "/api/artwork/custom/discovery.jpg" });
    }

    private MusicRecommendationManager Manager() => new(
        _recommendations,
        _music,
        Substitute.For<IUserRepository>(),
        Substitute.For<ISystemSettingsRepository>(),
        Substitute.For<IClientNotifier>(),
        MusicDataSourcesFixture.None(),
        Substitute.For<IArtistMusicBrainzIds>(),
        Substitute.For<IMusicBrainzIdCache>(),
        NullLogger<MusicRecommendationManager>.Instance);
}
