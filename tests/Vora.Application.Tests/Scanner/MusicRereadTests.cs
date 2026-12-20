using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Scanner;

public class MusicRereadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-music-reread-" + Guid.NewGuid().ToString("N"));
    private readonly IMediaIngestionService _ingestion = Substitute.For<IMediaIngestionService>();
    private readonly VoraLocalMediaScannerProvider _scanner;
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly AlbumHandle _pinkerton = new(Guid.NewGuid());
    private readonly AlbumHandle _blue = new(Guid.NewGuid());
    private readonly MediaItemHandle _track = new(Guid.NewGuid());
    private readonly MediaItemHandle _otherTrack = new(Guid.NewGuid());

    public MusicRereadTests()
    {
        Directory.CreateDirectory(_root);
        _scanner = new VoraLocalMediaScannerProvider(NullLogger<VoraLocalMediaScannerProvider>.Instance, _ingestion, new NullTaskProgressReporter());
        _ingestion.GetLibraryDetailsAsync(Arg.Any<LibraryHandle>())
            .Returns(Task.FromResult<(List<string> FolderPaths, string? ScannerRegex, List<string> ExcludeFilters)>(([_root], null, [])));
        _ingestion.GetExistingLibraryPathsAsync(Arg.Any<LibraryHandle>()).Returns(_ => new HashSet<string>());
        _ingestion.GetMusicFilePlacementsAsync(Arg.Any<LibraryHandle>()).Returns([]);
        _ingestion.EnsureArtistAsync(Arg.Any<LibraryHandle>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<byte[]?>(), Arg.Any<string?>(),
                Arg.Any<byte[]?>(), Arg.Any<string?>(), Arg.Any<byte[]?>(), Arg.Any<string?>(), Arg.Any<byte[]?>(), Arg.Any<string?>())
            .Returns(_ => new ArtistHandle(Guid.NewGuid()));
        _ingestion.EnsureAlbumAsync(Arg.Any<LibraryHandle>(), Arg.Any<ArtistHandle>(), Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<string?>(),
                Arg.Any<byte[]?>(), Arg.Any<string?>(), Arg.Any<byte[]?>(), Arg.Any<string?>(), Arg.Any<byte[]?>(), Arg.Any<string?>(),
                Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<string>?>())
            .Returns(call => (string)call[2] == "Pinkerton" ? _pinkerton : _blue);
        _ingestion.EnsureTrackAsync(Arg.Any<LibraryHandle>(), Arg.Any<AlbumHandle>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int?>(),
                Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>())
            .Returns(_otherTrack);
        _ingestion.RefreshTrackFromFileAsync(Arg.Any<MediaItemHandle>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int?>(), Arg.Any<int?>(),
                Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>())
            .Returns(call => (MediaItemHandle)call[0]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Song(string fileName, string title, string album, uint track = 1)
    {
        var full = Path.Combine(_root, "Weezer", album, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? _root);
        const int dataBytes = 64;
        using (var stream = new FileStream(full, FileMode.Create))
        using (var w = new BinaryWriter(stream))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray()); w.Write("fmt "u8.ToArray());
            w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(44100); w.Write(44100 * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(dataBytes); w.Write(new byte[dataBytes]);
        }
        using var tagFile = TagLib.File.Create(full);
        tagFile.Tag.Title = title;
        tagFile.Tag.Album = album;
        tagFile.Tag.AlbumArtists = ["Weezer"];
        tagFile.Tag.Track = track;
        tagFile.Save();
        return full;
    }

    private void Known(string path, AlbumHandle album, int files = 1) =>
        _ingestion.GetKnownMusicFileAsync(Arg.Any<LibraryHandle>(), path).Returns(new KnownMusicFile(path, album, _track, files));

    [Fact]
    public async Task A_file_retagged_on_the_same_album_keeps_its_track_and_takes_the_new_tags()
    {
        var path = Song("02.wav", "No Other One", "Pinkerton", track: 2);
        Known(path, _pinkerton);

        var result = await _scanner.RereadMusicFileAsync(_libraryId, path);

        result.Should().Be(_track.Value);
        await _ingestion.Received(1).RefreshTrackFromFileAsync(_track, "No Other One", 2, Arg.Any<int?>(), Arg.Any<int?>(),
            Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>());
        await _ingestion.Received(1).MoveMediaPartAsync(path, _track);
        await _ingestion.DidNotReceiveWithAnyArgs().AddMediaPartAsync(default, "", null);
        await _ingestion.DidNotReceiveWithAnyArgs().RemoveTrackIfItHasNoFilesAsync(default);
    }

    [Fact]
    public async Task A_file_retagged_onto_another_album_moves_there_and_its_empty_track_goes()
    {
        var path = Song("01.wav", "My Name Is Jonas", "Weezer (Blue Album)");
        Known(path, _pinkerton);

        var result = await _scanner.RereadMusicFileAsync(_libraryId, path);

        result.Should().Be(_otherTrack.Value);
        await _ingestion.Received(1).MoveMediaPartAsync(path, _otherTrack);
        await _ingestion.Received(1).RemoveTrackIfItHasNoFilesAsync(_track);
        await _ingestion.DidNotReceiveWithAnyArgs().RefreshTrackFromFileAsync(default, "", 0, null, null, null, null, null, null, null, null, null);
    }

    [Fact]
    public async Task A_file_sharing_its_track_with_another_file_is_matched_again_rather_than_renaming_the_shared_track()
    {
        var path = Song("01b.wav", "Tired of Sex (demo)", "Pinkerton");
        Known(path, _pinkerton, files: 2);

        await _scanner.RereadMusicFileAsync(_libraryId, path);

        await _ingestion.DidNotReceiveWithAnyArgs().RefreshTrackFromFileAsync(default, "", 0, null, null, null, null, null, null, null, null, null);
        await _ingestion.Received(1).MoveMediaPartAsync(path, _otherTrack);
    }

    [Fact]
    public async Task A_file_no_track_owns_is_not_read_again()
    {
        var path = Song("03.wav", "Why Bother?", "Pinkerton", track: 3);

        var result = await _scanner.RereadMusicFileAsync(_libraryId, path);

        result.Should().BeNull();
        await _ingestion.DidNotReceiveWithAnyArgs().MoveMediaPartAsync("", default);
    }
}
