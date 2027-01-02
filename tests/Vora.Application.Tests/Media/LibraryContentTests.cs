using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class LibraryContentTests
{
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly Guid _library = Guid.NewGuid();

    public LibraryContentTests()
    {
        _media.GetLibraryItemsAsync(_library, default, default, default!, default!, default!, default).ReturnsForAnyArgs(
        [
            Title("IMG_0001", 2026),
            Title("IMG_0001", 2026),
            Title("IMG_0001", 2024)
        ]);
        _media.GetVideoPersonIdsAsync(_library).Returns([]);
    }

    private static LibraryItemVM Title(string title, int year) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        ReleaseDate = new DateOnly(year, 6, 1)
    };

    private async Task<int> CountListedAsync()
    {
        var manager = new MediaManager(
            _media,
            Substitute.For<IClientNotifier>(),
            Substitute.For<ITaskQueueManager>(),
            Substitute.For<Vora.Application.Analysis.OnlineMarkers.IOnlineMarkerManager>(),
            Substitute.For<ISystemSettingsRepository>(),
            Array.Empty<ILocalMediaScannerProvider>(),
            Options.Create(new StoragePathsOptions()),
            Substitute.For<Vora.Application.Thumbnails.IVideoThumbnailStorageService>(),
            Substitute.For<Vora.Application.Artwork.IArtworkThumbnailService>(),
            Substitute.For<Vora.Application.Subtitles.ISubtitlePreExtractionManager>(),
            Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(),
            NullLogger<MediaManager>.Instance);
        return (await manager.GetLibraryContentAsync(_library, null, true, [], [], [], false)).Count();
    }

    [Fact]
    public async Task Every_home_video_is_listed_even_when_two_share_a_name_and_year()
    {
        _media.IsHomeVideoLibraryAsync(_library).Returns(true);

        (await CountListedAsync()).Should().Be(3);
    }

    [Fact]
    public async Task Another_library_lists_titles_with_the_same_name_and_year_once()
    {
        _media.IsHomeVideoLibraryAsync(_library).Returns(false);

        (await CountListedAsync()).Should().Be(2);
    }
}
