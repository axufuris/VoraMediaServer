using Vora.Application.Media.HomeVideos;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresHomeVideoVersionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Added = new(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly string _root = "/home/" + Guid.NewGuid().ToString("N")[..8];

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private MediaLibrary Library() => new() { Name = "Family", Type = LibraryType.HomeVideo, FolderPaths = [_root] };

    private Movie Video(MediaLibrary library, string file, string resolution, int daysLater = 0) => new()
    {
        Title = "Beach Day",
        SortTitle = "Beach Day",
        LibraryId = library.Id,
        AddedAt = Added.AddDays(daysLater),
        ReleaseDate = new DateOnly(2019, 7, 4).AddDays(-daysLater),
        MediaParts = [new MediaPart { FilePath = $"{_root}/{file}", Resolution = resolution, Duration = TimeSpan.FromSeconds(60), LastAnalyzedAt = Added }]
    };

    [Fact]
    public async Task A_merge_keeps_what_everybody_did_with_either_version()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library();
        var keeper = Video(library, "1080p/Beach Day.mkv", "1080p");
        var duplicate = Video(library, "4K/Beach Day.mkv", "2160p", daysLater: 2);
        duplicate.Overview = "At the sea";
        duplicate.PosterUrl = "/overlays/other.jpg";
        duplicate.OriginalPosterUrl = "/custom/chosen.jpg";
        duplicate.LockedFields = ["posterUrl", "Markers", "Thumbnails"];
        duplicate.Markers = [new MediaItemMarker { Start = TimeSpan.FromSeconds(1), End = TimeSpan.FromSeconds(3) }];
        keeper.Markers = [new MediaItemMarker { Start = TimeSpan.FromSeconds(9), End = TimeSpan.FromSeconds(10) }];
        duplicate.Artwork = [new MediaArtwork { Url = "/custom/chosen.jpg", ProviderId = "upload", IsUserUploaded = true }];
        var user = new User { Email = $"{Guid.NewGuid():N}@example.test", DisplayName = "Tester" };
        var one = new UserProfile { Name = "One", UserId = user.Id };
        var two = new UserProfile { Name = "Two", UserId = user.Id };
        var device = new ClientDevice { DeviceId = Guid.NewGuid().ToString("N") };
        var both = new Playlist { Name = "Both", ProfileId = one.Id };
        var onlyTheDuplicate = new Playlist { Name = "One of them", ProfileId = one.Id };
        db.AddRange(library, keeper, duplicate, user, one, two, device, both, onlyTheDuplicate,
            new UserMediaState { ProfileId = one.Id, MediaItemId = keeper.Id, ResumePositionSeconds = 5 },
            new UserMediaState { ProfileId = one.Id, MediaItemId = duplicate.Id, IsPlayed = true },
            new UserMediaState { ProfileId = two.Id, MediaItemId = duplicate.Id, ResumePositionSeconds = 30 },
            new UserMediaRating { ProfileId = two.Id, MediaItemId = duplicate.Id, Rating = 9 },
            new Collection { Title = "Summer", LibraryId = library.Id, Items = [duplicate] },
            new PlaylistItem { PlaylistId = both.Id, MediaItemId = keeper.Id, Order = 1 },
            new PlaylistItem { PlaylistId = both.Id, MediaItemId = duplicate.Id, Order = 2 },
            new PlaylistItem { PlaylistId = onlyTheDuplicate.Id, MediaItemId = duplicate.Id, Order = 1 },
            new UserWatchlistItem { Id = Guid.NewGuid(), ProfileId = one.Id, MediaItemId = keeper.Id, Title = "Beach Day", Type = "Movie" },
            new UserWatchlistItem { Id = Guid.NewGuid(), ProfileId = one.Id, MediaItemId = duplicate.Id, Title = "Beach Day", Type = "Movie" },
            new UserWatchlistItem { Id = Guid.NewGuid(), ProfileId = two.Id, MediaItemId = duplicate.Id, Title = "Beach Day", Type = "Movie" },
            new ProfileTitlePlaybackChoice { ProfileId = one.Id, DeviceId = "tv", TitleId = duplicate.Id },
            new StreamSession { MediaItemId = duplicate.Id, UserId = user.Id, UserProfileId = one.Id, ClientDeviceId = device.Id, EndedAt = Added });
        await db.SaveChangesAsync(Stop);

        await new HomeVideoVersionRepository(db).MergeAsync(keeper.Id, duplicate.Id, "Beach Day");

        await using var after = database.NewContext();
        var videos = await after.Set<Movie>().Include(m => m.MediaParts).Include(m => m.Markers).Include(m => m.Artwork).AsSplitQuery().Where(m => m.LibraryId == library.Id).ToListAsync(Stop);
        var merged = videos.Should().ContainSingle().Subject;
        merged.Id.Should().Be(keeper.Id);
        merged.MediaParts.Should().HaveCount(2);
        merged.AddedAt.Should().Be(Added);
        merged.ReleaseDate.Should().Be(duplicate.ReleaseDate);
        merged.Overview.Should().Be("At the sea");
        merged.PosterUrl.Should().Be("/custom/chosen.jpg");
        merged.LockedFields.Should().BeEquivalentTo("posterUrl", "Markers");
        merged.Markers.Should().ContainSingle().Which.Start.Should().Be(TimeSpan.FromSeconds(1));
        merged.Artwork.Should().ContainSingle();

        var states = await after.UserMediaStates.Where(s => s.MediaItemId == keeper.Id).ToDictionaryAsync(s => s.ProfileId, Stop);
        states[one.Id].IsPlayed.Should().BeTrue();
        states[two.Id].ResumePositionSeconds.Should().Be(30);
        (await after.UserMediaRatings.SingleAsync(r => r.MediaItemId == keeper.Id, Stop)).Rating.Should().Be(9);
        (await after.Set<CollectionItem>().CountAsync(c => c.MediaItemId == keeper.Id, Stop)).Should().Be(1);
        (await after.Set<PlaylistItem>().Where(i => i.PlaylistId == both.Id || i.PlaylistId == onlyTheDuplicate.Id).Select(i => i.MediaItemId).ToListAsync(Stop)).Should().Equal(keeper.Id, keeper.Id);
        (await after.UserWatchlistItems.Where(w => w.ProfileId == one.Id || w.ProfileId == two.Id).Select(w => w.MediaItemId).ToListAsync(Stop)).Should().Equal(keeper.Id, keeper.Id);
        (await after.ProfileTitlePlaybackChoices.CountAsync(c => c.TitleId == keeper.Id, Stop)).Should().Be(1);
        (await after.StreamSessions.CountAsync(s => s.MediaItemId == keeper.Id, Stop)).Should().Be(1);
    }

    [Fact]
    public async Task A_split_video_is_kept_apart_until_it_is_let_go()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library();
        var video = Video(library, "4K/Beach Day.mkv", "2160p");
        var leaving = new MediaPart { FilePath = $"{_root}/1080p/Beach Day.mkv", Resolution = "1080p", Duration = TimeSpan.FromSeconds(60) };
        video.MediaParts.Add(leaving);
        video.PosterUrl = $"/custom/media_{video.Id}_{leaving.Id}_frame_poster.jpg";
        db.AddRange(library, video);
        await db.SaveChangesAsync(Stop);
        var repository = new HomeVideoVersionRepository(db);

        var added = await repository.SplitAsync(video.Id, [new HomeVideoToAdd(leaving.Id, "Beach Day", new DateOnly(2019, 7, 4))]);

        var split = await repository.GetLibraryAsync(library.Id);
        split!.Videos.Should().HaveCount(2).And.OnlyContain(v => v.IsKeptApart && v.Files.Count == 1);
        split.Videos.Single(v => v.Id == added[0]).Files[0].Path.Should().Be(leaving.FilePath);
        (await db.Set<Movie>().AsNoTracking().SingleAsync(m => m.Id == video.Id, Stop)).PosterUrl.Should().BeNull();

        await repository.AllowMergingAsync([video.Id, added[0]]);
        (await repository.GetLibraryAsync(library.Id))!.Videos.Should().OnlyContain(v => !v.IsKeptApart);
    }

    [Fact]
    public async Task Only_a_home_video_library_is_looked_at_and_a_playing_video_is_noticed()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = Library();
        var films = new MediaLibrary { Name = "Films", Type = LibraryType.Movie, FolderPaths = [_root + "/films"] };
        var playing = Video(library, "4K/Beach Day.mkv", "2160p");
        var trashed = Video(library, "1080p/Beach Day.mkv", "1080p");
        trashed.MissingSince = Added;
        var user = new User { Email = $"{Guid.NewGuid():N}@example.test", DisplayName = "Tester" };
        var device = new ClientDevice { DeviceId = Guid.NewGuid().ToString("N") };
        db.AddRange(library, films, playing, trashed, user, device, new StreamSession { MediaItemId = playing.Id, UserId = user.Id, ClientDeviceId = device.Id });
        await db.SaveChangesAsync(Stop);
        var repository = new HomeVideoVersionRepository(db);

        (await repository.GetLibraryAsync(films.Id)).Should().BeNull();
        var found = (await repository.GetLibraryAsync(library.Id))!.Videos.Should().ContainSingle().Subject;

        found.IsPlaying.Should().BeTrue();
        found.Files[0].PictureHeight.Should().Be(2160);
    }
}
