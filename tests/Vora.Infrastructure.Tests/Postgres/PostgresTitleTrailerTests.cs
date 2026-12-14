using Microsoft.EntityFrameworkCore;
using Vora.Application.Libraries.ViewModels;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresTitleTrailerTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Shogun(
        Guid LibraryId, Guid ProfileId,
        Guid Show, Guid FirstSeason, Guid FirstEpisode, Guid FirstFinale,
        Guid SecondSeason, Guid SecondEpisode, Guid ThirdSeason, Guid ThirdEpisode,
        Guid ShowTrailer, Guid FirstSeasonTrailer, Guid SecondSeasonTrailer);

    private async Task<Shogun> SeedAsync(bool showHasTrailer = true)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var library = new MediaLibrary { Name = "Library " + tag, Type = LibraryType.TvShow, FolderPaths = ["/media/" + tag] };
        var user = new User { Email = $"{tag}@example.com", DisplayName = tag };
        var profile = new UserProfile { Name = "Viewer", UserId = user.Id };
        var show = new TvShow { Title = "Shōgun " + tag, LibraryId = library.Id };
        var first = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id };
        var firstEpisode = new Episode { Title = "Anjin", EpisodeNumber = 1, SeasonId = first.Id, LibraryId = library.Id };
        var firstFinale = new Episode { Title = "A Dream of a Dream", EpisodeNumber = 2, SeasonId = first.Id, LibraryId = library.Id };
        var second = new Season { Title = "Season 2", SeasonNumber = 2, TvShowId = show.Id, LibraryId = library.Id };
        var secondEpisode = new Episode { Title = "The Return", EpisodeNumber = 1, SeasonId = second.Id, LibraryId = library.Id };
        var third = new Season { Title = "Season 3", SeasonNumber = 3, TvShowId = show.Id, LibraryId = library.Id };
        var thirdEpisode = new Episode { Title = "The Voyage", EpisodeNumber = 1, SeasonId = third.Id, LibraryId = library.Id };
        var showTrailer = new MediaExtra { Title = "Official trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = show.Id };
        var firstTrailer = new MediaExtra { Title = "Season 1 trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = first.Id };
        var secondTrailer = new MediaExtra { Title = "Season 2 trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = second.Id };
        await using var seed = database.NewContext();
        seed.AddRange(library, user, profile, show, first, firstEpisode, firstFinale, second, secondEpisode, third, thirdEpisode, firstTrailer, secondTrailer);
        if (showHasTrailer) seed.Add(showTrailer);
        seed.Add(new MediaExtra { Title = "Season 2 featurette", ExtraType = MediaExtraType.Featurette, MediaItemId = second.Id });
        await seed.SaveChangesAsync(Ct);
        return new Shogun(library.Id, profile.Id, show.Id, first.Id, firstEpisode.Id, firstFinale.Id,
            second.Id, secondEpisode.Id, third.Id, thirdEpisode.Id, showTrailer.Id, firstTrailer.Id, secondTrailer.Id);
    }

    private async Task WatchAsync(Guid profileId, Guid episodeId, bool played = true, double resume = 0)
    {
        await using var db = database.NewContext();
        db.Add(new UserMediaState { ProfileId = profileId, MediaItemId = episodeId, IsPlayed = played, ResumePositionSeconds = resume });
        await db.SaveChangesAsync(Ct);
    }

    private async Task<Dictionary<Guid, Guid?>> TrailersAsync(Guid libraryId, Guid? profileId)
    {
        await using var db = database.NewContext();
        return await db.MediaItems.AsNoTracking()
            .Where(item => item.LibraryId == libraryId)
            .Select(LibraryItemVM.ProjectionFor(profileId, db.UserMediaStates, db.UserMediaRatings))
            .ToDictionaryAsync(item => item.Id, item => item.TrailerId, Ct);
    }

    [Fact]
    public async Task A_movie_names_its_own_first_trailer_and_one_without_a_trailer_names_none()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var library = new MediaLibrary { Name = "Library " + tag, Type = LibraryType.Movie, FolderPaths = ["/media/" + tag] };
        var arrival = new Movie { Title = "Arrival " + tag, LibraryId = library.Id };
        var heat = new Movie { Title = "Heat " + tag, LibraryId = library.Id };
        var finalTrailer = new MediaExtra { Title = "Final trailer", ExtraType = MediaExtraType.Trailer, MediaItemId = arrival.Id };
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, arrival, heat, finalTrailer);
            seed.AddRange(
                new MediaExtra { Title = "Teaser", ExtraType = MediaExtraType.Trailer, MediaItemId = arrival.Id },
                new MediaExtra { Title = "A featurette", ExtraType = MediaExtraType.Featurette, MediaItemId = arrival.Id },
                new MediaExtra { Title = "Behind the scenes", ExtraType = MediaExtraType.BehindTheScenes, MediaItemId = heat.Id });
            await seed.SaveChangesAsync(Ct);
        }

        var items = await TrailersAsync(library.Id, null);

        items[arrival.Id].Should().Be(finalTrailer.Id);
        items[heat.Id].Should().BeNull();
    }

    [Fact]
    public async Task Before_the_viewer_reaches_a_season_its_tiles_name_the_show_s_trailer()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shogun = await SeedAsync();

        foreach (var profileId in new Guid?[] { shogun.ProfileId, null })
        {
            var items = await TrailersAsync(shogun.LibraryId, profileId);

            items[shogun.Show].Should().Be(shogun.ShowTrailer);
            items[shogun.FirstSeason].Should().Be(shogun.ShowTrailer);
            items[shogun.FirstEpisode].Should().Be(shogun.ShowTrailer);
            items[shogun.SecondSeason].Should().Be(shogun.ShowTrailer, "a season's own trailer can spoil the seasons before it");
            items[shogun.SecondEpisode].Should().Be(shogun.ShowTrailer);
        }
    }

    [Fact]
    public async Task A_show_without_a_trailer_lends_season_one_its_own_but_never_a_later_season_before_it_is_reached()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shogun = await SeedAsync(showHasTrailer: false);

        var items = await TrailersAsync(shogun.LibraryId, shogun.ProfileId);

        items[shogun.Show].Should().BeNull();
        items[shogun.FirstSeason].Should().Be(shogun.FirstSeasonTrailer);
        items[shogun.FirstEpisode].Should().Be(shogun.FirstSeasonTrailer);
        items[shogun.SecondSeason].Should().BeNull();
        items[shogun.SecondEpisode].Should().BeNull();
    }

    [Fact]
    public async Task Finishing_the_season_before_reaches_the_next_and_its_trailer_takes_over()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shogun = await SeedAsync();
        await WatchAsync(shogun.ProfileId, shogun.FirstEpisode);

        var partWay = await TrailersAsync(shogun.LibraryId, shogun.ProfileId);
        partWay[shogun.FirstSeason].Should().Be(shogun.FirstSeasonTrailer);
        partWay[shogun.SecondSeason].Should().Be(shogun.ShowTrailer, "Season 1's finale is still unwatched");

        await WatchAsync(shogun.ProfileId, shogun.FirstFinale);
        var finished = await TrailersAsync(shogun.LibraryId, shogun.ProfileId);

        finished[shogun.SecondSeason].Should().Be(shogun.SecondSeasonTrailer);
        finished[shogun.SecondEpisode].Should().Be(shogun.SecondSeasonTrailer);
        finished[shogun.ThirdSeason].Should().Be(shogun.ShowTrailer, "Season 3 is not reached and has no trailer of its own anyway");
        (await TrailersAsync(shogun.LibraryId, null))[shogun.SecondSeason].Should().Be(shogun.ShowTrailer, "with no profile nothing is reached");
    }

    [Fact]
    public async Task Starting_a_later_season_reaches_every_season_before_it_and_a_reached_season_without_a_trailer_falls_back_to_the_show_s()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var shogun = await SeedAsync();
        await WatchAsync(shogun.ProfileId, shogun.ThirdEpisode, played: false, resume: 600);

        var items = await TrailersAsync(shogun.LibraryId, shogun.ProfileId);

        items[shogun.FirstSeason].Should().Be(shogun.FirstSeasonTrailer);
        items[shogun.SecondSeason].Should().Be(shogun.SecondSeasonTrailer);
        items[shogun.ThirdSeason].Should().Be(shogun.ShowTrailer);
        items[shogun.ThirdEpisode].Should().Be(shogun.ShowTrailer);
        items[shogun.Show].Should().Be(shogun.ShowTrailer);
    }
}
