using Microsoft.EntityFrameworkCore;
using Vora.Application.Libraries.ViewModels;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresTitleTrailerTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task A_row_item_names_the_trailer_its_title_page_plays()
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
        var finalTrailer = new MediaExtra { Title = "Final trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = arrival.Id };
        var showTrailer = new MediaExtra { Title = "Official trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = shogun.Id };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, arrival, heat, shogun, season, episode, finalTrailer, showTrailer);
            seed.AddRange(
                new MediaExtra { Title = "Teaser", ExtraType = MediaExtraType.Trailer, MediaItemId = arrival.Id },
                new MediaExtra { Title = "A featurette", ExtraType = MediaExtraType.Featurette, MediaItemId = arrival.Id },
                new MediaExtra { Title = "Behind the scenes", ExtraType = MediaExtraType.BehindTheScenes, MediaItemId = heat.Id });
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
    }
}
