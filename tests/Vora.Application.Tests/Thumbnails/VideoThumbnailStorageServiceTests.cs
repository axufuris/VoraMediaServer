using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Settings;
using Vora.Application.Thumbnails;

namespace Vora.Application.Tests.Thumbnails;

public sealed class VideoThumbnailStorageServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-thumbnail-storage-" + Guid.NewGuid().ToString("N"));
    private readonly ILogger<VideoThumbnailStorageService> _logger = Substitute.For<ILogger<VideoThumbnailStorageService>>();

    public VideoThumbnailStorageServiceTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private VideoThumbnailStorageService Service(StoragePathsOptions paths) => new(Options.Create(paths), _logger);

    [Fact]
    public void The_configured_folder_is_created()
    {
        var folder = Path.Combine(_root, "data", "video-thumbnails");

        var service = Service(new StoragePathsOptions { VideoThumbnails = folder });

        service.RootDirectory.Should().Be(folder);
        Directory.Exists(folder).Should().BeTrue();
    }

    [Fact]
    public void Left_unset_the_folder_sits_beside_the_other_data_folders()
    {
        var service = Service(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "data", "custom_artwork") });

        service.RootDirectory.Should().Be(Path.Combine(_root, "data", "video-thumbnails"));
        Directory.Exists(service.RootDirectory).Should().BeTrue();
    }

    [Fact]
    public void A_folder_that_cannot_be_created_is_logged_and_does_not_stop_the_service_being_built()
    {
        var blocker = Path.Combine(_root, "not-a-folder");
        File.WriteAllText(blocker, "");
        var folder = Path.Combine(blocker, "video-thumbnails");

        var service = Service(new StoragePathsOptions { VideoThumbnails = folder });

        service.RootDirectory.Should().Be(folder);
        service.HasGeneratedAssets(Guid.NewGuid()).Should().BeFalse();
        _logger.ReceivedCalls().Should().ContainSingle(call => (LogLevel)call.GetArguments()[0]! == LogLevel.Error);
    }

    private static void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, "x");
    }

    [Fact]
    public void Sprites_a_new_pass_replaced_are_removed_and_the_ones_parts_show_are_kept()
    {
        var storage = Service(new StoragePathsOptions { VideoThumbnails = Path.Combine(_root, "video-thumbnails") });
        var item = Guid.NewGuid();
        var shown = Guid.NewGuid();
        var alsoShown = Guid.NewGuid();
        var replaced = Guid.NewGuid();
        foreach (var part in new[] { shown, alsoShown, replaced })
        {
            Write(storage.GetPartSpritePath(item, part));
            Write(storage.GetPartVttPath(item, part));
        }
        Write(storage.GetSpritePath(item));
        Write(storage.GetVttPath(item));
        Write(storage.GetVersionMarkerPath(item));

        storage.RemoveSpritesExcept(item, [shown, alsoShown]);

        storage.HasPartAssets(item, shown).Should().BeTrue();
        storage.HasPartAssets(item, alsoShown).Should().BeTrue();
        Directory.Exists(Path.GetDirectoryName(storage.GetPartSpritePath(item, replaced))).Should().BeFalse();
        File.Exists(storage.GetSpritePath(item)).Should().BeFalse();
        File.Exists(storage.GetVttPath(item)).Should().BeFalse();
        File.Exists(storage.GetVersionMarkerPath(item)).Should().BeTrue();
    }

    [Fact]
    public void Nothing_is_removed_when_no_part_has_a_sprite_yet()
    {
        var storage = Service(new StoragePathsOptions { VideoThumbnails = Path.Combine(_root, "video-thumbnails") });
        var item = Guid.NewGuid();
        Write(storage.GetSpritePath(item));

        storage.RemoveSpritesExcept(item, []);

        File.Exists(storage.GetSpritePath(item)).Should().BeTrue();
    }
}
