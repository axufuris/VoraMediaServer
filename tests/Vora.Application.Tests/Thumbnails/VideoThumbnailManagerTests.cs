using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Thumbnails;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Thumbnails;

public class VideoThumbnailManagerTests
{
    // NOTE: production code reads projected metadata via private anonymous types
    // (e.g. `GetProjectedAsync(id, m => new { LibraryType = m.Library.Type, ... })`).
    // NSubstitute cannot bridge generic calls whose T is a different anonymous type
    // than the one captured at Returns() time, so the meta-projection paths cannot
    // be meaningfully stubbed without refactoring production to named DTOs.
    // The tests here cover only the static helpers and the type-string routing.

    private readonly IMediaRepository _media;
    private readonly ILibraryRepository _library;
    private readonly ISystemSettingsRepository _settings;
    private readonly IVideoThumbnailStorageService _storage;
    private readonly IVideoThumbnailGeneratorService _generator;
    private readonly IClientNotifier _notifier;
    private readonly VideoThumbnailManager _manager;

    public VideoThumbnailManagerTests()
    {
        _media = Substitute.For<IMediaRepository>();
        _library = Substitute.For<ILibraryRepository>();
        _settings = Substitute.For<ISystemSettingsRepository>();
        _storage = Substitute.For<IVideoThumbnailStorageService>();
        _generator = Substitute.For<IVideoThumbnailGeneratorService>();
        _notifier = Substitute.For<IClientNotifier>();

        _settings.GetSettingsAsync().Returns(new ServerSetting
        {
            VideoThumbnailIntervalSeconds = 10,
            VideoThumbnailWidth = 320,
            VideoThumbnailHeight = 180,
            VideoThumbnailJpegQuality = 80,
            VideoThumbnailSpriteColumns = 10
        });

        _media.GetDisplayTitlesByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(new Dictionary<Guid, string>());

        _manager = new VideoThumbnailManager(
            _media, _library, _settings, Substitute.For<Vora.Application.Settings.IHardwareCapabilityService>(), _storage, _generator, _notifier,
            Substitute.For<Vora.Application.Notifications.IAdminNotificationManager>(),
            new Vora.Plugins.Interfaces.NullTaskProgressReporter(),
            Substitute.For<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new Vora.Application.Settings.StoragePathsOptions()),
            NullLogger<VideoThumbnailManager>.Instance);
    }

    [Fact]
    public void ComputeSpriteVersion_is_deterministic_for_same_inputs()
    {
        var v1 = VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10);
        var v2 = VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10);
        v1.Should().Be(v2);
        v1.Length.Should().Be(12);
    }

    [Fact]
    public void ComputeSpriteVersion_changes_when_any_input_changes()
    {
        var baseVersion = VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10);

        VideoThumbnailManager.ComputeSpriteVersion(20, 320, 180, 80, 10).Should().NotBe(baseVersion);
        VideoThumbnailManager.ComputeSpriteVersion(10, 640, 180, 80, 10).Should().NotBe(baseVersion);
        VideoThumbnailManager.ComputeSpriteVersion(10, 320, 360, 80, 10).Should().NotBe(baseVersion);
        VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 90, 10).Should().NotBe(baseVersion);
        VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 20).Should().NotBe(baseVersion);
    }

    [Fact]
    public void Versions_of_the_same_length_share_one_sprite_even_when_the_length_was_measured_for_the_pass()
    {
        var uhd = new MediaPart { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), FilePath = "a.mkv", Duration = TimeSpan.FromSeconds(6970) };
        var hd = new MediaPart { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), FilePath = "b.mkv" };
        var extended = new MediaPart { Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), FilePath = "c.mkv" };
        var unreadable = new MediaPart { Id = Guid.Parse("00000000-0000-0000-0000-000000000004"), FilePath = "d.mkv" };
        var runtimes = new Dictionary<Guid, double> { [uhd.Id] = 6970, [hd.Id] = 6973, [extended.Id] = 7900 };

        var cuts = VideoThumbnailManager.GroupPartsIntoCuts([uhd, hd, extended, unreadable], runtimes);

        cuts.Select(cut => cut.Select(part => part.Id)).Should().BeEquivalentTo(new[]
        {
            new[] { uhd.Id, hd.Id },
            new[] { extended.Id },
            new[] { unreadable.Id }
        }, options => options.WithStrictOrdering());
    }

    [Fact]
    public void Sprites_made_before_sheets_carry_a_version_of_their_own()
    {
        var settings = new ServerSetting { VideoThumbnailIntervalSeconds = 10, VideoThumbnailWidth = 320, VideoThumbnailHeight = 180, VideoThumbnailJpegQuality = 80, VideoThumbnailSpriteColumns = 10 };

        VideoThumbnailManager.LegacySpriteVersion(settings).Should().NotBe(VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10));
    }

    [Fact]
    public async Task A_sprite_made_before_sheets_is_split_once_per_cut_and_the_title_moves_to_the_sheet_version()
    {
        var root = Directory.CreateTempSubdirectory("vora-split-").FullName;
        try
        {
            var item = TitleOnTheLegacyVersion(out var shared, out var alreadySplit);
            var sprite = Path.Combine(root, "sprite.webp");
            File.WriteAllText(sprite, "sprite");
            _media.GetItemWithPartsForThumbnailsAsync(item.Id).Returns(item);
            _storage.HasPartSheets(item.Id, shared).Returns(false);
            _storage.HasPartSheets(item.Id, alreadySplit).Returns(true);
            _storage.GetPartSpritePath(item.Id, shared).Returns(sprite);
            _storage.GetPartDirectory(item.Id, shared).Returns(root);
            _storage.GetVersionMarkerPath(item.Id).Returns(Path.Combine(root, ".version"));

            var split = await _manager.SplitIntoSheetsAsync(item.Id, TestContext.Current.CancellationToken);

            split.Should().BeTrue();
            await _generator.Received(1).SplitSpriteAsync(sprite, SpriteSheets.For(720, 10, 320, 180), SpriteSheets.WebpQuality(80), root, Arg.Any<CancellationToken>());
            await _generator.ReceivedWithAnyArgs(1).SplitSpriteAsync(default!, default!, default, default!, TestContext.Current.CancellationToken);
            var version = VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10);
            item.VideoThumbnailSpriteVersion.Should().Be(version);
            item.MediaParts.Should().OnlyContain(p => p.VideoThumbnailSpriteVersion == version);
            await _media.Received(1).UpdateMediaItemAsync(item);
            File.ReadAllText(Path.Combine(root, ".version")).Should().Be(version);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_title_whose_sprite_is_gone_is_left_for_its_next_generation()
    {
        var item = TitleOnTheLegacyVersion(out var shared, out _);
        _media.GetItemWithPartsForThumbnailsAsync(item.Id).Returns(item);
        _storage.GetPartSpritePath(item.Id, shared).Returns(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "sprite.webp"));

        var split = await _manager.SplitIntoSheetsAsync(item.Id, TestContext.Current.CancellationToken);

        split.Should().BeFalse();
        item.VideoThumbnailSpriteVersion.Should().Be(VideoThumbnailManager.LegacySpriteVersion(await _settings.GetSettingsAsync()));
        await _media.DidNotReceiveWithAnyArgs().UpdateMediaItemAsync(default!);
    }

    [Fact]
    public async Task A_title_already_on_the_sheet_version_is_not_split()
    {
        var item = TitleOnTheLegacyVersion(out _, out _);
        item.VideoThumbnailSpriteVersion = VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10);
        _media.GetItemWithPartsForThumbnailsAsync(item.Id).Returns(item);

        (await _manager.SplitIntoSheetsAsync(item.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        await _generator.DidNotReceiveWithAnyArgs().SplitSpriteAsync(default!, default!, default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_title_whose_version_analysis_cleared_is_split_when_its_sprites_still_fit_its_files()
    {
        var root = Directory.CreateTempSubdirectory("vora-split-").FullName;
        try
        {
            var item = TitleWithItsVersionCleared(out var shared);
            var sprite = Path.Combine(root, "sprite.webp");
            File.WriteAllText(sprite, "sprite");
            _media.GetItemWithPartsForThumbnailsAsync(item.Id).Returns(item);
            _storage.HasPartSheets(item.Id, Arg.Any<Guid>()).Returns(false);
            _storage.GetPartSpritePath(item.Id, Arg.Any<Guid>()).Returns(sprite);
            _storage.GetPartDirectory(item.Id, Arg.Any<Guid>()).Returns(root);
            _storage.GetVersionMarkerPath(item.Id).Returns(Path.Combine(root, ".version"));

            var split = await _manager.SplitIntoSheetsAsync(item.Id, TestContext.Current.CancellationToken);

            split.Should().BeTrue();
            await _generator.ReceivedWithAnyArgs(2).SplitSpriteAsync(default!, default!, default, default!, TestContext.Current.CancellationToken);
            item.VideoThumbnailSpriteVersion.Should().Be(VideoThumbnailManager.ComputeSpriteVersion(10, 320, 180, 80, 10));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_title_whose_file_changed_length_is_made_again_rather_than_split()
    {
        var item = TitleWithItsVersionCleared(out _);
        item.MediaParts.First().Duration = TimeSpan.FromSeconds(5400);
        _media.GetItemWithPartsForThumbnailsAsync(item.Id).Returns(item);

        (await _manager.SplitIntoSheetsAsync(item.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        await _generator.DidNotReceiveWithAnyArgs().SplitSpriteAsync(default!, default!, default, default!, TestContext.Current.CancellationToken);
        item.VideoThumbnailSpriteVersion.Should().BeNull();
    }

    [Fact]
    public async Task A_title_with_a_new_version_that_has_no_thumbnails_is_made_again_rather_than_split()
    {
        var item = TitleWithItsVersionCleared(out _);
        item.MediaParts.Add(new MediaPart { FilePath = "d.mkv", Duration = TimeSpan.FromSeconds(7200) });
        _media.GetItemWithPartsForThumbnailsAsync(item.Id).Returns(item);

        (await _manager.SplitIntoSheetsAsync(item.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        await _generator.DidNotReceiveWithAnyArgs().SplitSpriteAsync(default!, default!, default, default!, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(7200, 720, true)]
    [InlineData(7195.5, 720, true)]
    [InlineData(7205, 720, true)]
    [InlineData(7225, 720, false)]
    [InlineData(5400, 720, false)]
    public void A_sprite_fits_a_file_whose_length_it_covers_to_within_a_tile(double seconds, int tiles, bool fits)
    {
        var settings = new ServerSetting { VideoThumbnailIntervalSeconds = 10, VideoThumbnailWidth = 320, VideoThumbnailHeight = 180, VideoThumbnailSpriteColumns = 10 };
        var part = Part("a.mkv", tiles);
        part.Duration = TimeSpan.FromSeconds(seconds);

        VideoThumbnailManager.SpriteStillFitsItsFile(part, settings).Should().Be(fits);
        part.VideoThumbnailWidth = 160;
        VideoThumbnailManager.SpriteStillFitsItsFile(part, settings).Should().BeFalse();
    }

    private static Movie TitleWithItsVersionCleared(out Guid shared)
    {
        var item = TitleOnTheLegacyVersion(out shared, out _);
        item.VideoThumbnailSpriteVersion = null;
        foreach (var part in item.MediaParts) part.Duration = TimeSpan.FromSeconds(part.VideoThumbnailSpriteCount * 10);
        return item;
    }

    private static Movie TitleOnTheLegacyVersion(out Guid shared, out Guid alreadySplit)
    {
        var settings = new ServerSetting { VideoThumbnailIntervalSeconds = 10, VideoThumbnailWidth = 320, VideoThumbnailHeight = 180, VideoThumbnailJpegQuality = 80, VideoThumbnailSpriteColumns = 10 };
        var first = Part("a.mkv", 720);
        var second = Part("b.mkv", 720);
        var other = Part("c.mkv", 600);
        second.ThumbnailSourcePartId = first.Id;
        shared = first.Id;
        alreadySplit = other.Id;
        return new Movie { Title = "Film", VideoThumbnailSpriteVersion = VideoThumbnailManager.LegacySpriteVersion(settings), MediaParts = [first, second, other] };
    }

    private static MediaPart Part(string file, int tiles)
    {
        var part = new MediaPart { FilePath = file, VideoThumbnailSpriteCount = tiles, VideoThumbnailSpriteColumns = 10, VideoThumbnailWidth = 320, VideoThumbnailHeight = 180, VideoThumbnailIntervalSeconds = 10 };
        part.ThumbnailSourcePartId = part.Id;
        return part;
    }

    [Fact]
    public async Task TriggerMediaItemThumbnailGenerationAsync_skips_non_video_types()
    {
        var id = Guid.NewGuid();
        _media.GetProjectedAsync(id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Artist");

        await _manager.TriggerMediaItemThumbnailGenerationAsync(id, cancellationToken: TestContext.Current.CancellationToken);

        await _media.DidNotReceive().GetMediaFilePathsAsync(Arg.Any<Guid>());
        await _generator.DidNotReceiveWithAnyArgs().GenerateAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TriggerMediaItemThumbnailGenerationAsync_routes_tv_show_to_episode_ids()
    {
        var tvId = Guid.NewGuid();
        var ep1 = Guid.NewGuid();
        var ep2 = Guid.NewGuid();

        _media.GetProjectedAsync(tvId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("TvShow");
        _media.GetEpisodeIdsForShowAsync(tvId).Returns(new List<Guid> { ep1, ep2 });

        await _manager.TriggerMediaItemThumbnailGenerationAsync(tvId, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).GetEpisodeIdsForShowAsync(tvId);
    }

    [Fact]
    public async Task TriggerMediaItemThumbnailGenerationAsync_routes_season_to_episode_ids()
    {
        var seasonId = Guid.NewGuid();
        var ep1 = Guid.NewGuid();

        _media.GetProjectedAsync(seasonId, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns("Season");
        _media.GetEpisodeIdsForSeasonAsync(seasonId).Returns(new List<Guid> { ep1 });

        await _manager.TriggerMediaItemThumbnailGenerationAsync(seasonId, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).GetEpisodeIdsForSeasonAsync(seasonId);
        await _media.DidNotReceive().GetEpisodeIdsForShowAsync(Arg.Any<Guid>());
    }
}
