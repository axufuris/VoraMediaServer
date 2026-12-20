using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Media;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public class MusicFileRereadTests
{
    private readonly VoraDbContext _db = new(new DbContextOptionsBuilder<VoraDbContext>()
        .UseInMemoryDatabase("music-file-reread-tests-" + Guid.NewGuid().ToString("N"))
        .Options);

    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly Guid _albumId = Guid.NewGuid();

    private Track AddTrack(string title, params string[] files)
    {
        var track = new Track { Id = Guid.NewGuid(), Title = title, LibraryId = _libraryId, AlbumId = _albumId, TrackNumber = 1 };
        foreach (var file in files) track.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = file, MediaItemId = track.Id, FileSizeBytes = 10 });
        _db.Set<Track>().Add(track);
        return track;
    }

    private MusicRepository Music => new(_db);

    [Fact]
    public async Task A_known_file_names_its_album_its_track_and_how_many_files_the_track_has()
    {
        var track = AddTrack("Circus", "/music/Circus/01.flac", "/music/Circus/01.mp3");
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var owner = await Music.GetMusicFileOwnerAsync(_libraryId, "/music/Circus/01.flac");

        owner.Should().Be((_albumId, track.Id, 2));
        (await Music.GetMusicFileOwnerAsync(Guid.NewGuid(), "/music/Circus/01.flac")).Should().BeNull();
        (await Music.GetMusicFileOwnerAsync(_libraryId, "/music/Circus/02.flac")).Should().BeNull();
    }

    [Fact]
    public async Task Moving_a_part_points_it_at_the_new_track_with_its_size_and_the_empty_track_can_go()
    {
        var before = AddTrack("Circus", "/music/Circus/01.flac");
        var after = AddTrack("Womanizer");
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Music.MovePartAsync("/music/Circus/01.flac", after.Id, 2048);
        await Music.DeleteTrackIfItHasNoFilesAsync(before.Id);
        await Music.DeleteTrackIfItHasNoFilesAsync(after.Id);

        _db.ChangeTracker.Clear();
        var part = await _db.MediaParts.SingleAsync(TestContext.Current.CancellationToken);
        part.MediaItemId.Should().Be(after.Id);
        part.FileSizeBytes.Should().Be(2048);
        (await _db.Tracks.Select(t => t.Id).ToListAsync(TestContext.Current.CancellationToken)).Should().Equal(after.Id);
    }

    [Fact]
    public async Task Part_sizes_are_stored_by_part()
    {
        var track = AddTrack("Circus", "/music/Circus/01.flac", "/music/Circus/01.mp3");
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var flac = track.MediaParts.First(p => p.FilePath.EndsWith(".flac", StringComparison.Ordinal)).Id;

        await new MediaRepository(NullLogger<MediaRepository>.Instance, _db).SetPartFileSizesAsync(new Dictionary<Guid, long> { [flac] = 4096 });

        _db.ChangeTracker.Clear();
        var sizes = await _db.MediaParts.ToDictionaryAsync(p => p.FilePath, p => p.FileSizeBytes, TestContext.Current.CancellationToken);
        sizes["/music/Circus/01.flac"].Should().Be(4096);
        sizes["/music/Circus/01.mp3"].Should().Be(10);
    }
}
