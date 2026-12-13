using Microsoft.EntityFrameworkCore;
using Vora.Application.Libraries.ViewModels;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresTitleTrailerTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task A_row_item_names_its_own_trailer_and_a_season_or_episode_its_season_s_else_its_show_s()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        var library = new MediaLibrary { Name = "Library " + tag, Type = LibraryType.Movie, FolderPaths = ["/media/" + tag] };
        var arrival = new Movie { Title = "Arrival " + tag, LibraryId = library.Id };
        var heat = new Movie { Title = "Heat " + tag, LibraryId = library.Id };
        var shogun = new TvShow { Title = "Shōgun " + tag, LibraryId = library.Id };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = shogun.Id, LibraryId = library.Id };
        var episode = new Episode { Title = "Anjin", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = library.Id };
        var secondSeason = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = shogun.Id, LibraryId = library.Id };
        var secondSeasonEpisode = new Episode { Title = "The Return", EpisodeNumber = 1, SeasonId = secondSeason.Id, LibraryId = library.Id };
        var finalTrailer = new MediaExtra { Title = "Final trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = arrival.Id };
        var showTrailer = new MediaExtra { Title = "Official trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = shogun.Id };
        var secondSeasonTrailer = new MediaExtra { Title = "Season 2 trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = secondSeason.Id };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, arrival, heat, shogun, season, episode, secondSeason, secondSeasonEpisode, finalTrailer, showTrailer, secondSeasonTrailer);
            seed.AddRange(
                new MediaExtra { Title = "Teaser", ExtraType = MediaExtraType.Trailer, MediaItemId = arrival.Id },
                new MediaExtra { Title = "A featurette", ExtraType = MediaExtraType.Featurette, MediaItemId = arrival.Id },
                new MediaExtra { Title = "Behind the scenes", ExtraType = MediaExtraType.BehindTheScenes, MediaItemId = heat.Id },
                new MediaExtra { Title = "Season 1 featurette", ExtraType = MediaExtraType.Featurette, MediaItemId = season.Id });
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var items = await db.MediaItems.AsNoTracking()
            .Where(item => item.LibraryId == library.Id)
            .Select(LibraryItemVM.ProjectionFor(null, db.UserMediaStates, db.UserMediaRatings))
            .ToDictionaryAsync(item => item.Id, item => item.TrailerId, cancellationToken);

        items[arrival.Id].Should().Be(finalTrailer.Id);
        items[heat.Id].Should().BeNull();
        items[shogun.Id].Should().Be(showTrailer.Id);
        items[season.Id].Should().Be(showTrailer.Id);
        items[episode.Id].Should().Be(showTrailer.Id);
        items[secondSeason.Id].Should().Be(secondSeasonTrailer.Id);
        items[secondSeasonEpisode.Id].Should().Be(secondSeasonTrailer.Id);
    }
}
