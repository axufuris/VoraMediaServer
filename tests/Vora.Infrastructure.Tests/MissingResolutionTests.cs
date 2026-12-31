using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public class MissingResolutionTests
{
    private static readonly DateTime Earlier = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime BeforeSizes = PartResolution.SizesStoredSince.AddMonths(-2);

    private static VoraDbContext NewContext() =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseInMemoryDatabase("missing-resolution-" + Guid.NewGuid().ToString("N"))
            .Options);

    private static MediaRepository Repository(VoraDbContext db) => new(NullLogger<MediaRepository>.Instance, db);

    private static MediaPart Part(string path, int? width, int? height, string? resolution = null, string? edition = null, DateTime? analyzedAt = null, string codec = "hevc") => new()
    {
        FilePath = path,
        Resolution = resolution,
        Edition = edition,
        LastAnalyzedAt = analyzedAt ?? Earlier,
        VideoTracks = [new MediaVideoTrack { Codec = codec, Width = width, Height = height, IsDefault = true }]
    };

    private static async Task<Movie> AddAsync(VoraDbContext db, DateTime? drawnAt, params MediaPart[] parts)
    {
        var movie = new Movie { Title = "Soulm8te", LibraryId = Guid.NewGuid(), LastOverlayGeneratedAt = drawnAt, MediaParts = parts.ToList() };
        db.MediaItems.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        return movie;
    }

    private static Task<MediaItem> ReadAsync(VoraDbContext db, Guid id) =>
        db.MediaItems.AsNoTracking().Include(m => m.MediaParts).SingleAsync(m => m.Id == id, TestContext.Current.CancellationToken);

    private static async Task<ProfileTitlePlaybackChoice> RememberAsync(VoraDbContext db, Guid titleId, int height, string? edition = null)
    {
        var choice = new ProfileTitlePlaybackChoice
        {
            ProfileId = Guid.NewGuid(), DeviceId = "tv", TitleId = titleId,
            RemembersVersion = true, VersionHeight = height, Edition = edition, VideoCodec = "hevc"
        };
        db.ProfileTitlePlaybackChoices.Add(choice);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        return choice;
    }

    private static Task<ProfileTitlePlaybackChoice> ReadChoiceAsync(VoraDbContext db, ProfileTitlePlaybackChoice choice) =>
        db.ProfileTitlePlaybackChoices.AsNoTracking().SingleAsync(c => c.ProfileId == choice.ProfileId, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_measured_file_gets_its_resolution_and_its_poster_is_redrawn_once()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te (2026).mp4", 3840, 2160));
        var repo = Repository(db);

        var first = await repo.FillInMissingResolutionsAsync();
        var second = await repo.FillInMissingResolutionsAsync();

        first.Labelled.Values.Should().Equal("2160p");
        first.LibrariesToRedraw.Should().Equal(movie.LibraryId);
        second.Labelled.Should().BeEmpty();
        second.LibrariesToRedraw.Should().BeEmpty();
        var stored = await ReadAsync(db, movie.Id);
        stored.MediaParts.Single().Resolution.Should().Be("2160p");
        stored.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_small_picture_is_labelled_so_it_is_not_read_again()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, null, Part("/m/Soulm8te (2026).mp4", 320, 240));
        var repo = Repository(db);

        (await repo.FillInMissingResolutionsAsync()).Labelled.Should().HaveCount(1);
        (await repo.FillInMissingResolutionsAsync()).Labelled.Should().BeEmpty();
        (await ReadAsync(db, movie.Id)).MediaParts.Single().Resolution.Should().Be("240p");
    }

    [Fact]
    public async Task A_title_never_overlaid_redraws_nothing()
    {
        await using var db = NewContext();
        await AddAsync(db, null, Part("/m/Soulm8te (2026).mp4", 1920, 1080));

        var filledIn = await Repository(db).FillInMissingResolutionsAsync();

        filledIn.Labelled.Should().HaveCount(1);
        filledIn.LibrariesToRedraw.Should().BeEmpty();
    }

    [Fact]
    public async Task A_file_analyzed_before_sizes_were_stored_is_sent_back_to_analysis_once()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te (2026).mp4", null, null, analyzedAt: BeforeSizes));
        var repo = Repository(db);

        var first = await repo.FillInMissingResolutionsAsync();
        var second = await repo.FillInMissingResolutionsAsync();

        first.Unmeasured.Should().Be(1);
        second.Unmeasured.Should().Be(0);
        var stored = await ReadAsync(db, movie.Id);
        stored.MediaParts.Single().LastAnalyzedAt.Should().BeNull();
        stored.LastOverlayGeneratedAt.Should().Be(Earlier);
    }

    [Fact]
    public async Task A_file_analyzed_since_sizes_were_stored_is_not_analyzed_again()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te (2026).mp4", null, null));

        var filledIn = await Repository(db).FillInMissingResolutionsAsync();

        filledIn.Unmeasured.Should().Be(0);
        (await ReadAsync(db, movie.Id)).MediaParts.Single().LastAnalyzedAt.Should().Be(Earlier);
    }

    [Fact]
    public async Task A_cover_image_alone_is_left_alone()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te (2026).mp4", 3000, 3000, analyzedAt: BeforeSizes, codec: "mjpeg"));

        var filledIn = await Repository(db).FillInMissingResolutionsAsync();

        filledIn.Labelled.Should().BeEmpty();
        filledIn.Unmeasured.Should().Be(0);
        var stored = await ReadAsync(db, movie.Id);
        stored.MediaParts.Single().Resolution.Should().BeNull();
        stored.MediaParts.Single().LastAnalyzedAt.Should().Be(BeforeSizes);
    }

    [Fact]
    public async Task Only_the_files_asked_about_are_labelled()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Soulm8te.mp4", 1920, 1080), Part("/m/Soulm8te IMAX.mp4", 3840, 2160));
        var asked = (await ReadAsync(db, movie.Id)).MediaParts.Single(p => p.FilePath.Contains("IMAX")).Id;

        var filledIn = await Repository(db).FillInMissingResolutionsAsync([asked]);

        filledIn.Labelled.Should().ContainSingle().Which.Key.Should().Be(asked);
        (await ReadAsync(db, movie.Id)).MediaParts.Select(p => p.Resolution).Should().BeEquivalentTo([null, "2160p"]);
    }

    [Fact]
    public async Task The_edition_follows_the_best_file_once_it_has_a_resolution()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier,
            Part("/m/Dune 1080p.mkv", 1920, 1080, "1080p"),
            Part("/m/Dune {edition-IMAX}.mkv", 3840, 2160, edition: "IMAX"));

        await Repository(db).FillInMissingResolutionsAsync();

        (await ReadAsync(db, movie.Id)).Edition.Should().Be("IMAX");
    }

    [Fact]
    public async Task A_version_remembered_before_it_had_a_resolution_follows_its_file()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier,
            Part("/m/Dune 1080p.mkv", 1920, 1080, "1080p"),
            Part("/m/Dune {edition-IMAX}.mkv", 3840, 2160, edition: "IMAX"));
        var choice = await RememberAsync(db, movie.Id, 480, "IMAX");

        await Repository(db).FillInMissingResolutionsAsync();

        (await ReadChoiceAsync(db, choice)).VersionHeight.Should().Be(2160);
    }

    [Fact]
    public async Task A_remembered_episode_version_follows_its_file_through_the_show()
    {
        await using var db = NewContext();
        var libraryId = Guid.NewGuid();
        var show = new TvShow { Title = "Severance", LibraryId = libraryId };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = libraryId };
        var episode = new Episode { Title = "Good News About Hell", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = libraryId, MediaParts = [Part("/tv/Severance/S01E01.mkv", 3840, 2160)] };
        db.AddRange(show, season, episode);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        var choice = await RememberAsync(db, show.Id, 480);

        await Repository(db).FillInMissingResolutionsAsync();

        (await ReadChoiceAsync(db, choice)).VersionHeight.Should().Be(2160);
    }

    [Fact]
    public async Task A_remembered_480p_version_stays_when_the_title_has_a_480p_file()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier,
            Part("/m/Dune 480p.mkv", 720, 480, "480p"),
            Part("/m/Dune.mkv", 3840, 2160));
        var choice = await RememberAsync(db, movie.Id, 480);

        await Repository(db).FillInMissingResolutionsAsync();

        (await ReadChoiceAsync(db, choice)).VersionHeight.Should().Be(480);
    }

    [Fact]
    public async Task A_remembered_version_two_files_could_be_is_left_alone()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Dune.mkv", 3840, 2160), Part("/m/Dune copy.mkv", 1920, 1080));
        var choice = await RememberAsync(db, movie.Id, 480);

        await Repository(db).FillInMissingResolutionsAsync();

        (await ReadChoiceAsync(db, choice)).VersionHeight.Should().Be(480);
    }

    [Fact]
    public async Task Duplicates_ignored_before_they_had_a_resolution_stay_ignored()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Dune.mkv", 1920, 1080), Part("/m/Dune copy.mkv", 1920, 1080));
        var ignoredAt = new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc);
        db.MediaDedupeIgnoredGroups.Add(new MediaDedupeIgnoredGroup { MediaItemId = movie.Id, Resolution = MediaDedupeManager.UnknownResolution, IgnoredAt = ignoredAt, Note = "both cuts" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await Repository(db).FillInMissingResolutionsAsync();

        var groups = await db.MediaDedupeIgnoredGroups.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        groups.Should().ContainSingle();
        groups[0].Resolution.Should().Be("1080P");
        groups[0].IgnoredAt.Should().Be(ignoredAt);
        groups[0].Note.Should().Be("both cuts");
    }

    private const string Remaster = "/m/1080p/Apollo 13 (1995) {imdb-tt0112384} {edition-Remastered} [4K Remaster][Remux-1080p][DTS-HD MA 5.1][AVC]-FraMeSToR.mkv";
    private const string FourK = "/m/4K/Apollo 13 (1995) {imdb-tt0112384} [Remux-2160p][HDR10][DTS-X 7.1][HEVC]-FraMeSToR.mkv";

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(null, null)]
    public async Task A_1080p_file_labelled_4k_for_its_master_is_corrected_once(int? width, int? height)
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier,
            Part(FourK, 3840, 2160, "2160p"),
            Part(Remaster, width, height, "4k", "Remastered"));
        var repo = Repository(db);

        var first = await repo.FillInMissingResolutionsAsync();
        var second = await repo.FillInMissingResolutionsAsync();

        first.Corrected.Should().Be(1);
        first.LibrariesToRedraw.Should().Equal(movie.LibraryId);
        second.Labelled.Should().BeEmpty();
        var stored = await ReadAsync(db, movie.Id);
        stored.MediaParts.Single(p => p.FilePath == Remaster).Resolution.Should().Be("1080p");
        stored.MediaParts.Single(p => p.FilePath == FourK).Resolution.Should().Be("2160p");
        stored.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task Right_labels_are_left_alone()
    {
        await using var db = NewContext();
        await AddAsync(db, Earlier,
            Part("/m/Dune 4K.mkv", 3840, 1600, "4k"),
            Part("/m/Dune 1080p.mkv", 1920, 800, "1080p"),
            Part("/m/Dune 480p.mkv", 720, 304, "480p"),
            Part("/m/Dune 1080p 3D FSBS.mkv", 3840, 1080, "1080p"),
            Part("/m/Dune old 4K.mkv", null, null, "4k"));

        var filledIn = await Repository(db).FillInMissingResolutionsAsync();

        filledIn.Labelled.Should().BeEmpty();
        filledIn.Unmeasured.Should().Be(0);
        filledIn.LibrariesToRedraw.Should().BeEmpty();
    }

    [Fact]
    public async Task A_version_remembered_at_a_wrong_resolution_follows_its_file()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier,
            Part(FourK, 3840, 2160, "2160p"),
            Part(Remaster, 1920, 1080, "4k", "Remastered"));
        var remaster = await RememberAsync(db, movie.Id, 2160, "Remastered");
        var fourK = await RememberAsync(db, movie.Id, 2160);

        await Repository(db).FillInMissingResolutionsAsync();

        (await ReadChoiceAsync(db, remaster)).VersionHeight.Should().Be(1080);
        (await ReadChoiceAsync(db, fourK)).VersionHeight.Should().Be(2160);
    }

    [Theory]
    [InlineData("2160P")]
    [InlineData("4K")]
    public async Task Duplicates_ignored_under_a_wrong_resolution_stay_ignored(string ignoredAs)
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Heat 4K Remaster.mkv", 1920, 1080, "4k"), Part("/m/Heat 4K restoration.mkv", 1920, 1080, "4k"));
        db.MediaDedupeIgnoredGroups.Add(new MediaDedupeIgnoredGroup { MediaItemId = movie.Id, Resolution = ignoredAs });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await Repository(db).FillInMissingResolutionsAsync();

        (await db.MediaDedupeIgnoredGroups.AsNoTracking().Select(g => g.Resolution).ToListAsync(TestContext.Current.CancellationToken))
            .Should().Equal("1080P");
    }

    [Fact]
    public async Task An_ignored_unknown_group_stays_while_a_file_is_still_unknown()
    {
        await using var db = NewContext();
        var movie = await AddAsync(db, Earlier, Part("/m/Dune.mkv", 1920, 1080), Part("/m/Dune copy.mkv", null, null), Part("/m/Dune old.mkv", null, null));
        db.MediaDedupeIgnoredGroups.Add(new MediaDedupeIgnoredGroup { MediaItemId = movie.Id, Resolution = MediaDedupeManager.UnknownResolution });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await Repository(db).FillInMissingResolutionsAsync();

        (await db.MediaDedupeIgnoredGroups.AsNoTracking().Select(g => g.Resolution).ToListAsync(TestContext.Current.CancellationToken))
            .Should().BeEquivalentTo([MediaDedupeManager.UnknownResolution, "1080P"]);
    }
}
