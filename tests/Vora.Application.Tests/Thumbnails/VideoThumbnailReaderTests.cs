using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Thumbnails;

public sealed class VideoThumbnailReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-reader-").FullName;
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IVideoThumbnailGeneratorService _generator = Substitute.For<IVideoThumbnailGeneratorService>();
    private readonly VideoThumbnailStorageService _storage;
    private readonly VideoThumbnailReader _reader;
    private readonly Guid _item = Guid.NewGuid();
    private readonly Guid _part = Guid.NewGuid();

    public VideoThumbnailReaderTests()
    {
        _storage = new VideoThumbnailStorageService(Options.Create(new StoragePathsOptions { VideoThumbnails = _root }), NullLogger<VideoThumbnailStorageService>.Instance);
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { VideoThumbnailJpegQuality = 9 });
        _reader = new VideoThumbnailReader(_media, _storage, _generator, settings);
        _media.GetThumbnailSourceAsync(_item, Arg.Any<Guid?>()).Returns(new ThumbnailSource(_part, 720, 10, 160, 90, 10));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_part_cut_into_sheets_answers_either_vtt()
    {
        WriteSheets(3);

        var sheets = await _reader.VttAsync(_item, null, sheets: true, TestContext.Current.CancellationToken);
        var whole = await _reader.VttAsync(_item, null, sheets: false, TestContext.Current.CancellationToken);

        Text(sheets).Should().Be(SpriteSheets.For(720, 10, 160, 90).SheetsVtt(10));
        Text(whole).Should().Be(SpriteSheets.For(720, 10, 160, 90).WholeVtt(10));
    }

    [Fact]
    public async Task A_sheet_is_served_as_its_own_file_and_a_sheet_past_the_last_is_not_found()
    {
        WriteSheets(3);

        (await _reader.ImageAsync(_item, null, 2, TestContext.Current.CancellationToken))?.Path.Should().Be(_storage.GetPartSheetPath(_item, _part, 2));
        (await _reader.ImageAsync(_item, null, 3, TestContext.Current.CancellationToken)).Should().BeNull();
        (await _reader.ImageAsync(_item, null, -1, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task A_client_that_asks_for_no_sheet_gets_the_sheets_joined_into_one_sprite()
    {
        WriteSheets(3);
        var paths = Enumerable.Range(0, 3).Select(n => _storage.GetPartSheetPath(_item, _part, n)).ToList();
        _generator.StitchSheetsAsync(Arg.Is<IReadOnlyList<string>>(p => p.SequenceEqual(paths)), 76, Arg.Any<CancellationToken>()).Returns([1, 2, 3]);

        var whole = await _reader.ImageAsync(_item, null, null, TestContext.Current.CancellationToken);

        whole?.Bytes.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task Sheets_too_tall_to_join_into_one_WebP_give_released_clients_no_sprite()
    {
        _media.GetThumbnailSourceAsync(_item, Arg.Any<Guid?>()).Returns(new ThumbnailSource(_part, 5000, 10, 160, 90, 10));
        WriteSheets(18);

        (await _reader.ImageAsync(_item, null, null, TestContext.Current.CancellationToken)).Should().BeNull();
        (await _reader.ImageAsync(_item, null, 17, TestContext.Current.CancellationToken)).Should().NotBeNull();
        await _generator.DidNotReceiveWithAnyArgs().StitchSheetsAsync(default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task One_sheet_is_the_whole_sprite_with_nothing_joined()
    {
        _media.GetThumbnailSourceAsync(_item, Arg.Any<Guid?>()).Returns(new ThumbnailSource(_part, 270, 10, 160, 90, 10));
        WriteSheets(1);

        var whole = await _reader.ImageAsync(_item, null, null, TestContext.Current.CancellationToken);

        whole?.Path.Should().Be(_storage.GetPartSheetPath(_item, _part, 0));
        await _generator.DidNotReceiveWithAnyArgs().StitchSheetsAsync(default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_sprite_not_yet_split_is_served_as_it_was_whichever_vtt_is_asked_for()
    {
        _storage.EnsurePartDirectory(_item, _part);
        File.WriteAllText(_storage.GetPartSpritePath(_item, _part), "sprite");
        File.WriteAllText(_storage.GetPartVttPath(_item, _part), "WEBVTT stored");

        Text(await _reader.VttAsync(_item, null, sheets: true, TestContext.Current.CancellationToken)).Should().Be("WEBVTT stored");
        Text(await _reader.VttAsync(_item, null, sheets: false, TestContext.Current.CancellationToken)).Should().Be("WEBVTT stored");
        (await _reader.ImageAsync(_item, null, null, TestContext.Current.CancellationToken))?.Path.Should().Be(_storage.GetPartSpritePath(_item, _part));
        (await _reader.ImageAsync(_item, null, 1, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    private void WriteSheets(int count)
    {
        _storage.EnsurePartDirectory(_item, _part);
        for (var sheet = 0; sheet < count; sheet++) File.WriteAllText(_storage.GetPartSheetPath(_item, _part, sheet), "sheet");
    }

    private static string Text(ThumbnailFile? file) => Encoding.UTF8.GetString(file?.Bytes ?? []);
}
