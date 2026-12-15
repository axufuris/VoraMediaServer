using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresOnlineMarkerTargetsTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static MediaItemMarker Marker(Guid mediaItemId, MarkerType type, MarkerOrigin origin, int start, int end) =>
        new() { MediaItemId = mediaItemId, Type = type, Origin = origin, Start = TimeSpan.FromSeconds(start), End = TimeSpan.FromSeconds(end) };

    [Fact]
    public async Task An_episode_is_looked_up_by_its_shows_ids_with_its_own_ids_beside_them_and_its_first_part()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var shows = new MediaLibrary { Name = "Shows", Type = LibraryType.TvShow, FolderPaths = ["/tv"], MarkerSource = MarkerSource.OnlinePreferred, EpisodeOrder = EpisodeOrdering.Tmdb, FindMarkersOnPlayback = true };
        var show = new TvShow { Title = "Brooklyn Nine-Nine", LibraryId = shows.Id, TmdbId = "48891", TvdbId = "269586", ImdbId = "tt2467372" };
        var season = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = shows.Id };
        var episode = new Episode { Title = "Undercover", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = shows.Id, TmdbId = "1001", TvdbId = "4877811", LockedFields = ["Thumbnails"] };
        var movies = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        var movie = new Movie { Title = "Heat", LibraryId = movies.Id, TmdbId = "949", ImdbId = "tt0113277" };

        await using (var seed = database.NewContext())
        {
            seed.AddRange(shows, show, season, episode, movies, movie,
                new MediaPart { FilePath = "/tv/b99/S02E01 - part 2.mkv", PartNumber = 2, MediaItemId = episode.Id },
                new MediaPart { FilePath = "/tv/b99/S02E01 - part 1.mkv", PartNumber = 1, MediaItemId = episode.Id },
                new MediaItemAnalysis { MediaItemId = episode.Id, Duration = TimeSpan.FromMinutes(21.5) });
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var target = await repository.GetOnlineMarkerTargetAsync(episode.Id) ?? throw new InvalidOperationException("The seeded episode is missing.");
        var film = await repository.GetOnlineMarkerTargetAsync(movie.Id) ?? throw new InvalidOperationException("The seeded movie is missing.");

        target.IsEpisode.Should().BeTrue();
        (target.ExternalIds.TmdbId, target.ExternalIds.TvdbId, target.ExternalIds.ImdbId).Should().Be(("48891", "269586", "tt2467372"));
        (target.EpisodeIds?.TmdbId, target.EpisodeIds?.TvdbId).Should().Be(("1001", "4877811"));
        (target.SeasonNumber, target.EpisodeNumber).Should().Be((2, 1));
        target.FilePath.Should().Be("/tv/b99/S02E01 - part 1.mkv");
        target.Duration.Should().Be(TimeSpan.FromMinutes(21.5));
        target.EpisodeOrder.Should().Be(EpisodeOrdering.Tmdb);
        (target.MarkerSource, target.FindMarkersOnPlayback, target.EnableIntroDetection, target.EnableCreditsDetection).Should().Be((MarkerSource.OnlinePreferred, true, true, false));
        target.LockedFields.Should().Equal("Thumbnails");
        film.EpisodeIds.Should().BeNull();
        film.ExternalIds.TmdbId.Should().Be("949");
        film.FilePath.Should().BeNull();
        film.SeasonNumber.Should().BeNull();
    }

    [Fact]
    public async Task The_sync_takes_unchecked_titles_first_then_the_oldest_checks_and_skips_locked_titles_and_libraries_that_detect_nothing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var now = DateTime.UtcNow;
        var online = new MediaLibrary { Name = "Online", Type = LibraryType.Movie, FolderPaths = ["/online"], MarkerSource = MarkerSource.OnlineOnly, EnableCreditsDetection = true };
        var nothingWanted = new MediaLibrary { Name = "Nothing wanted", Type = LibraryType.Movie, FolderPaths = ["/none"], MarkerSource = MarkerSource.OnlineOnly, EnableIntroDetection = false };
        var local = new MediaLibrary { Name = "Local", Type = LibraryType.Movie, FolderPaths = ["/local"], EnableCreditsDetection = true };
        var neverChecked = new Movie { Title = "Never checked", LibraryId = online.Id, AddedAt = now.AddDays(-1) };
        var checkedLongAgo = new Movie { Title = "Checked long ago", LibraryId = online.Id, OnlineMarkersCheckedAt = now.AddDays(-90) };
        var checkedLately = new Movie { Title = "Checked lately", LibraryId = online.Id, OnlineMarkersCheckedAt = now.AddDays(-2) };
        var locked = new Movie { Title = "Locked", LibraryId = online.Id, LockedFields = ["Markers"] };
        var missing = new Movie { Title = "Missing", LibraryId = online.Id, MissingSince = now };
        var unwanted = new Movie { Title = "Unwanted", LibraryId = nothingWanted.Id };
        var detectedHere = new Movie { Title = "Detected here", LibraryId = local.Id };

        await using (var seed = database.NewContext())
        {
            seed.AddRange(online, nothingWanted, local, neverChecked, checkedLongAgo, checkedLately, locked, missing, unwanted, detectedHere);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var due = await repository.GetOnlineMarkerSyncTargetIdsAsync(online.Id, now.AddDays(-30));
        var firstTimeOnly = await repository.GetOnlineMarkerSyncTargetIdsAsync(null, null);

        due.Should().Equal(neverChecked.Id, checkedLongAgo.Id);
        firstTimeOnly.Should().Contain(neverChecked.Id).And.NotContain(new[] { checkedLongAgo.Id, checkedLately.Id, locked.Id, missing.Id, unwanted.Id, detectedHere.Id });
    }

    [Fact]
    public async Task Stamping_a_season_analyzed_leaves_episodes_already_stamped_and_other_seasons_alone()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var earlier = DateTime.UtcNow.AddDays(-5);
        var shows = new MediaLibrary { Name = "Online shows", Type = LibraryType.TvShow, FolderPaths = ["/online-tv"], MarkerSource = MarkerSource.OnlineOnly };
        var show = new TvShow { Title = "Abbott Elementary", LibraryId = shows.Id };
        var first = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = shows.Id };
        var second = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = shows.Id };
        var pilot = new Episode { Title = "Pilot", EpisodeNumber = 1, SeasonId = first.Id, LibraryId = shows.Id };
        var stamped = new Episode { Title = "Light Bulb", EpisodeNumber = 2, SeasonId = first.Id, LibraryId = shows.Id, MarkersAnalyzedAt = earlier };
        var elsewhere = new Episode { Title = "Development Day", EpisodeNumber = 1, SeasonId = second.Id, LibraryId = shows.Id };

        await using (var seed = database.NewContext())
        {
            seed.AddRange(shows, show, first, second, pilot, stamped, elsewhere);
            await seed.SaveChangesAsync(cancellationToken);
        }

        var now = DateTime.UtcNow;
        await using (var db = database.NewContext())
        {
            await new MediaRepository(NullLogger<MediaRepository>.Instance, db).SetSeasonMarkersAnalyzedAtAsync(first.Id, now);
        }

        await using var after = database.NewContext();
        var stamps = await after.MediaItems.Where(m => m.Id == pilot.Id || m.Id == stamped.Id || m.Id == elsewhere.Id).ToDictionaryAsync(m => m.Id, m => m.MarkersAnalyzedAt, cancellationToken);
        stamps[pilot.Id].Should().BeCloseTo(now, TimeSpan.FromSeconds(1));
        stamps[stamped.Id].Should().BeCloseTo(earlier, TimeSpan.FromSeconds(1));
        stamps[elsewhere.Id].Should().BeNull();
    }

    [Fact]
    public async Task Only_unshared_hand_edits_are_offered_for_sharing_with_the_ids_of_their_show()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var shows = new MediaLibrary { Name = "Shared shows", Type = LibraryType.TvShow, FolderPaths = ["/shared-tv"], EpisodeOrder = EpisodeOrdering.Tmdb };
        var show = new TvShow { Title = "Severance", LibraryId = shows.Id, TmdbId = "95396" };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = shows.Id };
        var episode = new Episode { Title = "Good News About Hell", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = shows.Id, TvdbId = "8399811" };
        var hidden = new Episode { Title = "Gone", EpisodeNumber = 2, SeasonId = season.Id, LibraryId = shows.Id, MissingSince = DateTime.UtcNow };
        var intro = Marker(episode.Id, MarkerType.Intro, MarkerOrigin.Manual, 40, 95);
        var credits = Marker(episode.Id, MarkerType.Credits, MarkerOrigin.Manual, 3100, 3200);

        await using (var seed = database.NewContext())
        {
            seed.AddRange(shows, show, season, episode, hidden, intro, credits,
                Marker(episode.Id, MarkerType.Recap, MarkerOrigin.Detected, 0, 30),
                Marker(episode.Id, MarkerType.Preview, MarkerOrigin.Online, 3300, 3330),
                Marker(episode.Id, MarkerType.CreditsScene, MarkerOrigin.Manual, 3210, 3260),
                Marker(hidden.Id, MarkerType.Intro, MarkerOrigin.Manual, 40, 95));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var offered = await repository.GetMarkersToShareAsync(10);
        await repository.MarkMarkersSharedAsync([intro.Id], DateTime.UtcNow);
        var afterOne = await repository.GetMarkersToShareAsync(10);

        offered.Select(k => k.MarkerId).Should().BeEquivalentTo(new[] { intro.Id, credits.Id });
        var first = offered.Single(k => k.MarkerId == intro.Id);
        (first.Type, first.Start, first.End).Should().Be((MarkerType.Intro, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(95)));
        (first.Title.IsEpisode, first.Title.ExternalIds.TmdbId, first.Title.EpisodeIds?.TvdbId).Should().Be((true, "95396", "8399811"));
        (first.Title.SeasonNumber, first.Title.EpisodeNumber, first.Title.EpisodeOrder).Should().Be((1, 1, EpisodeOrdering.Tmdb));
        afterOne.Select(k => k.MarkerId).Should().Equal(credits.Id);
    }
}
