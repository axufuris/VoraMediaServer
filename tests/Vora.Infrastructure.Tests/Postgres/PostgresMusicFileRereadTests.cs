using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresMusicFileRereadTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task A_retagged_file_moves_to_its_new_track_and_the_old_one_goes()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        await using var db = database.NewContext();
        var library = new MediaLibrary { Id = Guid.NewGuid(), Name = "Music", Type = LibraryType.Music, FolderPaths = new List<string> { "/music" } };
        var artist = new Artist { Id = Guid.NewGuid(), Name = "Britney Spears", LibraryId = library.Id };
        var album = new Album { Id = Guid.NewGuid(), Title = "Circus", ArtistId = artist.Id, LibraryId = library.Id };
        var path = "/music/Britney Spears/Circus/" + Guid.NewGuid().ToString("N") + ".flac";
        var before = new Track { Id = Guid.NewGuid(), Title = "Circus", LibraryId = library.Id, AlbumId = album.Id, TrackNumber = 2 };
        before.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = path, FileSizeBytes = 10 });
        var after = new Track { Id = Guid.NewGuid(), Title = "Womanizer", LibraryId = library.Id, AlbumId = album.Id, TrackNumber = 1 };
        db.Set<MediaLibrary>().Add(library);
        db.Set<Artist>().Add(artist);
        db.Set<Album>().Add(album);
        db.Set<Track>().AddRange(before, after);
        await db.SaveChangesAsync(ct);

        (await new MusicRepository(database.NewContext()).GetMusicFileOwnerAsync(library.Id, path)).Should().Be((album.Id, before.Id, 1));

        var music = new MusicRepository(database.NewContext());
        await music.MovePartAsync(path, after.Id, 4096);
        await music.DeleteTrackIfItHasNoFilesAsync(before.Id);
        await music.DeleteTrackIfItHasNoFilesAsync(after.Id);
        await new MediaRepository(NullLogger<MediaRepository>.Instance, database.NewContext())
            .SetPartFileSizesAsync(new Dictionary<Guid, long> { [before.MediaParts.Single().Id] = 8192 });

        await using var check = database.NewContext();
        var part = await check.MediaParts.SingleAsync(p => p.FilePath == path, ct);
        part.MediaItemId.Should().Be(after.Id);
        part.FileSizeBytes.Should().Be(8192);
        (await check.Tracks.AnyAsync(t => t.Id == before.Id, ct)).Should().BeFalse();
        (await check.Tracks.AnyAsync(t => t.Id == after.Id, ct)).Should().BeTrue();
    }
}
