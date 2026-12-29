using FluentAssertions;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresPublicMediaQueriesTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Earlier = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

    private sealed class World
    {
        public Guid TvLibraryId { get; } = Guid.NewGuid();
        public Guid MovieLibraryId { get; } = Guid.NewGuid();
        public Guid MusicLibraryId { get; } = Guid.NewGuid();
        public string Stamp { get; } = Guid.NewGuid().ToString("N")[..8];
        public Guid ShowId { get; private set; }
        public Guid SeasonId { get; private set; }
        public Guid OldEpisodeId { get; private set; }
        public Guid NewEpisodeId { get; private set; }
        public Guid MovieId { get; private set; }
        public Guid AdultMovieId { get; private set; }
        public Guid MissingMovieId { get; private set; }
        public Guid TrackId { get; private set; }
        public Guid AlbumId { get; private set; }
        public Guid LaterSeasonId { get; private set; }
        public User Account { get; private set; } = new() { Email = "nobody@example.com", DisplayName = "Andy" };
        public UserProfile Profile { get; private set; } = new() { Name = "Andy" };

        public string ShowTmdb => "show-" + Stamp;
        public string EpisodeTvdb => "ep-" + Stamp;
        public string MovieImdb => "tt" + Stamp;

        public MediaAccessFilter Everything => new() { HasAllLibraryAccess = false, AllowedLibraryIds = [TvLibraryId, MovieLibraryId, MusicLibraryId] };

        public async Task SeedAsync(VoraDbContext db)
        {
            db.Add(new MediaLibrary { Id = TvLibraryId, Name = "Shows " + Stamp, Type = LibraryType.TvShow, FolderPaths = ["/tv"] });
            db.Add(new MediaLibrary { Id = MovieLibraryId, Name = "Movies " + Stamp, Type = LibraryType.Movie, FolderPaths = ["/movies"] });
            db.Add(new MediaLibrary { Id = MusicLibraryId, Name = "Music " + Stamp, Type = LibraryType.Music, FolderPaths = ["/music"] });

            var show = new TvShow { Title = "Severance " + Stamp, TmdbId = ShowTmdb, TvdbId = "371980", ImdbId = "tt11280740", ContentRating = "TV-MA", LibraryId = TvLibraryId, AddedAt = Earlier.AddMinutes(2) };
            var season = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = TvLibraryId, AddedAt = Earlier };
            var oldEpisode = new Episode { Title = "Hello, Ms. Cobel", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = TvLibraryId, AddedAt = Earlier.AddMinutes(1) };
            var newEpisode = new Episode { Title = "Goodbye, Mrs. Selvig", EpisodeNumber = 2, EndEpisodeNumber = 3, TvdbId = EpisodeTvdb, SeasonId = season.Id, LibraryId = TvLibraryId, AddedAt = Later };

            var movie = new Movie { Title = "Arrival " + Stamp, ImdbId = MovieImdb, TmdbId = "329865", ContentRating = "PG-13", ReleaseDate = new DateOnly(2016, 11, 11), LibraryId = MovieLibraryId, AddedAt = Later.AddHours(1) };
            var adult = new Movie { Title = "Arrival 100% Cut_" + Stamp, ImdbId = MovieImdb, ContentRating = "R", LibraryId = MovieLibraryId, AddedAt = Earlier };
            var missing = new Movie { Title = "Arrival Gone " + Stamp, ImdbId = MovieImdb, LibraryId = MovieLibraryId, AddedAt = Later, MissingSince = Later };

            var artist = new Artist { Name = "Radiohead " + Stamp, LibraryId = MusicLibraryId };
            var album = new Album { Title = "OK Computer", ArtistId = artist.Id, LibraryId = MusicLibraryId, AddedAt = Later };
            var track = new Track { Title = "Arrival Song " + Stamp, TrackNumber = 2, AlbumId = album.Id, Artist = "Radiohead", DurationSeconds = 383, LibraryId = MusicLibraryId, AddedAt = Later };

            var laterSeason = new Season { Title = "Season 3", SeasonNumber = 3, TvShowId = show.Id, LibraryId = TvLibraryId, AddedAt = Earlier.AddDays(-1) };
            var firstSeason = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = TvLibraryId, AddedAt = Earlier.AddDays(-1), MissingSince = Later };
            var thirdEpisode = new Episode { Title = "Who Is Alive?", EpisodeNumber = 0, SeasonId = season.Id, LibraryId = TvLibraryId, AddedAt = Earlier.AddDays(-1) };

            Account = new User { Email = $"{Stamp}@example.com", DisplayName = "Andy" };
            Profile = new UserProfile { Name = "Andy " + Stamp, UserId = Account.Id };

            db.AddRange(show, season, laterSeason, firstSeason, oldEpisode, newEpisode, thirdEpisode, movie, adult, missing, artist, album, track, Account, Profile);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            ShowId = show.Id;
            SeasonId = season.Id;
            OldEpisodeId = oldEpisode.Id;
            NewEpisodeId = newEpisode.Id;
            MovieId = movie.Id;
            AdultMovieId = adult.Id;
            MissingMovieId = missing.Id;
            TrackId = track.Id;
            AlbumId = album.Id;
            LaterSeasonId = laterSeason.Id;
            ThirdEpisodeId = thirdEpisode.Id;
        }

        public Guid ThirdEpisodeId { get; private set; }
    }

    private async Task<(VoraDbContext Db, World World)> SeededAsync()
    {
        var db = database.NewContext();
        var world = new World();
        await world.SeedAsync(db);
        return (db, world);
    }

    [Fact]
    public async Task An_episode_found_by_its_id_carries_its_show_and_numbers()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;

        var found = await new PublicMediaQueries(db).FindByExternalIdAsync(ApiExternalIdKind.Tvdb, " " + world.EpisodeTvdb + " ", world.Everything);

        var episode = found.Should().ContainSingle().Subject;
        episode.Id.Should().Be(world.NewEpisodeId);
        episode.Type.Should().Be(ApiMediaType.Episode);
        episode.ShowId.Should().Be(world.ShowId);
        episode.ShowTitle.Should().Be("Severance " + world.Stamp);
        episode.ShowIds.Should().NotBeNull();
        episode.ShowIds?.TmdbId.Should().Be(world.ShowTmdb);
        episode.ShowIds?.ImdbId.Should().Be("tt11280740");
        episode.SeasonNumber.Should().Be(2);
        episode.EpisodeNumber.Should().Be(2);
        episode.EndEpisodeNumber.Should().Be(3);
        episode.LibraryName.Should().Be("Shows " + world.Stamp);
    }

    [Fact]
    public async Task A_lookup_leaves_out_missing_files_and_titles_the_profile_may_not_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var everything = await queries.FindByExternalIdAsync(ApiExternalIdKind.Imdb, world.MovieImdb, world.Everything);
        var limited = await queries.FindByExternalIdAsync(ApiExternalIdKind.Imdb, world.MovieImdb, new MediaAccessFilter
        {
            HasAllLibraryAccess = false,
            AllowedLibraryIds = [world.MovieLibraryId],
            AllowedMovieRatings = ["PG-13"]
        });
        var otherLibrary = await queries.FindByExternalIdAsync(ApiExternalIdKind.Imdb, world.MovieImdb, new MediaAccessFilter
        {
            HasAllLibraryAccess = false,
            AllowedLibraryIds = [world.TvLibraryId]
        });

        everything.Select(m => m.Id).Should().Equal(world.AdultMovieId, world.MovieId);
        limited.Select(m => m.Id).Should().Equal(world.MovieId);
        otherLibrary.Should().BeEmpty();
        limited[0].Year.Should().Be(2016);
        limited[0].Ids.TmdbId.Should().Be("329865");
    }

    [Fact]
    public async Task Search_matches_every_word_takes_like_characters_literally_and_puts_titles_before_songs()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var arrival = (await queries.SearchAsync("arrival " + world.Stamp, world.Everything, new ApiPaging(0, 20))).Items;
        var literal = (await queries.SearchAsync("100% cut_", world.Everything, new ApiPaging(0, 20))).Items;
        var wildcard = (await queries.SearchAsync("%" + world.Stamp, world.Everything, new ApiPaging(0, 20))).Items;
        var second = await queries.SearchAsync("arrival " + world.Stamp, world.Everything, new ApiPaging(1, 1));

        arrival.Select(m => m.Id).Should().Equal(world.MovieId, world.AdultMovieId, world.TrackId);
        second.Total.Should().Be(3);
        second.Offset.Should().Be(1);
        second.Items.Select(m => m.Id).Should().Equal(world.AdultMovieId);
        var song = arrival[^1];
        song.Type.Should().Be(ApiMediaType.Track);
        song.Album.Should().Be("OK Computer");
        song.Artist.Should().Be("Radiohead");
        song.DurationSeconds.Should().Be(383);
        literal.Select(m => m.Id).Should().Contain(world.AdultMovieId).And.NotContain(world.MovieId);
        wildcard.Should().BeEmpty();
    }

    [Fact]
    public async Task Recently_added_is_newest_first_within_the_library_and_type_asked_for()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var all = await queries.RecentlyAddedAsync(world.Everything, null, null, new ApiPaging(0, 10));
        var episodes = await queries.RecentlyAddedAsync(world.Everything, world.TvLibraryId, ApiMediaType.Episode, new ApiPaging(0, 1));
        var songs = await queries.RecentlyAddedAsync(world.Everything, null, ApiMediaType.Track, new ApiPaging(0, 10));
        var page = await queries.RecentlyAddedAsync(world.Everything, null, null, new ApiPaging(1, 2));

        all.Items.Select(m => m.Id).Should().Equal(world.MovieId, world.NewEpisodeId, world.ShowId, world.OldEpisodeId, world.AdultMovieId, world.ThirdEpisodeId);
        episodes.Items.Select(m => m.Id).Should().Equal(world.NewEpisodeId);
        episodes.Total.Should().Be(3);
        songs.Items.Select(m => m.Id).Should().Equal(world.TrackId);
        page.Items.Select(m => m.Id).Should().Equal(world.NewEpisodeId, world.ShowId);
        page.Total.Should().Be(6);
    }

    [Fact]
    public async Task Libraries_count_each_kind_and_the_albums_and_only_what_the_profile_may_see()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var libraries = await queries.GetLibrariesAsync(world.Everything);
        var limited = await queries.GetLibrariesAsync(new MediaAccessFilter
        {
            HasAllLibraryAccess = false,
            AllowedLibraryIds = [world.MovieLibraryId],
            AllowedMovieRatings = ["PG-13"]
        });

        libraries.Select(l => l.Id).Should().BeEquivalentTo([world.TvLibraryId, world.MovieLibraryId, world.MusicLibraryId]);
        var tv = libraries.Single(l => l.Id == world.TvLibraryId);
        tv.Shows.Should().Be(1);
        tv.Seasons.Should().Be(2);
        tv.Episodes.Should().Be(3);
        tv.Movies.Should().Be(0);
        tv.LastAddedAt.Should().Be(Later);
        var movies = libraries.Single(l => l.Id == world.MovieLibraryId);
        movies.Movies.Should().Be(2);
        movies.Type.Should().Be("Movie");
        var music = libraries.Single(l => l.Id == world.MusicLibraryId);
        music.Tracks.Should().Be(1);
        music.Albums.Should().Be(1);
        limited.Should().ContainSingle().Which.Movies.Should().Be(1);
        (await queries.LibraryHasTitlesAsync(world.MusicLibraryId)).Should().BeTrue();
        (await queries.LibraryHasTitlesAsync(Guid.NewGuid())).Should().BeFalse();
    }

    [Fact]
    public async Task Added_since_lists_titles_with_their_season_and_show_and_the_albums()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var tv = await queries.AddedSinceAsync(world.TvLibraryId, Earlier, null);
        var lineage = await queries.AddedSinceAsync(world.TvLibraryId, Earlier, world.NewEpisodeId);
        var music = await queries.AddedSinceAsync(world.MusicLibraryId, Later.AddMinutes(-1), null);
        var movies = await queries.AddedSinceAsync(world.MovieLibraryId, Later.AddMinutes(-1), null);

        tv.Titles.Select(t => t.Id).Should().BeEquivalentTo([world.ShowId, world.SeasonId, world.OldEpisodeId, world.NewEpisodeId]);
        tv.Titles.Single(t => t.Id == world.NewEpisodeId).Should().Be(new AddedTitle(world.NewEpisodeId, ApiMediaType.Episode, world.SeasonId, world.ShowId));
        tv.Titles.Single(t => t.Id == world.SeasonId).Should().Be(new AddedTitle(world.SeasonId, ApiMediaType.Season, null, world.ShowId));
        lineage.Titles.Select(t => t.Id).Should().BeEquivalentTo([world.ShowId, world.SeasonId, world.NewEpisodeId]);
        lineage.Albums.Should().BeEmpty();
        music.Titles.Should().BeEmpty();
        var album = music.Albums.Should().ContainSingle().Subject;
        album.AlbumId.Should().Be(world.AlbumId);
        album.Artist.Should().Be("Radiohead " + world.Stamp);
        album.LibraryName.Should().Be("Music " + world.Stamp);
        movies.Titles.Select(t => t.Id).Should().Equal(world.MovieId);
    }

    [Fact]
    public async Task Getting_by_ids_keeps_the_access_rules_when_given_them()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);
        var ids = new[] { world.MovieId, world.AdultMovieId, world.MovieId };

        var any = await queries.GetAsync(ids);
        var limited = await queries.GetAsync(ids, new MediaAccessFilter { AllowedMovieRatings = ["PG-13"] });

        any.Select(m => m.Id).Should().BeEquivalentTo([world.MovieId, world.AdultMovieId]);
        limited.Select(m => m.Id).Should().Equal(world.MovieId);
    }

    [Fact]
    public async Task A_library_lists_its_titles_a_page_at_a_time_and_none_the_profile_may_not_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var shows = await queries.LibraryItemsAsync(world.TvLibraryId, world.Everything, null, new ApiPaging(0, 10));
        var seasons = await queries.LibraryItemsAsync(world.TvLibraryId, world.Everything, ApiMediaType.Season, new ApiPaging(0, 10));
        var firstMovie = await queries.LibraryItemsAsync(world.MovieLibraryId, world.Everything, null, new ApiPaging(0, 1));
        var secondMovie = await queries.LibraryItemsAsync(world.MovieLibraryId, world.Everything, null, new ApiPaging(1, 1));
        var songs = await queries.LibraryItemsAsync(world.MusicLibraryId, world.Everything, null, new ApiPaging(0, 10));
        var limited = await queries.LibraryItemsAsync(world.MovieLibraryId, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [world.MovieLibraryId], AllowedMovieRatings = ["PG-13"] }, null, new ApiPaging(0, 10));
        var closed = await queries.LibraryItemsAsync(world.TvLibraryId, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [world.MovieLibraryId] }, null, new ApiPaging(0, 10));
        var unknown = await queries.LibraryItemsAsync(Guid.NewGuid(), new MediaAccessFilter { HasAllLibraryAccess = true }, null, new ApiPaging(0, 10));

        shows.Should().NotBeNull();
        shows?.Items.Select(m => m.Id).Should().Equal(world.ShowId);
        seasons?.Items.Select(m => m.Id).Should().BeEquivalentTo([world.SeasonId, world.LaterSeasonId]);
        firstMovie?.Total.Should().Be(2);
        firstMovie?.Items.Should().ContainSingle();
        secondMovie?.Items.Should().ContainSingle();
        new[] { firstMovie?.Items[0].Id, secondMovie?.Items[0].Id }.Should().BeEquivalentTo(new Guid?[] { world.MovieId, world.AdultMovieId });
        songs?.Items.Select(m => m.Id).Should().Equal(world.TrackId);
        limited?.Items.Select(m => m.Id).Should().Equal(world.MovieId);
        limited?.Total.Should().Be(1);
        closed.Should().BeNull();
        unknown.Should().BeNull();
    }

    [Fact]
    public async Task A_show_lists_its_seasons_and_a_season_its_episodes_in_order()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var queries = new PublicMediaQueries(db);

        var seasons = await queries.ChildrenAsync(world.ShowId, world.Everything);
        var episodes = await queries.ChildrenAsync(world.SeasonId, world.Everything);
        var movie = await queries.ChildrenAsync(world.MovieId, world.Everything);
        var closed = await queries.ChildrenAsync(world.ShowId, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [world.MovieLibraryId] });
        var unknown = await queries.ChildrenAsync(Guid.NewGuid(), world.Everything);

        seasons?.Select(m => m.Id).Should().Equal(world.SeasonId, world.LaterSeasonId);
        episodes?.Select(m => m.Id).Should().Equal(world.ThirdEpisodeId, world.OldEpisodeId, world.NewEpisodeId);
        movie.Should().NotBeNull().And.BeEmpty();
        closed.Should().BeNull();
        unknown.Should().BeNull();
    }

    [Fact]
    public async Task Watch_state_is_the_profiles_own_and_counts_episodes_for_a_show_or_season()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;
        var played = new DateTime(2026, 12, 21, 20, 0, 0, DateTimeKind.Utc);
        db.AddRange(
            new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.OldEpisodeId, IsPlayed = true, LastPlayedAt = played },
            new UserMediaState { ProfileId = world.Profile.Id, MediaItemId = world.NewEpisodeId, ResumePositionSeconds = 120, LastPlayedAt = played.AddHours(1) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var queries = new PublicMediaQueries(db);

        var episode = await queries.WatchStateAsync(world.Profile.Id, world.NewEpisodeId, world.Everything);
        var season = await queries.WatchStateAsync(world.Profile.Id, world.SeasonId, world.Everything);
        var show = await queries.WatchStateAsync(world.Profile.Id, world.ShowId, world.Everything);
        var someoneElse = await queries.WatchStateAsync(Guid.NewGuid(), world.OldEpisodeId, world.Everything);
        var closed = await queries.WatchStateAsync(world.Profile.Id, world.OldEpisodeId, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [world.MovieLibraryId] });

        episode.Should().NotBeNull();
        episode?.IsWatched.Should().BeFalse();
        episode?.PositionSeconds.Should().Be(120);
        episode?.LastPlayedAt.Should().Be(played.AddHours(1));
        season?.WatchedEpisodes.Should().Be(1);
        season?.TotalEpisodes.Should().Be(3);
        season?.IsWatched.Should().BeFalse();
        show?.TotalEpisodes.Should().Be(3);
        show?.LastPlayedAt.Should().Be(played.AddHours(1));
        someoneElse?.IsWatched.Should().BeFalse();
        someoneElse?.LastPlayedAt.Should().BeNull();
        closed.Should().BeNull();
    }

    [Fact]
    public async Task Profiles_are_listed_with_their_account()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var (db, world) = await SeededAsync();
        await using var _ = db;

        var profiles = await new PublicMediaQueries(db).GetProfilesAsync();

        var mine = profiles.Should().ContainSingle(p => p.Id == world.Profile.Id).Subject;
        mine.Name.Should().Be("Andy " + world.Stamp);
        mine.AccountId.Should().Be(world.Account.Id);
        mine.AccountName.Should().Be("Andy");
    }
}
