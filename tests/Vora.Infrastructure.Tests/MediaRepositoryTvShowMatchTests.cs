using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Media;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Xunit;

namespace Vora.Infrastructure.Tests;

public class MediaRepositoryTvShowMatchTests
{
    private static VoraDbContext NewContext() =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseInMemoryDatabase("tvshow-match-" + Guid.NewGuid().ToString("N"))
            .Options);

    private static Guid AddShow(VoraDbContext db, Guid libraryId, string title, int year)
    {
        var show = new TvShow
        {
            Id = Guid.NewGuid(),
            Title = title,
            LibraryId = libraryId,
            ReleaseDate = new DateOnly(year, 1, 1)
        };
        db.Set<TvShow>().Add(show);
        db.SaveChanges();
        return show.Id;
    }

    [Fact]
    public async Task Matches_a_show_whose_stored_title_gained_a_year_suffix()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var showId = AddShow(db, libraryId, "Doctor Who (2005)", 2005);

        var match = await repo.GetTvShowIdByTitleAndYearAsync("Doctor Who", 2005, libraryId);

        Assert.Equal(showId, match);
    }

    [Fact]
    public async Task Disambiguates_two_same_titled_shows_by_year()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var classicId = AddShow(db, libraryId, "Doctor Who (2005)", 2005);
        var revivalId = AddShow(db, libraryId, "Doctor Who (2023)", 2023);

        Assert.Equal(classicId, await repo.GetTvShowIdByTitleAndYearAsync("Doctor Who", 2005, libraryId));
        Assert.Equal(revivalId, await repo.GetTvShowIdByTitleAndYearAsync("Doctor Who", 2023, libraryId));
    }

    [Fact]
    public async Task Returns_null_when_the_title_is_ambiguous_and_no_year_is_given()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        AddShow(db, libraryId, "Doctor Who (2005)", 2005);
        AddShow(db, libraryId, "Doctor Who (2023)", 2023);

        Assert.Null(await repo.GetTvShowIdByTitleAndYearAsync("Doctor Who", null, libraryId));
    }

    [Fact]
    public async Task Does_not_match_a_reboot_scanned_with_a_different_year()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        AddShow(db, libraryId, "The Powerpuff Girls", 1998);

        var match = await repo.GetTvShowIdByTitleAndYearAsync("The Powerpuff Girls", 2016, libraryId);

        Assert.Null(match);
    }

    [Fact]
    public async Task Does_not_match_a_show_in_a_different_library()
    {
        using var db = NewContext();
        var libraryA = Guid.NewGuid();
        var libraryB = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        AddShow(db, libraryA, "Doctor Who (2005)", 2005);

        Assert.Null(await repo.GetTvShowIdByTitleAndYearAsync("Doctor Who", 2005, libraryB));
    }

    private static string TvPath(params string[] parts) => Path.Combine([Path.DirectorySeparatorChar + "tv", .. parts]);

    private static void AddEpisodeFile(VoraDbContext db, Guid libraryId, Guid showId, string filePath)
    {
        var season = new Season { Id = Guid.NewGuid(), Title = "Season 1", SeasonNumber = 1, TvShowId = showId, LibraryId = libraryId };
        var episode = new Episode { Id = Guid.NewGuid(), Title = "Pilot", LibraryId = libraryId, SeasonId = season.Id, EpisodeNumber = 1 };
        episode.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = filePath, MediaItemId = episode.Id });
        db.Set<Season>().Add(season);
        db.Set<Episode>().Add(episode);
        db.SaveChanges();
    }

    [Fact]
    public async Task Finds_the_show_whose_episodes_are_in_a_folder_whatever_its_title()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var showId = AddShow(db, libraryId, "The Walking Dead: The Ones Who Live", 2024);
        AddEpisodeFile(db, libraryId, showId, TvPath("The Walking Dead - Rick & Michonne", "Season 01", "S01E01 - Years.mkv"));

        Assert.Equal(showId, await repo.GetTvShowIdByFolderAsync(libraryId, TvPath("The Walking Dead - Rick & Michonne")));
    }

    [Fact]
    public async Task A_folder_whose_name_starts_another_shows_folder_is_not_that_show()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var revival = AddShow(db, libraryId, "Scrubs", 2026);
        var original = AddShow(db, libraryId, "Scrubs", 2001);
        AddEpisodeFile(db, libraryId, revival, TvPath("Scrubs (2026)", "Season 01", "S01E01 - My Return.mkv"));
        AddEpisodeFile(db, libraryId, original, TvPath("Scrubs", "Season 01", "S01E01 - My First Day.mkv"));

        Assert.Equal(original, await repo.GetTvShowIdByFolderAsync(libraryId, TvPath("Scrubs")));
        Assert.Equal(revival, await repo.GetTvShowIdByFolderAsync(libraryId, TvPath("Scrubs (2026)") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public async Task A_folder_holding_two_shows_or_none_names_no_show()
    {
        using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var repo = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var first = AddShow(db, libraryId, "The Powerpuff Girls", 1998);
        var second = AddShow(db, libraryId, "The Powerpuff Girls", 2016);
        AddEpisodeFile(db, libraryId, first, TvPath("Powerpuff", "1998", "S01E01 - Octopus.mkv"));
        AddEpisodeFile(db, libraryId, second, TvPath("Powerpuff", "2016", "S01E01 - Man Up.mkv"));

        Assert.Null(await repo.GetTvShowIdByFolderAsync(libraryId, TvPath("Powerpuff")));
        Assert.Null(await repo.GetTvShowIdByFolderAsync(libraryId, TvPath("Lioness")));
        Assert.Null(await repo.GetTvShowIdByFolderAsync(Guid.NewGuid(), TvPath("Powerpuff", "1998")));
    }
}
