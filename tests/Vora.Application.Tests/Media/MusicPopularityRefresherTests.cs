using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class MusicPopularityRefresherTests
{
    private const string LuckyMbid = "0f8a1a5b-6a0b-4d2c-9b0e-3f5f1f3d9a11";

    private readonly IMusicRepository _repository = Substitute.For<IMusicRepository>();
    private readonly IMusicDataSources _sources = Substitute.For<IMusicDataSources>();
    private readonly IArtistMusicBrainzIds _ids = Substitute.For<IArtistMusicBrainzIds>();
    private readonly IArtistPopularityProvider _listenBrainz = Provider("listenbrainz_listening", "ListenBrainz");
    private readonly IArtistPopularityProvider _lastFm = Provider("lastfm_listening", "LastFm");
    private readonly IArtistInfoProvider _musicBrainz = Substitute.For<IArtistInfoProvider>();
    private readonly ITaskProgressReporter _progress = Substitute.For<ITaskProgressReporter>();

    public MusicPopularityRefresherTests()
    {
        _musicBrainz.Id.Returns("musicbrainz_metadata");
        _musicBrainz.ProviderName.Returns("MusicBrainz");
        _musicBrainz.GetArtistInfoAsync(Arg.Any<ArtistQuery>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(ArtistInfo.NotFound);
        _ids.ResolveAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(ArtistIdResolution.NoMatch);
        Using(new[] { _listenBrainz }, new[] { _musicBrainz });
    }

    private static IArtistPopularityProvider Provider(string id, string source)
    {
        var provider = Substitute.For<IArtistPopularityProvider>();
        provider.Id.Returns(id);
        provider.ProviderName.Returns(source);
        provider.PopularitySource.Returns(source);
        provider.GetArtistPopularityAsync(Arg.Any<ArtistQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(ArtistPopularity.NotFound);
        return provider;
    }

    private void Using(IArtistPopularityProvider[] popularity, IArtistInfoProvider[] info)
    {
        _sources.PopularityAsync(Arg.Any<CancellationToken>()).Returns(popularity);
        _sources.ArtistInfoAsync(Arg.Any<CancellationToken>()).Returns(info);
    }

    private MusicPopularityRefresher Refresher() => new(
        _repository,
        _sources,
        _ids,
        _progress,
        NullLogger<MusicPopularityRefresher>.Instance,
        (wait, _) =>
        {
            _waits.Add(wait);
            return Task.CompletedTask;
        });

    private readonly List<TimeSpan> _waits = new();

    private IEnumerable<TimeSpan> BusyWaits => _waits.Where(w => w >= TimeSpan.FromSeconds(1));

    private Artist GivenDue(string name, params (string Album, string[] Tracks)[] catalogue)
    {
        var artist = new Artist { Id = Guid.NewGuid(), Name = name };
        foreach (var (albumTitle, tracks) in catalogue)
        {
            var album = new Album { Id = Guid.NewGuid(), Title = albumTitle, ArtistId = artist.Id, Artist = artist };
            foreach (var t in tracks) album.Tracks.Add(new Track { Id = Guid.NewGuid(), Title = t, AlbumId = album.Id });
            artist.Albums.Add(album);
        }
        _repository.GetArtistCatalogForUpdateAsync(artist.Id).Returns(artist);
        return artist;
    }

    private void Due(params Artist[] artists) =>
        _repository.GetArtistsDueForPopularityRefreshAsync(Arg.Any<DateTime>(), Arg.Any<int>())
            .Returns(artists.Select(a => new PopularityRefreshTarget(a.Id, a.Name)).ToList());

    private static void Answers(IArtistPopularityProvider provider, string artist, ArtistPopularity popularity) =>
        provider.GetArtistPopularityAsync(Arg.Is<ArtistQuery>(q => q.Name == artist), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(popularity);

    private void Resolves(string artist, string mbid) =>
        _ids.ResolveAsync(artist, Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(ArtistIdResolution.Of(mbid));

    [Fact]
    public async Task Only_stale_artists_are_asked_about()
    {
        Due();

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _repository.Received(1).GetArtistsDueForPopularityRefreshAsync(
            Arg.Is<DateTime>(d => d < DateTime.UtcNow - TimeSpan.FromDays(29)), Arg.Any<int>());
        await _listenBrainz.DidNotReceive().GetArtistPopularityAsync(Arg.Any<ArtistQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task No_usable_source_means_no_work_at_all()
    {
        Using(Array.Empty<IArtistPopularityProvider>(), Array.Empty<IArtistInfoProvider>());

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _repository.DidNotReceive().GetArtistsDueForPopularityRefreshAsync(Arg.Any<DateTime>(), Arg.Any<int>());
    }

    [Fact]
    public async Task The_resolved_musicbrainz_id_is_saved_and_sent_to_the_provider()
    {
        var artist = GivenDue("Lucky Band");
        Due(artist);
        Resolves("Lucky Band", LuckyMbid);

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        artist.MusicBrainzId.Should().Be(LuckyMbid);
        await _listenBrainz.Received(1).GetArtistPopularityAsync(
            new ArtistQuery("Lucky Band", LuckyMbid), MusicPopularityRefresher.TopTracksPerArtist, MusicPopularityRefresher.TopAlbumsPerArtist, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_locked_musicbrainz_id_is_not_overwritten()
    {
        var artist = GivenDue("Lucky Band");
        artist.LockField(nameof(Artist.MusicBrainzId));
        Due(artist);
        Resolves("Lucky Band", LuckyMbid);

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        artist.MusicBrainzId.Should().BeNull();
    }

    [Fact]
    public async Task Found_figures_are_stored_with_their_source_and_the_artist_is_stamped()
    {
        var artist = GivenDue("Luke Bryan", ("Crash My Party", new[] { "Play It Again", "Drink a Beer" }));
        Due(artist);
        Answers(_listenBrainz, "Luke Bryan", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = 2_140_000,
            Plays = 98_000_000,
            TopTracks = new[] { new NamedPopularity { Name = "Play It Again", Listeners = 700_000, Plays = 9_000_000 } },
            TopAlbums = new[] { new NamedPopularity { Name = "Crash My Party", Plays = 4_100_000 } },
        });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        artist.GlobalListeners.Should().Be(2_140_000);
        artist.PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        artist.PopularityRefreshedAt.Should().NotBeNull();
        artist.Albums.Single().GlobalPlays.Should().Be(4_100_000);
        artist.Albums.Single().PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        var tracks = artist.Albums.Single().Tracks.ToList();
        tracks.Single(t => t.Title == "Play It Again").GlobalListeners.Should().Be(700_000);
        tracks.Single(t => t.Title == "Play It Again").PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        tracks.Single(t => t.Title == "Drink a Beer").GlobalListeners.Should().BeNull();
        tracks.Single(t => t.Title == "Drink a Beer").PopularitySource.Should().BeNull();
        await _repository.Received(1).SaveMusicChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Last_fm_gives_the_totals_of_an_artist_listenbrainz_does_not_know()
    {
        Using(new[] { _listenBrainz, _lastFm }, Array.Empty<IArtistInfoProvider>());
        var unknown = GivenDue("Unknown");
        Due(unknown);
        Answers(_lastFm, "Unknown", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 20 });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        unknown.GlobalListeners.Should().Be(20);
        unknown.PopularitySource.Should().Be(MusicPopularitySource.LastFm);
    }

    [Fact]
    public async Task Last_fm_is_not_asked_when_listenbrainz_gives_the_totals_and_both_top_lists()
    {
        Using(new[] { _listenBrainz, _lastFm }, Array.Empty<IArtistInfoProvider>());
        var known = GivenDue("Known", ("Album", new[] { "Song" }));
        Due(known);
        Answers(_listenBrainz, "Known", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = 10,
            TopTracks = new[] { new NamedPopularity { Name = "Song", Listeners = 5 } },
            TopAlbums = new[] { new NamedPopularity { Name = "Album", Plays = 7 } },
        });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _lastFm.DidNotReceive().GetArtistPopularityAsync(Arg.Any<ArtistQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        known.PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
    }

    // ListenBrainz without a user token knows the artist's totals but sends no
    // top songs or albums. Last.fm fills those lists, the totals stay
    // ListenBrainz's, and each figure says where it came from.
    [Fact]
    public async Task Songs_and_albums_listenbrainz_left_empty_come_from_last_fm_with_their_source()
    {
        Using(new[] { _listenBrainz, _lastFm }, Array.Empty<IArtistInfoProvider>());
        var artist = GivenDue("Luke Bryan", ("Crash My Party", new[] { "Play It Again" }));
        Due(artist);
        Answers(_listenBrainz, "Luke Bryan", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 2_140_000, Plays = 98_000_000 });
        Answers(_lastFm, "Luke Bryan", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = 1_000,
            Plays = 2_000,
            TopTracks = new[] { new NamedPopularity { Name = "Play It Again", Listeners = 700_000, Plays = 9_000_000 } },
            TopAlbums = new[] { new NamedPopularity { Name = "Crash My Party", Plays = 4_100_000 } },
            Tags = new[] { "country" },
        });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        artist.GlobalListeners.Should().Be(2_140_000);
        artist.GlobalPlays.Should().Be(98_000_000);
        artist.PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        var album = artist.Albums.Single();
        album.GlobalPlays.Should().Be(4_100_000);
        album.PopularitySource.Should().Be(MusicPopularitySource.LastFm);
        var track = album.Tracks.Single();
        track.GlobalListeners.Should().Be(700_000);
        track.PopularitySource.Should().Be(MusicPopularitySource.LastFm);
        await _repository.DidNotReceive().StageArtistTagsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Only_the_empty_list_is_taken_from_the_next_source()
    {
        Using(new[] { _listenBrainz, _lastFm }, Array.Empty<IArtistInfoProvider>());
        var artist = GivenDue("Band", ("Album", new[] { "Song" }));
        Due(artist);
        Answers(_listenBrainz, "Band", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            Listeners = 10,
            TopTracks = new[] { new NamedPopularity { Name = "Song", Listeners = 5 } },
        });
        Answers(_lastFm, "Band", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            TopTracks = new[] { new NamedPopularity { Name = "Song", Listeners = 999 } },
            TopAlbums = new[] { new NamedPopularity { Name = "Album", Plays = 7 } },
        });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        var album = artist.Albums.Single();
        album.Tracks.Single().GlobalListeners.Should().Be(5);
        album.Tracks.Single().PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        album.GlobalPlays.Should().Be(7);
        album.PopularitySource.Should().Be(MusicPopularitySource.LastFm);
    }

    [Fact]
    public async Task A_fallback_that_stops_answering_keeps_the_first_answer_and_the_run_going()
    {
        Using(new[] { _listenBrainz, _lastFm }, Array.Empty<IArtistInfoProvider>());
        var first = GivenDue("First");
        var second = GivenDue("Second");
        Due(first, second);
        Answers(_listenBrainz, "First", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 1 });
        Answers(_listenBrainz, "Second", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 2 });
        Answers(_lastFm, "First", ArtistPopularity.UnavailableBecause("Last.fm Pro is required"));

        var refreshed = await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        refreshed.Should().Be(2);
        first.GlobalListeners.Should().Be(1);
        second.GlobalListeners.Should().Be(2);
        await _lastFm.Received(1).GetArtistPopularityAsync(Arg.Any<ArtistQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_provider_that_stops_answering_is_skipped_for_the_rest_of_the_run()
    {
        Using(new[] { _lastFm, _listenBrainz }, Array.Empty<IArtistInfoProvider>());
        var first = GivenDue("First");
        var second = GivenDue("Second");
        Due(first, second);
        Answers(_lastFm, "First", ArtistPopularity.UnavailableBecause("Last.fm Pro is required"));
        Answers(_listenBrainz, "Second", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 3 });

        var refreshed = await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        refreshed.Should().Be(2);
        await _lastFm.Received(1).GetArtistPopularityAsync(Arg.Any<ArtistQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        second.GlobalListeners.Should().Be(3);
    }

    [Fact]
    public async Task An_unknown_artist_is_stamped_so_it_is_not_asked_about_again_tomorrow()
    {
        var artist = GivenDue("Some Local Band");
        Due(artist);

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        artist.PopularityRefreshedAt.Should().NotBeNull();
        artist.GlobalListeners.Should().BeNull();
        await _repository.Received(1).SaveMusicChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unavailable_provider_stamps_nothing_and_stops_the_batch()
    {
        var first = GivenDue("First");
        var second = GivenDue("Second");
        Due(first, second);
        Answers(_listenBrainz, "First", ArtistPopularity.Unavailable);

        var refreshed = await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        refreshed.Should().Be(0);
        first.PopularityRefreshedAt.Should().BeNull();
        await _listenBrainz.DidNotReceive().GetArtistPopularityAsync(Arg.Is<ArtistQuery>(q => q.Name == "Second"), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().SaveMusicChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MusicBrainz_still_not_answering_after_the_waits_is_left_out_and_the_run_goes_on()
    {
        _musicBrainz.Id.Returns(Vora.Plugins.Providers.MusicBrainz.MusicBrainzMetadataProvider.PluginId);
        Using(new[] { _listenBrainz, _lastFm }, new[] { _musicBrainz });
        var first = GivenDue("First");
        var stored = GivenDue("Stored");
        stored.MusicBrainzId = LuckyMbid;
        var byName = GivenDue("By Name");
        Due(first, stored, byName);
        _ids.ResolveAsync("First", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(ArtistIdResolution.Unavailable);
        Answers(_listenBrainz, "Stored", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 10 });
        Answers(_lastFm, "By Name", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 20 });

        var refreshed = await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _ids.Received(1 + MusicPopularityRefresher.BusyRetryWaits.Length).ResolveAsync("First", Arg.Any<string?>(), Arg.Any<CancellationToken>());
        BusyWaits.Should().Equal(MusicPopularityRefresher.BusyRetryWaits);
        await _ids.DidNotReceive().ResolveAsync("Stored", Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _ids.DidNotReceive().ResolveAsync("By Name", Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _musicBrainz.DidNotReceive().GetArtistInfoAsync(Arg.Any<ArtistQuery>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());

        refreshed.Should().Be(2);
        stored.GlobalListeners.Should().Be(10);
        stored.PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        stored.PopularityRefreshedAt.Should().NotBeNull();
        await _lastFm.Received(1).GetArtistPopularityAsync(new ArtistQuery("By Name", null), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        byName.GlobalListeners.Should().Be(20);
        byName.PopularitySource.Should().Be(MusicPopularitySource.LastFm);
        byName.PopularityRefreshedAt.Should().BeNull("it stays due so the next run gives it its MusicBrainz id");
    }

    [Fact]
    public async Task An_artist_no_source_knows_without_its_id_keeps_its_figures_while_musicbrainz_is_out()
    {
        var first = GivenDue("First", ("Album", new[] { "Song" }));
        first.GlobalListeners = 1_000;
        first.PopularitySource = MusicPopularitySource.ListenBrainz;
        first.Albums.Single().Tracks.Single().GlobalListeners = 50;
        Due(first);
        _ids.ResolveAsync("First", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(ArtistIdResolution.Unavailable);

        var refreshed = await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        refreshed.Should().Be(0);
        first.GlobalListeners.Should().Be(1_000);
        first.PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
        first.Albums.Single().Tracks.Single().GlobalListeners.Should().Be(50);
        first.PopularityRefreshedAt.Should().BeNull();
        await _repository.DidNotReceive().SaveMusicChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_busy_musicbrainz_id_lookup_is_asked_again_and_the_run_goes_on()
    {
        var first = GivenDue("First");
        var second = GivenDue("Second");
        Due(first, second);
        _ids.ResolveAsync("First", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(ArtistIdResolution.Unavailable, ArtistIdResolution.Of(LuckyMbid));

        var refreshed = await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        refreshed.Should().Be(2);
        first.MusicBrainzId.Should().Be(LuckyMbid);
        BusyWaits.Should().Equal(MusicPopularityRefresher.BusyRetryWaits[0]);
        second.PopularityRefreshedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Busy_musicbrainz_artist_info_is_asked_again_before_the_run_goes_without_it()
    {
        var first = GivenDue("First");
        var second = GivenDue("Second");
        Due(first, second);
        Resolves("First", LuckyMbid);
        _musicBrainz.GetArtistInfoAsync(Arg.Is<ArtistQuery>(q => q.Name == "First"), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(ArtistInfo.Unavailable, new ArtistInfo { Outcome = PopularityLookupOutcome.Found, Tags = new[] { "rock" } });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _repository.Received(1).StageArtistTagsAsync(first.Id, Arg.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "rock" })), MusicPopularityRefresher.MusicBrainzTagSource);
        await _musicBrainz.Received(1).GetArtistInfoAsync(Arg.Is<ArtistQuery>(q => q.Name == "Second"), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_librarys_recording_and_release_group_ids_are_sent_with_the_artist()
    {
        var recording = "9F9CF187-D6F9-437F-9D98-D59CDBD52757";
        var releaseGroup = "b1392450-e666-3926-a536-22c65f834433";
        var artist = GivenDue("Radiohead", ("OK Computer", new[] { "Paranoid Android", "Untagged" }), ("OK Computer (Live)", new[] { "Paranoid Android (Live)" }));
        var albums = artist.Albums.ToList();
        albums[0].MusicBrainzId = releaseGroup;
        albums[0].Tracks.First().MusicBrainzRecordingId = recording;
        albums[1].Tracks.Single().MusicBrainzRecordingId = recording.ToLowerInvariant();
        albums[1].MusicBrainzId = "not-an-id";
        Due(artist);
        Resolves("Radiohead", LuckyMbid);
        Answers(_listenBrainz, "Radiohead", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            TopTracks = new[] { new NamedPopularity { Name = string.Empty, MusicBrainzId = recording.ToLowerInvariant(), Listeners = 260_301 } },
            TopAlbums = new[] { new NamedPopularity { Name = string.Empty, MusicBrainzId = releaseGroup, Plays = 1_781_830 } },
        });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _listenBrainz.Received(1).GetArtistPopularityAsync(
            Arg.Is<ArtistQuery>(q => q.RecordingMusicBrainzIds.SequenceEqual(new[] { recording.ToLowerInvariant() })
                && q.ReleaseGroupMusicBrainzIds.SequenceEqual(new[] { releaseGroup })),
            Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        albums[0].GlobalPlays.Should().Be(1_781_830);
        albums[0].Tracks.First().GlobalListeners.Should().Be(260_301);
        albums[0].Tracks.Last().GlobalListeners.Should().BeNull();
        albums[1].Tracks.Single().GlobalListeners.Should().Be(260_301);
        albums[1].Tracks.Single().PopularitySource.Should().Be(MusicPopularitySource.ListenBrainz);
    }

    [Fact]
    public async Task A_track_that_dropped_out_of_the_top_list_is_cleared()
    {
        var artist = GivenDue("Luke Bryan", ("Crash My Party", new[] { "Old Hit" }));
        artist.Albums.Single().Tracks.Single().GlobalListeners = 500_000;
        artist.Albums.Single().Tracks.Single().PopularitySource = MusicPopularitySource.LastFm;
        Due(artist);
        Answers(_listenBrainz, "Luke Bryan", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 1 });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        artist.Albums.Single().Tracks.Single().GlobalListeners.Should().BeNull();
        artist.Albums.Single().Tracks.Single().PopularitySource.Should().BeNull();
    }

    [Fact]
    public async Task Names_match_through_typography_but_not_through_versions()
    {
        var artist = GivenDue("Luke Bryan", ("Welcome To Farm Tour", new[] { "Kansas - (piano version)", "Can’t  Take It" }));
        Due(artist);
        Answers(_listenBrainz, "Luke Bryan", new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            TopTracks = new[]
            {
                new NamedPopularity { Name = "Kansas", Listeners = 80_000 },
                new NamedPopularity { Name = "can't take it", Listeners = 12_000 },
            },
        });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        var tracks = artist.Albums.Single().Tracks.ToList();
        tracks.Single(t => t.Title.StartsWith("Kansas")).GlobalListeners.Should().BeNull();
        tracks.Single(t => t.Title.StartsWith("Can")).GlobalListeners.Should().Be(12_000);
    }

    [Fact]
    public void Recording_and_release_group_ids_match_before_names()
    {
        var recording = Guid.NewGuid().ToString();
        var releaseGroup = Guid.NewGuid().ToString();
        var artist = new Artist { Name = "Radiohead" };
        var album = new Album { Title = "OK Computer OKNOTOK 1997 2017", MusicBrainzId = releaseGroup, Artist = artist };
        album.Tracks.Add(new Track { Title = "Paranoid Android (Remastered)", MusicBrainzRecordingId = recording });
        artist.Albums.Add(album);
        var popularity = new ArtistPopularity
        {
            Outcome = PopularityLookupOutcome.Found,
            TopTracks = new[] { new NamedPopularity { Name = "Paranoid Android", MusicBrainzId = recording, Listeners = 9 } },
            TopAlbums = new[] { new NamedPopularity { Name = "OK Computer", MusicBrainzId = releaseGroup, Plays = 7 } },
        };

        MusicPopularityRefresher.Apply(artist, popularity, MusicPopularitySource.ListenBrainz, null, DateTime.UtcNow);

        album.GlobalPlays.Should().Be(7);
        album.Tracks.Single().GlobalListeners.Should().Be(9);
    }

    [Fact]
    public async Task Progress_names_each_artist_with_its_place_in_the_run()
    {
        var first = GivenDue("Luke Bryan");
        var second = GivenDue("311");
        Due(first, second);

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _progress.Report("Fetching popularity 1/2: Luke Bryan");
            _progress.Report("Fetching popularity 2/2: 311");
            _progress.Report(null);
        });
    }

    [Fact]
    public async Task MusicBrainz_tags_are_staged_with_their_source()
    {
        var artist = GivenDue("Daft Punk");
        Due(artist);
        _musicBrainz.GetArtistInfoAsync(Arg.Is<ArtistQuery>(q => q.Name == "Daft Punk"), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new ArtistInfo { Outcome = PopularityLookupOutcome.Found, Tags = new[] { "electronic", "house", "french house" } });

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _repository.StageArtistTagsAsync(artist.Id, Arg.Is<IReadOnlyList<string>>(t => t.SequenceEqual(new[] { "electronic", "house", "french house" })), "musicbrainz");
            _repository.SaveMusicChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public void Last_fm_tags_are_used_only_when_musicbrainz_has_none()
    {
        var lastFm = new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Tags = new[] { "rock" } };
        var musicBrainz = new ArtistInfo { Outcome = PopularityLookupOutcome.Found, Tags = new[] { "alternative rock" } };

        MusicPopularityRefresher.TagsFrom(musicBrainz, lastFm).Should().Be((musicBrainz.Tags, "musicbrainz"));
        MusicPopularityRefresher.TagsFrom(ArtistInfo.NotFound, lastFm).Should().Be((lastFm.Tags, "lastfm"));
        MusicPopularityRefresher.TagsFrom(ArtistInfo.NotFound, ArtistPopularity.NotFound).Should().BeNull();
    }

    [Fact]
    public async Task An_artist_nobody_knows_keeps_whatever_tags_it_had()
    {
        var artist = GivenDue("Unknown Local Band");
        Due(artist);

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _repository.DidNotReceiveWithAnyArgs().StageArtistTagsAsync(default, default!, default!);
    }

    [Fact]
    public async Task A_biography_is_asked_for_only_when_the_artist_has_none()
    {
        var empty = GivenDue("Empty");
        var written = GivenDue("Written");
        written.Biography = "Written by the admin.";
        Due(empty, written);

        await Refresher().RefreshDueArtistsAsync(TestContext.Current.CancellationToken);

        await _musicBrainz.Received(1).GetArtistInfoAsync(Arg.Is<ArtistQuery>(q => q.Name == "Empty"), true, Arg.Any<CancellationToken>());
        await _musicBrainz.Received(1).GetArtistInfoAsync(Arg.Is<ArtistQuery>(q => q.Name == "Written"), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void A_biography_fills_only_an_empty_unlocked_one_and_records_its_source()
    {
        var wikipedia = new ArtistInfo { Outcome = PopularityLookupOutcome.Found, Biography = "From Wikipedia.", BiographySource = "Wikipedia" };
        var empty = new Artist { Name = "Daft Punk" };
        var written = new Artist { Name = "Justice", Biography = "Written by the admin." };
        var locked = new Artist { Name = "Air" };
        locked.LockField(nameof(Artist.Biography));

        MusicPopularityRefresher.Apply(empty, null, null, wikipedia, DateTime.UtcNow);
        MusicPopularityRefresher.Apply(written, null, null, wikipedia, DateTime.UtcNow);
        MusicPopularityRefresher.Apply(locked, null, null, wikipedia, DateTime.UtcNow);

        empty.Biography.Should().Be("From Wikipedia.");
        empty.BiographySource.Should().Be(ArtistBiographySource.Wikipedia);
        written.Biography.Should().Be("Written by the admin.");
        written.BiographySource.Should().BeNull();
        locked.Biography.Should().BeNull();
    }

    [Fact]
    public void A_last_fm_biography_is_the_fallback_and_says_so()
    {
        var artist = new Artist { Name = "Daft Punk" };
        var lastFm = new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Biography = "From Last.fm." };

        MusicPopularityRefresher.Apply(artist, lastFm, MusicPopularitySource.LastFm, ArtistInfo.NotFound, DateTime.UtcNow);

        artist.Biography.Should().Be("From Last.fm.");
        artist.BiographySource.Should().Be(ArtistBiographySource.LastFm);
    }

    [Fact]
    public async Task A_library_refresh_asks_about_every_artist_in_it_however_recently_refreshed()
    {
        var libraryId = Guid.NewGuid();
        var artist = GivenDue("Luke Bryan", ("Crash My Party", new[] { "Play It Again" }));
        artist.PopularityRefreshedAt = DateTime.UtcNow.AddDays(-1);
        _repository.GetLibraryArtistsForPopularityRefreshAsync(libraryId, Arg.Any<DateTime>())
            .Returns(new List<PopularityRefreshTarget> { new(artist.Id, artist.Name) });
        Answers(_listenBrainz, "Luke Bryan", new ArtistPopularity { Outcome = PopularityLookupOutcome.Found, Listeners = 2_140_000 });

        var refreshed = await Refresher().RefreshLibraryArtistsAsync(libraryId, DateTime.UtcNow, TestContext.Current.CancellationToken);

        refreshed.Should().Be(1);
        artist.GlobalListeners.Should().Be(2_140_000);
        await _repository.DidNotReceive().GetArtistsDueForPopularityRefreshAsync(Arg.Any<DateTime>(), Arg.Any<int>());
    }

    [Fact]
    public async Task A_library_refresh_with_every_source_off_does_nothing()
    {
        Using(Array.Empty<IArtistPopularityProvider>(), Array.Empty<IArtistInfoProvider>());

        (await Refresher().RefreshLibraryArtistsAsync(Guid.NewGuid(), DateTime.UtcNow, TestContext.Current.CancellationToken)).Should().Be(0);

        await _repository.DidNotReceive().GetLibraryArtistsForPopularityRefreshAsync(Arg.Any<Guid>(), Arg.Any<DateTime>());
    }
}
