using Vora.Application.Media;
using Vora.Application.Media.Related;
using Vora.Application.Settings;
using Vora.Domain.Entities.Ai;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRelatedTitlesTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];

    private MediaLibrary Library(LibraryType type) =>
        new() { Name = $"{type} {_tag}", Type = type, FolderPaths = new List<string> { $"/{type}/{_tag}" } };

    private Movie Film(MediaLibrary library, string title, int year = 2000, string? rating = "PG", params Genre[] genres) =>
        new() { Title = title, LibraryId = library.Id, ReleaseDate = new DateOnly(year, 1, 1), ContentRating = rating, Genres = [.. genres] };

    private Genre Genre(string name) => new() { Id = 1000000 + Random.Shared.Next(9999999), Name = $"{name} {_tag}" };

    private static RelatedTitlesManager Manager(VoraDbContext db)
    {
        var calendar = Substitute.For<IServerCalendar>();
        calendar.TodayAsync().Returns(new DateOnly(2026, 6, 15));
        return new RelatedTitlesManager(new RelatedTitlesRepository(db), calendar);
    }

    private static MediaItemEmbedding Embedded(MediaItem item, float x, float y, string? model = null)
    {
        var vector = new float[1536];
        vector[0] = x;
        vector[1] = y;
        return new MediaItemEmbedding { MediaItemId = item.Id, Embedding = new Pgvector.Vector(vector), Model = model };
    }

    [Fact]
    public async Task The_automatic_collection_leads_and_hidden_or_out_of_season_ones_are_left_out()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library(LibraryType.Movie);
        var one = Film(library, "One", 2001);
        var two = Film(library, "Two", 2003);
        var other = Film(library, "Other", 1990);
        db.AddRange(library, one, two, other,
            new Collection { Title = "A mine", LibraryId = library.Id, Items = [one, other] },
            new Collection { Title = "Automatic", LibraryId = library.Id, SystemGenerated = true, DefaultSort = CollectionSortOrder.ReleaseDateAsc, Items = [one, two] },
            new Collection { Title = "Hidden", Hidden = true, Items = [one, other] },
            new Collection { Title = "Christmas", VisibleStartDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), VisibleEndDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), Items = [one, other] });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var rows = await Manager(db).GetRowsAsync(one.Id, Guid.NewGuid(), MediaAccessFilter.Everything);

        rows.Select(r => r.Title).Should().Equal("More in Automatic", "More in A mine");
        rows[0].Items.Select(i => i.Id).Should().Equal(two.Id);
    }

    [Fact]
    public async Task A_library_that_turned_automatic_collections_off_gets_none_here()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library(LibraryType.Movie);
        library.MinimumCollectionSize = 0;
        var one = Film(library, "One");
        db.AddRange(library, one, new Collection { Title = "Automatic", LibraryId = library.Id, SystemGenerated = true, Items = [one, Film(library, "Two")] });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await Manager(db).GetRowsAsync(one.Id, null, MediaAccessFilter.Everything)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_restricted_viewer_is_shown_nothing_they_cannot_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var family = Library(LibraryType.Movie);
        var grownUp = Library(LibraryType.Movie);
        var genre = Genre("Adventure");
        var current = Film(family, "Current", genres: genre);
        var allowed = Film(family, "Allowed", genres: genre);
        var alsoAllowed = Film(family, "Also allowed", genres: genre);
        var ratedOut = Film(family, "Rated R", rating: "R", genres: genre);
        var elsewhere = Film(grownUp, "Elsewhere", genres: genre);
        var trashed = Film(family, "Trashed", genres: genre);
        trashed.MissingSince = DateTime.UtcNow;
        db.AddRange(family, grownUp, current, allowed, alsoAllowed, ratedOut, elsewhere, trashed,
            new Collection { Title = "Mixed", Items = [current, allowed, ratedOut, elsewhere, trashed] },
            new Collection { Title = "Grown up", LibraryId = grownUp.Id, Items = [current, alsoAllowed] });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var child = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [family.Id], AllowedMovieRatings = ["G", "PG"] };

        var rows = await Manager(db).GetRowsAsync(current.Id, null, child);

        rows.Select(r => r.Title).Should().Equal("More in Mixed", "Similar Movies");
        rows[0].Items.Select(i => i.Id).Should().Equal(allowed.Id);
        rows[1].Items.Select(i => i.Id).Should().Equal(alsoAllowed.Id);
    }

    [Fact]
    public async Task Similar_titles_are_the_nearest_by_the_same_model_and_of_the_same_kind()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var movies = Library(LibraryType.Movie);
        var shows = Library(LibraryType.TvShow);
        var genre = Genre("Drama");
        var current = Film(movies, "Current", genres: genre);
        var near = Film(movies, "Near");
        var nearest = Film(movies, "Nearest");
        var far = Film(movies, "Far", genres: genre);
        var otherModel = Film(movies, "Other model");
        var show = new TvShow { Title = "Show", LibraryId = shows.Id };
        db.AddRange(movies, shows, current, near, nearest, far, otherModel, show,
            Embedded(current, 1, 0), Embedded(near, 1, 0.5f), Embedded(nearest, 1, 0.1f), Embedded(far, 0, 1),
            Embedded(otherModel, 1, 0, "another-model"), Embedded(show, 1, 0));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var row = (await Manager(db).GetRowsAsync(current.Id, null, MediaAccessFilter.Everything)).Should().ContainSingle().Subject;

        row.Items.Select(i => i.Id).Should().Equal(nearest.Id, near.Id);
    }

    [Fact]
    public async Task Without_embeddings_similar_titles_share_the_most_genres()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library(LibraryType.Movie);
        var (crime, drama, comedy) = (Genre("Crime"), Genre("Drama"), Genre("Comedy"));
        var current = Film(library, "Current", genres: [crime, drama]);
        var both = Film(library, "Both", genres: [crime, drama]);
        var one = Film(library, "One", genres: crime);
        one.ThirdPartyRating1 = 9;
        db.AddRange(library, current, both, one, Film(library, "None", genres: comedy));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var row = (await Manager(db).GetRowsAsync(current.Id, null, MediaAccessFilter.Everything)).Should().ContainSingle().Subject;

        row.Items.Select(i => i.Id).Should().Equal(both.Id, one.Id);
    }

    [Fact]
    public async Task An_episode_a_season_and_their_show_all_get_the_shows_rows()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library(LibraryType.TvShow);
        var genre = Genre("Crime");
        var show = new TvShow { Title = "Show", LibraryId = library.Id, Genres = [genre] };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id };
        var episode = new Episode { Title = "Pilot", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = library.Id };
        var spinOff = new TvShow { Title = "Spin-off", LibraryId = library.Id };
        var alike = new TvShow { Title = "Alike", LibraryId = library.Id, Genres = [genre] };
        db.AddRange(library, show, season, episode, spinOff, alike, new Collection { Title = "Universe", Items = [show, spinOff] });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        foreach (var id in new[] { show.Id, season.Id, episode.Id })
        {
            var rows = await Manager(db).GetRowsAsync(id, Guid.NewGuid(), MediaAccessFilter.Everything);
            rows.Select(r => r.Title).Should().Equal("More in Universe", "Similar Shows");
            rows.Select(r => r.Items.Single().Id).Should().Equal(spinOff.Id, alike.Id);
        }

        var lists = await Manager(db).GetUpNextListsAsync(episode.Id, [], includeShows: true, MediaAccessFilter.Everything);
        lists.SelectMany(l => l.Items).Should().OnlyContain(i => i.Type == "TvShow").And.HaveCount(2);
    }
}
